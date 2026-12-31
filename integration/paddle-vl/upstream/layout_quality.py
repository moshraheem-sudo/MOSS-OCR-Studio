"""Isolated two-column layout improvement for PaddleOCR-VL Document Parsing.

This module is separate from pagination and checkpointing. It only runs for
parse requests when a confident central whitespace gutter is detected. If the
detector or merge fails, the caller falls back to the normal full-page parse.
"""
from __future__ import annotations

from pathlib import Path
import re

try:
    from footer_quality import classify_furniture as _classify_furniture
except Exception:  # pragma: no cover - optional module
    _classify_furniture = None


def should_split_result(result: dict) -> bool:
    """Detect the known failure: two text columns folded into one table block."""
    regions = result.get("regions") or []
    if len(regions) != 1:
        return False
    region = regions[0]
    label = str(region.get("label") or "").lower()
    text = str(region.get("text") or result.get("text") or "")
    lowered = text.lower()
    if label != "table" or "<table" not in lowered:
        return False
    rows = lowered.count("<tr")
    if rows < 3 or lowered.count("<td") < rows * 2:
        return False
    plain = re.sub(r"<[^>]+>", " ", lowered)
    letters = sum(1 for ch in plain if ch.isalpha())
    return letters >= 40


def detect_two_column_gutter(image_path: Path) -> int | None:
    """Return the x pixel of a confident vertical white gutter, or None."""
    try:
        import numpy as np
        from PIL import Image
    except Exception:
        return None
    try:
        with Image.open(image_path) as img:
            gray = img.convert("L")
            width, height = gray.size
            if width < 500 or height < 400:
                return None
            arr = np.asarray(gray, dtype=np.uint8)
    except Exception:
        return None

    x0, x1 = int(width * 0.06), int(width * 0.94)
    y0, y1 = int(height * 0.06), int(height * 0.94)
    if x1 - x0 < 200 or y1 - y0 < 100:
        return None
    band = arr[y0:y1, x0:x1]
    if band.size == 0:
        return None
    # Trim to the vertical extent that contains ink so sparse test pages work too.
    row_ink = (band < 180).mean(axis=1)
    active_rows = np.where(row_ink > 0.0008)[0]
    if active_rows.size < 8:
        return None
    top = max(0, int(active_rows[0]))
    bottom = min(band.shape[0], int(active_rows[-1]) + 1)
    if bottom - top < 40:
        return None
    band = band[top:bottom, :]
    y0 = y0 + top
    y1 = y0 + (bottom - top)
    ink = (band < 180).mean(axis=0)
    if ink.size < 10:
        return None
    kernel = 5
    smooth = np.convolve(ink, np.ones(kernel) / kernel, mode="same")
    threshold = 0.002
    lo, hi = int(smooth.size * 0.28), int(smooth.size * 0.72)
    best: tuple[int, int] | None = None
    start: int | None = None
    for i in range(lo, hi):
        if smooth[i] <= threshold:
            if start is None:
                start = i
        else:
            if start is not None:
                if best is None or (i - start) > (best[1] - best[0]):
                    best = (start, i)
                start = None
    if start is not None and (best is None or (hi - start) > (best[1] - best[0])):
        best = (start, hi)
    if best is None:
        return None
    gutter_width = best[1] - best[0]
    if gutter_width < width * 0.025 or gutter_width > width * 0.45:
        return None
    left_ink = (arr[y0:y1, x0:x0 + best[0]] < 180).mean()
    right_ink = (arr[y0:y1, x0 + best[1]:x1] < 180).mean()
    if left_ink < 0.01 or right_ink < 0.01:
        return None
    center = x0 + (best[0] + best[1]) // 2
    # Require a clean central divider through the text extent too.
    div_top = y0 + int((y1 - y0) * 0.15)
    div_bottom = y0 + int((y1 - y0) * 0.85)
    mid = arr[div_top:div_bottom, max(0, center - 4):min(width, center + 4)]
    if mid.size == 0 or (mid < 180).mean() > 0.01:
        return None
    return int(center)


