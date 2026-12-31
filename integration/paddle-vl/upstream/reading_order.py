"""Geometry-aware reading order for PaddleOCR-VL parse regions.

The helper uses layout bounding boxes, whitespace gaps and region labels. It
does not sort every region by X or Y. It applies recursive XY cuts:

* a full-width heading crosses the column gutter, so the page first splits
  horizontally into the heading band and the column band below it;
* a band with clean vertical whitespace splits into columns, read left to
  right for English/Latin pages and right to left for Arabic pages;
* a table or figure stays one region and is not turned into paragraphs;
* footnotes and page numbers remain at the bottom in their true position.

Original bounding boxes, points, labels and text are preserved. The caller
receives extra order metadata only.
"""
from __future__ import annotations

from copy import deepcopy
import re

ARABIC_RANGES = (
    (0x0600, 0x06FF),
    (0x0750, 0x077F),
    (0x08A0, 0x08FF),
    (0xFB50, 0xFDFF),
    (0xFE70, 0xFEFF),
)
HEADING_LABELS = {
    "doc_title", "document_title", "paragraph_title", "title", "section_title",
    "heading", "header", "chapter_title", "sub_title", "subtitle",
}
FOOTNOTE_LABELS = {"footnote", "footnotes", "note", "footer", "page_footnote"}
PAGE_NUMBER_LABELS = {"page_number", "page_number_text", "number", "pagination"}
TABLE_LABELS = {"table", "table_body", "table_caption", "table_title"}
FIGURE_LABELS = {"figure", "image", "chart", "picture", "figure_caption"}
PAGE_NUMBER_RE = re.compile(r"^[\s\-–—]*(?:page\s*)?[0-9٠-٩۰-۹]{1,5}(?:\s*(?:/|of)\s*[0-9٠-٩۰-۹]{1,5})?[\s\-–—]*$", re.IGNORECASE)


def is_arabic_char(ch: str) -> bool:
    code = ord(ch)
    return any(lo <= code <= hi for lo, hi in ARABIC_RANGES)


def arabic_ratio(text: str) -> float:
    letters = [ch for ch in str(text or "") if ch.isalpha()]
    if not letters:
        return 0.0
    return sum(1 for ch in letters if is_arabic_char(ch)) / len(letters)


def detect_direction(regions: list[dict], fallback: str = "ltr") -> str:
    arabic = 0
    total = 0
    for region in regions or []:
        for ch in str(region.get("text") or ""):
            if ch.isalpha():
                total += 1
                if is_arabic_char(ch):
                    arabic += 1
    if total == 0:
        return fallback
    return "rtl" if arabic / total >= 0.35 else "ltr"


def region_bbox(region: dict) -> tuple[float, float, float, float] | None:
    bbox = region.get("bbox")
    if isinstance(bbox, (list, tuple)) and len(bbox) == 4:
        try:
            x1, y1, x2, y2 = [float(v) for v in bbox]
            if x2 > x1 and y2 > y1:
                return x1, y1, x2, y2
        except (TypeError, ValueError):
            pass
    points = region.get("points")
    if isinstance(points, list) and points:
        xs, ys = [], []
        try:
            for point in points:
                xs.append(float(point[0]))
                ys.append(float(point[1]))
        except (TypeError, ValueError, IndexError):
            return None
        if xs and ys and max(xs) > min(xs) and max(ys) > min(ys):
            return min(xs), min(ys), max(xs), max(ys)
    return None


def _label(region: dict) -> str:
    return str(region.get("label") or region.get("block_label") or "text").strip().lower()


def classify_region(region: dict, page_height: float | None = None) -> str:
    label = _label(region)
    text = str(region.get("text") or "")
    lowered = text.lower()
    if any(word in label for word in ("table",)) or "<table" in lowered or "<tr" in lowered:
        return "table"
    if any(word in label for word in ("footnote", "footer")) or label in FOOTNOTE_LABELS:
        return "footnote"
    if label in PAGE_NUMBER_LABELS:
        return "page_number"
    if any(word in label for word in ("title", "heading", "header", "section")):
        return "heading"
    if any(word in label for word in ("figure", "image", "chart", "picture")):
        return "figure"
    if PAGE_NUMBER_RE.match(text) and (page_height is None or _y_center(region) > page_height * 0.82):
        return "page_number"
    if text.strip().startswith(("†", "*", "1)", "2)")) and len(text) < 220 and label in ("text", "note"):
        return "footnote" if any(word in label for word in ("note",)) else "text"
    return "text"


def _y_center(region: dict) -> float:
    box = region_bbox(region)
    return (box[1] + box[3]) / 2 if box else 0.0


def _x_center(region: dict) -> float:
    box = region_bbox(region)
    return (box[0] + box[2]) / 2 if box else 0.0


def _letter_count(regions: list[dict]) -> int:
    return sum(1 for item in regions for ch in str(item.get("text") or "") if ch.isalpha())


def _text_direction(regions: list[dict]) -> str:
    return detect_direction(regions)


