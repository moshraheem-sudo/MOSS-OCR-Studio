"""Arabic page-furniture recognition helpers for PaddleOCR-VL parse output.

The helpers classify regions as decorative page furniture (page numbers,
repeated headers/footers) versus meaningful document content (footnotes,
captions, references, journal metadata, dates). Original text and bounding
boxes are never removed; callers may optionally exclude repeated furniture
from a normalized output while keeping it in the primary text.
"""
from __future__ import annotations

import re
from typing import Iterable

from reading_order import PAGE_NUMBER_RE, is_arabic_char, arabic_ratio

ARABIC_DIGITS = "\u0660\u0661\u0662\u0663\u0664\u0665\u0666\u0667\u0668\u0669"
WESTERN_DIGITS = "0123456789"
ALL_DIGITS = ARABIC_DIGITS + WESTERN_DIGITS + "\u06f0\u06f1\u06f2\u06f3\u06f4\u06f5\u06f6\u06f7\u06f8\u06f9"

PAGE_NUMBER_LABELS = {"page_number", "page_number_text", "number", "pagination"}
FOOTNOTE_LABELS = {"footnote", "footnotes", "note", "footer", "page_footnote", "endnote"}
HEADER_LABELS = {"header", "page_header", "running_head", "running_header", "title", "doc_title"}
CAPTION_LABELS = {"caption", "figure_caption", "table_caption", "table_title"}
REFERENCE_LABELS = {"reference", "references", "bibliography", "citation"}

# Footnote markers: Arabic-Indic or western digits followed by ) or . or ،
FOOTNOTE_MARKER_RE = re.compile(r"^\s*[\u2020\u2021*†‡]?\s*[\(]?\s*[\d" + ARABIC_DIGITS + r"\u06f0-\u06f9]{1,3}\s*[\)\.\u060c:]\s*")
ARABIC_DATE_RE = re.compile(r"\d{1,4}\s*(?:/|-|\u066b)\s*\d{1,2}\s*(?:/|-|\u066b)\s*\d{1,4}")
ARABIC_MONTHS = ("يناير", "فبراير", "مارس", "أبريل", "ابريل", "مايو", "يونيو", "يوليو", "أغسطس", "اغسطس", "سبتمبر", "أكتوبر", "اكتوبر", "نوفمبر", "ديسمبر", "كانون", "شباط", "آذار", "نيسان", "أيار", "حزيران", "تموز", "آب", "أيلول", "تشرين", "كانون")
JOURNAL_META_KEYWORDS = ("مجلة", "المجلة", "العدد", "المجلد", "issn", "vol", "no.", "volume", "issue")


def is_page_number_text(text: str) -> bool:
    text = str(text or "").strip()
    if not text:
        return False
    if PAGE_NUMBER_RE.match(text):
        return True
    # Pure digits (Arabic-Indic or western) within a short length.
    stripped = text.strip(" \t-–—/()[]")
    if stripped and all(ch in ALL_DIGITS for ch in stripped) and len(stripped) <= 5:
        return True
    return False


def is_footnote_marker(text: str) -> bool:
    text = str(text or "").strip()
    if not text:
        return False
    return bool(FOOTNOTE_MARKER_RE.match(text))


def is_journal_metadata(text: str) -> bool:
    lowered = str(text or "").lower()
    return any(kw in lowered for kw in JOURNAL_META_KEYWORDS)


def is_date_text(text: str) -> bool:
    text = str(text or "")
    if ARABIC_DATE_RE.search(text):
        return True
    # Western date like 2026-12-29 or 29/12/2026
    if re.search(r"\b\d{1,4}[-/]\d{1,2}[-/]\d{1,4}\b", text):
        return True
    # Arabic prose date: digits + Arabic month name.
    if re.search(r"\d", text) and any(m in text for m in ARABIC_MONTHS):
        return True
    return False


def classify_furniture(region: dict, page_height: float | None = None) -> str:
    """Return one of: 'page_number', 'header', 'footer', 'footnote',
    'caption', 'reference', 'content', 'unknown'."""
    label = str(region.get("label") or region.get("block_label") or "").strip().lower()
    text = str(region.get("text") or "").strip()
    bbox = region.get("bbox")
    y_center = None
    if isinstance(bbox, (list, tuple)) and len(bbox) == 4:
        try:
            y_center = (float(bbox[1]) + float(bbox[3])) / 2.0
        except (TypeError, ValueError):
            y_center = None

    if label in PAGE_NUMBER_LABELS or is_page_number_text(text):
        return "page_number"
    if label in CAPTION_LABELS:
        return "caption"
    if label in REFERENCE_LABELS or "reference" in label:
        return "reference"
    if label in FOOTNOTE_LABELS:
        if is_footnote_marker(text) or text.lower().startswith("footnote") or text.lower().startswith("حاشية"):
            return "footnote"
        if y_center is not None and page_height is not None and y_center > page_height * 0.82:
            return "footer"
        return "footnote"
    if label in HEADER_LABELS:
        if y_center is not None and page_height is not None and y_center < page_height * 0.12:
            return "header"
        return "content"
    if is_journal_metadata(text):
        return "header"
    if is_date_text(text) and y_center is not None and page_height is not None and y_center > page_height * 0.82:
        return "footer"
    return "content"


def is_repeated_furniture(region: dict, previous_pages: Iterable[dict] | None = None) -> bool:
    """Heuristic: a header/footer is repeated if an identical normalized text
    appears in a previous page's furniture. Never removes; only flags."""
    text = " ".join(str(region.get("text") or "").split())
    if not text:
        return False
    if previous_pages is None:
        return False
    for page in previous_pages:
        for other in page.get("regions", []) or []:
            if classify_furniture(other, page.get("height")) in {"header", "footer", "page_number"}:
                other_text = " ".join(str(other.get("text") or "").split())
                if other_text and other_text == text:
                    return True
    return False


def filter_page_furniture(regions: list[dict], page_height: float | None = None,
                          exclude_repeated: bool = False,
                          previous_pages: Iterable[dict] | None = None) -> dict:
    """Return {'content': [...], 'furniture': [...]} without mutating input.

    `content` keeps all meaningful regions including footnotes and captions.
    `furniture` lists page numbers and repeated headers/footers when
    `exclude_repeated` is set; otherwise furniture is reported but content
    still includes everything (no silent removal).
    """
    content: list[dict] = []
    furniture: list[dict] = []
    for region in regions or []:
        kind = classify_furniture(region, page_height)
        repeated = is_repeated_furniture(region, previous_pages) if exclude_repeated else False
        if kind in {"page_number"} or (exclude_repeated and repeated and kind in {"header", "footer"}):
            furniture.append({"region": region, "kind": kind, "repeated": repeated})
        else:
            content.append(region)
    return {"content": content, "furniture": furniture}


def arabic_digit_variants(text: str) -> list[str]:
    """Return the text with Arabic-Indic, Persian and western digit variants.

    Useful for matching page numbers regardless of numeral script.
    """
    text = str(text or "")
    variants = {text}
    # Arabic-Indic -> western
    variants.add(text.translate(str.maketrans(ARABIC_DIGITS, WESTERN_DIGITS)))
    # Persian -> western
    persian = "\u06f0\u06f1\u06f2\u06f3\u06f4\u06f5\u06f6\u06f7\u06f8\u06f9"
    variants.add(text.translate(str.maketrans(persian, WESTERN_DIGITS)))
    # western -> Arabic-Indic
    variants.add(text.translate(str.maketrans(WESTERN_DIGITS, ARABIC_DIGITS)))
    return sorted(variants)