def split_columns(image_path: Path, gutter: int, left_path: Path, right_path: Path) -> tuple[int, int]:
    from PIL import Image
    with Image.open(image_path) as img:
        rgb = img.convert("RGB")
        width, height = rgb.size
        rgb.crop((0, 0, max(1, gutter), height)).save(left_path, format="PNG")
        rgb.crop((min(width - 1, gutter), 0, width, height)).save(right_path, format="PNG")
        return width, height


def merge_column_results(
    left: dict,
    right: dict,
    gutter: int,
    full_width: int,
    full_height: int,
) -> dict:
    """Merge left-column and right-column parse results in reading order."""
    regions: list[dict] = []
    for src, offset in ((left, 0), (right, gutter)):
        for region in src.get("regions", []):
            item = dict(region)
            item["index"] = len(regions) + 1
            item["order"] = len(regions) + 1
            item["points"] = [[round(float(p[0]) + offset, 1), round(float(p[1]), 1)] for p in region.get("points", [])]
            bbox = region.get("bbox")
            if isinstance(bbox, list) and len(bbox) == 4:
                item["bbox"] = [float(bbox[0]) + offset, bbox[1], float(bbox[2]) + offset, bbox[3]]
            item["image_url"] = None
            regions.append(item)

    left_text = str(left.get("text") or "").strip()
    right_text = str(right.get("text") or "").strip()
    text = left_text + ("\n\n" if left_text and right_text else "") + right_text
    left_md = str(left.get("markdown") or "").strip()
    right_md = str(right.get("markdown") or "").strip()
    markdown = left_md + ("\n\n" if left_md and right_md else "") + right_md
    return {
        "task": "parse",
        "model": left.get("model") or right.get("model"),
        "text": text,
        "markdown": markdown,
        "regions": regions,
        "cropped_images": [],
        "image_width": full_width,
        "image_height": full_height,
        "elapsed_seconds": round(float(left.get("elapsed_seconds") or 0) + float(right.get("elapsed_seconds") or 0), 3),
        "generation_tokens": int(left.get("generation_tokens") or 0) + int(right.get("generation_tokens") or 0),
        "generation_tps": 0.0,
        "max_new_tokens": max(int(left.get("max_new_tokens") or 0), int(right.get("max_new_tokens") or 0)),
        "repetition_penalty": left.get("repetition_penalty") or right.get("repetition_penalty"),
        "repetition_detected": bool(left.get("repetition_detected") or right.get("repetition_detected")),
        "repetition_stopped": bool(left.get("repetition_stopped") or right.get("repetition_stopped")),
        "retried": bool(left.get("retried") or right.get("retried")),
        "retried_regions": [],
        "partial": bool(left.get("partial") or right.get("partial")),
        "partial_regions": [],
        "ignore_figures": bool(left.get("ignore_figures") or right.get("ignore_figures")),
        "two_column_split": {
            "applied": True,
            "gutter_x": gutter,
            "left_regions": len(left.get("regions", [])),
            "right_regions": len(right.get("regions", [])),
            "reading_order": "left column then right column",
        },
    }


