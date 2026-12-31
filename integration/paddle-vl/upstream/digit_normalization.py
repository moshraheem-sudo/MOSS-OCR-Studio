"""Optional numeric normalization kept separate from the original OCR text.

The main OCR output always keeps the original Unicode characters. These helpers
only build an additional normalized string for search, matching or arithmetic.
"""
from __future__ import annotations

import re

ARABIC_INDIC_DIGITS = "\u0660\u0661\u0662\u0663\u0664\u0665\u0666\u0667\u0668\u0669"
PERSIAN_DIGITS = "\u06f0\u06f1\u06f2\u06f3\u06f4\u06f5\u06f6\u06f7\u06f8\u06f9"
WESTERN_DIGITS = "0123456789"
_TO_WESTERN = {ord(ch): str(i) for i, ch in enumerate(ARABIC_INDIC_DIGITS)}
_TO_WESTERN.update({ord(ch): str(i) for i, ch in enumerate(PERSIAN_DIGITS)})
# Arabic decimal separator (U+066B) and Arabic thousands separator (U+066C).
_TO_WESTERN[0x066B] = "."
_TO_WESTERN[0x066C] = ","


def numeral_scripts(text: str) -> dict:
    """Report which numeral scripts occur in the text without changing it."""
    text = str(text or "")
    return {
        "western": sum(ch in WESTERN_DIGITS for ch in text),
        "arabic_indic": sum(ch in ARABIC_INDIC_DIGITS for ch in text),
        "persian": sum(ch in PERSIAN_DIGITS for ch in text),
        "arabic_decimal_separator": text.count("\u066b"),
        "arabic_thousands_separator": text.count("\u066c"),
    }


def normalize_numeric_text(text: str, preserve_original: bool = True) -> str:
    """Return a separate western-digit copy. Never mutates the OCR string.

    Arabic-Indic and Persian digits become ASCII digits. Arabic decimal and
    thousands separators become '.' and ','. Letters, diacritics, punctuation
    and spacing are otherwise unchanged. `preserve_original` exists only as a
    documentation flag; the input is always left unchanged.
    """
    _ = preserve_original
    return str(text or "").translate(_TO_WESTERN)


def normalize_one_number(token: str) -> str:
    """Normalize one numeric token (digits plus separators) to western form."""
    return str(token or "").translate(_TO_WESTERN)


def has_non_western_digits(text: str) -> bool:
    scripts = numeral_scripts(text)
    return scripts["arabic_indic"] > 0 or scripts["persian"] > 0


def normalize_numeric_regions(regions: list[dict]) -> list[dict]:
    """Optional parallel region copy with `numeric_text` and script counts."""
    output = []
    for region in regions or []:
        item = dict(region)
        original = str(region.get("text") or "")
        item["numeric_text"] = normalize_numeric_text(original)
        item["numeral_scripts"] = numeral_scripts(original)
        output.append(item)
    return output


def parse_numeric_tokens(text: str) -> list[str]:
    """Extract number-like tokens from the separate normalized text."""
    normalized = normalize_numeric_text(text)
    return re.findall(r"[+-]?\d+(?:[.,]\d+)?(?:\s*%)?", normalized)