def _axis_gaps(spans: list[tuple[float, float]], minimum: float) -> list[tuple[float, float]]:
    if len(spans) < 2:
        return []
    ordered = sorted(spans)
    merged: list[list[float]] = []
    for lo, hi in ordered:
        if not merged or lo > merged[-1][1]:
            merged.append([lo, hi])
        else:
            merged[-1][1] = max(merged[-1][1], hi)
    return [(merged[i][1], merged[i + 1][0]) for i in range(len(merged) - 1)
            if merged[i + 1][0] - merged[i][1] >= minimum]


def _split_by_x(group: list[dict], minimum_gap: float) -> list[list[dict]]:
    spans = [(box[0], box[2]) for item in group if (box := region_bbox(item)) is not None]
    if len(spans) < 2:
        return []
    gaps = _axis_gaps(spans, minimum_gap)
    if not gaps:
        return []
    # Split at every real vertical gap. This gives 2 columns for one gutter
    # and 3 columns when two clean gutters exist.
    gaps.sort(key=lambda pair: pair[0])
    groups: list[list[dict]] = []
    current: list[dict] = []
    gap_index = 0
    sorted_items = sorted(group, key=lambda item: (region_bbox(item) or (0, 0, 0, 0))[0])
    for item in sorted_items:
        box = region_bbox(item)
        if box is None:
            current.append(item)
            continue
        x1 = box[0]
        while gap_index < len(gaps) and x1 >= gaps[gap_index][1]:
            if current:
                groups.append(current)
                current = []
            gap_index += 1
        current.append(item)
    if current:
        groups.append(current)
    if len(groups) < 2:
        return []
    # Reject a gap that only separates a tiny page number or a decorative mark.
    for part in groups:
        letters = _letter_count(part)
        if len(part) < 2 and letters < 12:
            return []
    return groups


def _split_by_y(group: list[dict], minimum_gap: float) -> list[list[dict]]:
    spans = [(box[1], box[3]) for item in group if (box := region_bbox(item)) is not None]
    if len(spans) < 2:
        return []
    gaps = _axis_gaps(spans, minimum_gap)
    if not gaps:
        return []
    ordered = sorted(group, key=lambda item: (region_bbox(item) or (0, 0, 0, 0))[1])
    groups: list[list[dict]] = []
    current: list[dict] = []
    gap_index = 0
    for item in ordered:
        box = region_bbox(item)
        if box is None:
            current.append(item)
            continue
        while gap_index < len(gaps) and box[1] >= gaps[gap_index][1]:
            if current:
                groups.append(current)
                current = []
            gap_index += 1
        current.append(item)
    if current:
        groups.append(current)
    return groups if len(groups) > 1 else []