def detect_column_gutters(image_path: Path, max_columns: int = 3) -> list[int]:
    """Return x pixel centers of clean vertical white gutters (up to max_columns-1).

    The check uses the full ink height of the page, so a narrow gap between
    words or a short blank line does not count as a column boundary.
    """
    try:
        import numpy as np
        from PIL import Image
    except Exception:
        return []
    try:
        with Image.open(image_path) as img:
            gray = img.convert("L")
            width, height = gray.size
            if width < 600 or height < 400:
                return []
            arr = np.asarray(gray, dtype=np.uint8)
    except Exception:
        return []

    x0, x1 = int(width * 0.05), int(width * 0.95)
    y0, y1 = int(height * 0.05), int(height * 0.95)
    if x1 - x0 < 300 or y1 - y0 < 150:
        return []
    band = arr[y0:y1, x0:x1]
    row_ink = (band < 180).mean(axis=1)
    active = np.where(row_ink > 0.0008)[0]
    if active.size < 8:
        return []
    top, bottom = max(0, int(active[0])), min(band.shape[0], int(active[-1]) + 1)
    if bottom - top < 80:
        return []
    # Project only the central body band. Full-width headings at the top and
    # footnotes/page numbers at the bottom must not hide the column gutter.
    trim = int((bottom - top) * 0.10)
    body_top, body_bottom = top + trim, bottom - trim
    if body_bottom - body_top < 40:
        return []
    ink = (band[body_top:body_bottom, :] < 180).mean(axis=0)
    if ink.size < 20:
        return []
    smooth = np.convolve(ink, np.ones(5) / 5, mode="same")
    threshold = 0.002
    lo, hi = int(smooth.size * 0.16), int(smooth.size * 0.84)
    runs: list[tuple[int, int]] = []
    start: int | None = None
    for i in range(lo, hi):
        if smooth[i] <= threshold:
            if start is None:
                start = i
        elif start is not None:
            runs.append((start, i))
            start = None
    if start is not None:
        runs.append((start, hi))
    if not runs:
        return []
    min_gap = max(width * 0.020, 12)
    candidates: list[tuple[int, int, int]] = []
    for run_start, run_end in runs:
        gap = run_end - run_start
        if gap < min_gap:
            continue
        center = x0 + (run_start + run_end) // 2
        if center < width * 0.20 or center > width * 0.80:
            continue
        # Require a clean divider through most of the body height.
        div_top = y0 + body_top + int((body_bottom - body_top) * 0.10)
        div_bottom = y0 + body_bottom - int((body_bottom - body_top) * 0.10)
        mid = arr[div_top:div_bottom, max(0, center - 3):min(width, center + 4)]
        if mid.size == 0 or (mid < 180).mean() > 0.012:
            continue
        body_slice = arr[y0 + body_top:y0 + body_bottom]
        left_ink = (body_slice[:, x0:center] < 180).mean()
        right_ink = (body_slice[:, center:x1] < 180).mean()
        if left_ink < 0.0015 or right_ink < 0.0015:
            continue
        candidates.append((gap, center, run_start, run_end))

    # Pick widest non-touching gutters, at most max_columns-1.
    candidates.sort(reverse=True)
    selected: list[int] = []
    for gap, center, _, _ in candidates:
        if len(selected) >= max_columns - 1:
            break
        if all(abs(center - other) >= max(width * 0.06, 45) for other in selected):
            selected.append(center)
    selected.sort()
    if not selected:
        return []
    # Verify that every resulting column strip contains ink and is wide enough.
    bounds = [0, *selected, width]
    for left, right in zip(bounds, bounds[1:]):
        if right - left < width * 0.12:
            return []
        strip = arr[y0 + body_top:y0 + body_bottom, left:right]
        if strip.size == 0 or (strip < 180).mean() < 0.0015:
            return []
    return selected


def split_columns_n(image_path: Path, gutters: list[int], out_dir: Path) -> tuple[list[tuple[Path, int, int]], int, int]:
    """Crop each column strip and return [(path, x_offset, width)], full_w, full_h."""
    from PIL import Image
    out_dir.mkdir(parents=True, exist_ok=True)
    parts: list[tuple[Path, int, int]] = []
    with Image.open(image_path) as img:
        rgb = img.convert("RGB")
        width, height = rgb.size
        bounds = [0, *sorted(gutters), width]
        for index, (left, right) in enumerate(zip(bounds, bounds[1:]), 1):
            path = out_dir / f"column-{index}.png"
            rgb.crop((left, 0, right, height)).save(path, format="PNG")
            parts.append((path, left, right - left))
        return parts, width, height


def _is_heading_region(region: dict) -> bool:
    label = str(region.get("label") or "").lower()
    text = str(region.get("text") or "").strip()
    return (
        any(word in label for word in ("title", "heading", "header"))
        or text.startswith("#")
    )


