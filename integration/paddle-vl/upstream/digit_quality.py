"""Isolated quality helper for suspicious Arabic-Indic digit substitutions.

Document Parsing can replace Arabic-Indic digits with symbols such as
'∨', '∧', or '•'. When that pattern appears, the affected crop is retried
once with the Plain OCR prompt. The retry replaces the text only when it
contains fewer suspicious symbols and more Arabic-Indic digits. The helper
does not run for ordinary text, so normal pages are unchanged.
"""
from __future__ import annotations

import re

SUSPICIOUS_SYMBOLS = set("∨∧•□�Δλ")
ARABIC_INDIC = set("٠١٢٣٤٥٦٧٨٩")
SUSPICIOUS_RUN_RE = re.compile(r"[∨∧•□�Δλ]{2,}")


def needs_digit_repair(text: str) -> bool:
    if not text or not text.strip():
        return False
    has_suspicious = any(ch in SUSPICIOUS_SYMBOLS for ch in text)
    if not has_suspicious:
        return False
    has_digit = any(ch.isdigit() for ch in text)
    has_indic = any(ch in ARABIC_INDIC for ch in text)
    has_run = SUSPICIOUS_RUN_RE.search(text) is not None
    return has_run or (has_digit and has_suspicious) or has_indic


def suspicious_count(text: str) -> int:
    return sum(1 for ch in text if ch in SUSPICIOUS_SYMBOLS)


def arabic_indic_count(text: str) -> int:
    return sum(1 for ch in text if ch in ARABIC_INDIC)


def choose_digit_repair(old: str, retry: str) -> str:
    """Return the safer text between the original and one OCR retry."""
    old = (old or "").strip()
    retry = (retry or "").strip()
    if not retry:
        return old
    if len(retry) > max(len(old) * 2, len(old) + 24):
        return old
    old_bad = suspicious_count(old)
    new_bad = suspicious_count(retry)
    old_indic = arabic_indic_count(old)
    new_indic = arabic_indic_count(retry)
    if new_bad < old_bad and (new_indic > old_indic or new_bad == 0):
        return retry
    return old