def _row_like(group: list[dict]) -> bool:
    boxes = [box for item in group if (box := region_bbox(item)) is not None]
    if len(boxes) < 2:
        return False
    heights = sorted(max(1.0, box[3] - box[1]) for box in boxes)
    widths = sorted(max(1.0, box[2] - box[0]) for box in boxes)
    centers = [(box[1] + box[3]) / 2 for box in boxes]
    median_h = heights[len(heights) // 2]
    median_w = widths[len(widths) // 2]
    center_spread = max(centers) - min(centers)
    total_w = max(box[2] for box in boxes) - min(box[0] for box in boxes)
    # Side-by-side fields share one row and use separate horizontal spans. A
    # column of stacked paragraphs or a multi-row column layout does not have
    # all region centers on one row.
    return center_spread <= median_h * 0.8 and total_w > median_w * 1.4


def _is_separator_region(region: dict, group_width: float) -> bool:
    box = region_bbox(region)
    if box is None:
        return False
    cls = classify_region(region)
    broad = (box[2] - box[0]) >= group_width * 0.55
    if cls in {"table", "heading", "footnote", "page_number"}:
        return broad or cls == "page_number"
    return cls == "figure" and broad


def _split_bands_by_separator(group: list[dict], minimum_gap: float) -> list[list[dict]]:
    """Split horizontal bands only at gaps next to a full-width separator.

    This prevents a two-column page from being cut into rows before the
    columns are read. Heading, table, footnote and page-number bands split;
    gaps between ordinary column paragraphs do not.
    """
    bands = _split_by_y(group, minimum_gap)
    if len(bands) < 2:
        return []
    boxes = [box for item in group if (box := region_bbox(item)) is not None]
    if not boxes:
        return []
    group_width = max(box[2] for box in boxes) - min(box[0] for box in boxes)
    # A band with a clean internal column split marks a column region below
    # or above a full-width block (for example authors above a two-column
    # abstract block). Adjacent column bands (row 1 and row 2 of the same two
    # columns) are merged back so columns are read whole, not interleaved.
    sep_flags = [any(_is_separator_region(item, group_width) for item in band) for band in bands]
    col_flags = [len(_split_by_x(band, minimum_gap)) >= 2 for band in bands]
    merged: list[list[dict]] = []
    merged_sep: list[bool] = []
    merged_col: list[bool] = []
    for index, band in enumerate(bands):
        if not merged:
            merged.append(list(band)); merged_sep.append(sep_flags[index]); merged_col.append(col_flags[index])
            continue
        split_here = sep_flags[index] or merged_sep[-1] or (col_flags[index] != merged_col[-1])
        if split_here:
            merged.append(list(band))
            merged_sep.append(sep_flags[index]); merged_col.append(col_flags[index])
        else:
            merged[-1].extend(band)
            merged_sep[-1] = merged_sep[-1] or sep_flags[index]
            merged_col[-1] = merged_col[-1] or col_flags[index]
    return merged if len(merged) > 1 else []


def _order_group(group: list[dict], page_direction: str, min_col_gap: float, min_row_gap: float, stats: dict) -> list[dict]:
    if len(group) <= 1:
        return list(group)

    # A row of side-by-side fields is not a multi-column page. Order it using
    # the region-level text direction.
    if _row_like(group):
        row_direction = _text_direction(group)
        ordered = sorted(group, key=lambda item: _x_center(item), reverse=row_direction == "rtl")
        for item in ordered:
            item["text_direction"] = row_direction
        stats["row_groups"] += 1
        return ordered

    # A clean vertical whitespace corridor gives columns. Order the columns
    # left-to-right or right-to-left from the script of this band.
    column_groups = _split_by_x(group, min_col_gap)
    if column_groups:
        band_direction = _text_direction(group)
        column_groups = sorted(
            column_groups,
            key=lambda part: min((region_bbox(item) or (0, 0, 0, 0))[0] for item in part),
            reverse=band_direction == "rtl",
        )
        stats["columns_detected"] = max(stats["columns_detected"], len(column_groups))
        stats["column_cuts"] += 1
        for column in column_groups:
            for item in column:
                item["column_direction"] = band_direction
        result: list[dict] = []
        for column in column_groups:
            result.extend(_order_group(column, band_direction, min_col_gap, min_row_gap, stats))
        return result

    # Split horizontal bands only at full-width separators (heading, table,
    # figure, footnote, page number). Column-to-column paragraph gaps stay in
    # one band so the vertical split above can read a full column at a time.
    bands = _split_bands_by_separator(group, min_row_gap)
    if bands:
        stats["row_cuts"] += 1
        result = []
        for band in bands:
            result.extend(_order_group(band, page_direction, min_col_gap, min_row_gap, stats))
        return result

    # No whitespace cut is available: a compact stack inside one column.
    ordered = sorted(group, key=lambda item: (_y_center(item), _x_center(item) if page_direction == "ltr" else -_x_center(item)))
    for item in ordered:
        item["text_direction"] = _text_direction([item]) if _letter_count([item]) >= 8 else page_direction
    stats["stacks"] += 1
    return ordered


def order_regions(
    regions: list[dict],
    page_width: float | None = None,
    page_height: float | None = None,
    direction: str = "auto",
) -> tuple[list[dict], dict]:
    """Return (ordered copies, metadata). Original bbox/points/text are kept."""
    items = [deepcopy(region) for region in (regions or [])]
    for position, item in enumerate(items):
        item.setdefault("layout_index", item.get("index", position + 1))
        item["_original_position"] = position
    boxes = [box for item in items if (box := region_bbox(item)) is not None]
    if not boxes:
        info = {
            "applied": False, "direction": "rtl" if direction == "rtl" else "ltr",
            "columns_detected": 0, "changed": False, "reason": "no bounding boxes",
        }
        return items, info

    extent_w = max(b[2] for b in boxes) - min(b[0] for b in boxes)
    extent_h = max(b[3] for b in boxes) - min(b[1] for b in boxes)
    width = float(page_width or max(b[2] for b in boxes) or extent_w or 1.0)
    height = float(page_height or max(b[3] for b in boxes) or extent_h or 1.0)
    min_col_gap = max(8.0, width * 0.018)
    min_row_gap = max(8.0, height * 0.009)
    page_direction = detect_direction(items) if direction == "auto" else ("rtl" if direction == "rtl" else "ltr")

    stats = {"columns_detected": 0, "column_cuts": 0, "row_cuts": 0, "row_groups": 0, "stacks": 0}
    ordered = _order_group(items, page_direction, min_col_gap, min_row_gap, stats)
    changed = [id(item) for item in ordered] != [id(item) for item in sorted(items, key=lambda it: it["_original_position"])]

    for order_index, item in enumerate(ordered, 1):
        item.pop("_original_position", None)
        item["reading_order"] = order_index
        item["order"] = order_index
        item["index"] = order_index
        item["region_class"] = classify_region(item, height)
        item.setdefault("text_direction", _text_direction([item]) if _letter_count([item]) >= 8 else page_direction)
    info = {
        "applied": True,
        "direction": page_direction,
        "columns_detected": stats["columns_detected"],
        "changed": changed,
        "column_cuts": stats["column_cuts"],
        "row_cuts": stats["row_cuts"],
        "row_groups": stats["row_groups"],
        "method": "recursive layout bounding-box whitespace cuts with region labels",
        "preserved_geometry": True,
    }
    return ordered, info


def rebuild_markdown(regions: list[dict]) -> str:
    parts = [str(region.get("text") or "").strip() for region in regions]
    return "\n\n".join(part for part in parts if part)