def _merge_top_headings(regions: list[dict], full_width: int, full_height: int) -> None:
    """Merge heading fragments that were split across column crops."""
    candidates: list[dict] = []
    for region in regions:
        bbox = region.get("bbox")
        if not (isinstance(bbox, list) and len(bbox) == 4):
            continue
        center_y = (float(bbox[1]) + float(bbox[3])) / 2.0
        if center_y > full_height * 0.11:
            continue
        # Top-band regions are usually a split page title. Merge them even when
        # a column crop labeled the fragment as ordinary text.
        candidates.append(region)
    if len(candidates) < 2:
        return
    # Only merge fragments that together span a meaningful part of the page.
    min_x = min(float(r["bbox"][0]) for r in candidates)
    max_x = max(float(r["bbox"][2]) for r in candidates)
    if max_x - min_x < full_width * 0.20:
        return
    merged_text = " ".join(str(r.get("text") or "").strip() for r in candidates if str(r.get("text") or "").strip())
    if not merged_text.strip():
        return
    merged_bbox = [min_x, min(r["bbox"][1] for r in candidates), max_x, max(r["bbox"][3] for r in candidates)]
    for region in candidates:
        try:
            regions.remove(region)
        except ValueError:
            pass
    merged = {
        "index": 1,
        "order": 1,
        "layout_index": candidates[0].get("layout_index"),
        "reading_order": 1,
        "label": "doc_title",
        "text": merged_text,
        "points": [[merged_bbox[0], merged_bbox[1]], [merged_bbox[2], merged_bbox[1]], [merged_bbox[2], merged_bbox[3]], [merged_bbox[0], merged_bbox[3]]],
        "bbox": merged_bbox,
        "image_url": None,
    }
    regions.insert(0, merged)
    for index, region in enumerate(regions, 1):
        region["index"] = index
        region["order"] = index
        region["reading_order"] = index


def _move_tables_to_end(regions: list[dict]) -> None:
    """Move full-width table regions after all body columns."""
    tables: list[dict] = []
    rest: list[dict] = []
    for region in regions:
        label = str(region.get("label") or "").lower()
        text = str(region.get("text") or "").lower()
        if "table" in label or "<table" in text or "<tr" in text:
            tables.append(region)
        else:
            rest.append(region)
    if not tables:
        return
    # Keep footnotes after tables; reorder: body, tables, footnotes.
    footnotes: list[dict] = []
    body: list[dict] = []
    for region in rest:
        label = str(region.get("label") or "").lower()
        text = str(region.get("text") or "").strip().lower()
        if "footnote" in label or "footer" in label or text.startswith("footnote"):
            footnotes.append(region)
        else:
            body.append(region)
    regions[:] = body + tables + footnotes
    for index, region in enumerate(regions, 1):
        region["index"] = index
        region["order"] = index
        region["reading_order"] = index


def _move_footnotes_to_end(regions: list[dict]) -> None:
    """Move footnote/footer regions after all body columns."""
    footnotes: list[dict] = []
    rest: list[dict] = []
    for region in regions:
        label = str(region.get("label") or "").lower()
        text = str(region.get("text") or "").strip().lower()
        is_foot = (
            "footnote" in label
            or "footer" in label
            or text.startswith("footnote")
            or text.startswith("footnote:")
            or text.startswith("حاشية")
        )
        if not is_foot and _classify_furniture is not None:
            try:
                kind = _classify_furniture(region, None)
                if kind in {"footnote", "footer"}:
                    is_foot = True
            except Exception:
                pass
        if is_foot:
            footnotes.append(region)
        else:
            rest.append(region)
    if not footnotes:
        return
    regions[:] = rest + footnotes
    for index, region in enumerate(regions, 1):
        region["index"] = index
        region["order"] = index
        region["reading_order"] = index


def merge_column_results_multi(
    parts: list[dict],
    full_width: int,
    full_height: int,
    direction: str = "auto",
    gutters: list[int] | None = None,
) -> dict:
    """Merge column parse results in LTR or RTL reading order.

    Each part is {"result": parse_dict, "offset": x_start_in_full_page}.
    Original local boxes are shifted back to full-page coordinates. Arabic
    pages read the right column first, then the next column to its left.
    """
    if not parts:
        raise ValueError("merge_column_results_multi needs at least one column")

    def arabic_ratio(text: str) -> float:
        letters = [ch for ch in text if ch.isalpha()]
        if not letters:
            return 0.0
        arabic = sum(1 for ch in letters if 0x0600 <= ord(ch) <= 0x06FF or 0x0750 <= ord(ch) <= 0x077F or 0x08A0 <= ord(ch) <= 0x08FF or 0xFB50 <= ord(ch) <= 0xFEFF)
        return arabic / len(letters)

    if direction == "auto":
        joined = "\n".join(str(part["result"].get("text") or "") for part in parts)
        direction = "rtl" if arabic_ratio(joined) >= 0.35 else "ltr"
    direction = "rtl" if direction == "rtl" else "ltr"
    ordered_parts = sorted(parts, key=lambda part: int(part.get("offset") or 0), reverse=direction == "rtl")

    regions: list[dict] = []
    texts: list[str] = []
    markdowns: list[str] = []
    elapsed = 0.0
    tokens = 0
    retried = False
    partial = False
    for part in ordered_parts:
        src = part["result"]
        offset = int(part.get("offset") or 0)
        local_regions = src.get("regions", []) or []
        for region in local_regions:
            item = dict(region)
            item["index"] = len(regions) + 1
            item["order"] = len(regions) + 1
            item["layout_index"] = region.get("layout_index", region.get("index"))
            item["reading_order"] = len(regions) + 1
            item["points"] = [[round(float(p[0]) + offset, 1), round(float(p[1]), 1)] for p in region.get("points", [])]
            bbox = region.get("bbox")
            if isinstance(bbox, list) and len(bbox) == 4:
                item["bbox"] = [float(bbox[0]) + offset, bbox[1], float(bbox[2]) + offset, bbox[3]]
            item["image_url"] = None
            regions.append(item)
        text = str(src.get("text") or "").strip()
        if text:
            texts.append(text)
        md = str(src.get("markdown") or "").strip()
        if md:
            markdowns.append(md)
        elapsed += float(src.get("elapsed_seconds") or 0)
        tokens += int(src.get("generation_tokens") or 0)
        retried = retried or bool(src.get("retried"))
        partial = partial or bool(src.get("partial"))

    # Full-width headings are split by the column crops. Merge the top-band
    # heading fragments back into one heading so the page title is not repeated
    # or broken across columns.
    _merge_top_headings(regions, full_width, full_height)
    _move_tables_to_end(regions)
    _move_footnotes_to_end(regions)

    text = "\n\n".join(
        str(region.get("text") or "").strip()
        for region in regions
        if str(region.get("text") or "").strip()
        and str(region.get("label") or "").strip().lower() not in {"number", "page_number", "pagination"}
        and not str(region.get("text") or "").strip().isdigit()
    )
    markdown = text
    return {
        "task": "parse",
        "model": ordered_parts[0]["result"].get("model"),
        "text": text,
        "markdown": markdown,
        "regions": regions,
        "cropped_images": [],
        "image_width": full_width,
        "image_height": full_height,
        "elapsed_seconds": round(elapsed, 3),
        "generation_tokens": tokens,
        "generation_tps": 0.0,
        "max_new_tokens": max(int(part["result"].get("max_new_tokens") or 0) for part in ordered_parts),
        "repetition_penalty": ordered_parts[0]["result"].get("repetition_penalty"),
        "repetition_detected": any(bool(part["result"].get("repetition_detected")) for part in ordered_parts),
        "repetition_stopped": any(bool(part["result"].get("repetition_stopped")) for part in ordered_parts),
        "retried": retried,
        "retried_regions": [],
        "partial": partial,
        "partial_regions": [],
        "ignore_figures": bool(ordered_parts[0]["result"].get("ignore_figures")),
        "two_column_split": {
            "applied": True,
            "columns": len(ordered_parts),
            "gutters": gutters or [],
            "direction": direction,
            "reading_order": ("right to left columns" if direction == "rtl" else "left to right columns"),
            "column_regions": [len(part["result"].get("regions", []) or []) for part in ordered_parts],
        },
        "reading_order": {
            "applied": True,
            "direction": direction,
            "columns_detected": len(ordered_parts),
            "method": "multi-column fallback with language-aware column order",
            "preserved_geometry": True,
        },
    }
