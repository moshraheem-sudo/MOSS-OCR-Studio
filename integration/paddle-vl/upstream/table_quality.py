"""HTML table parsing helpers for PaddleOCR-VL parse output.

The multi-column fixture exports a metric table as HTML. Comparing that HTML
directly to plain reference text inflates CER. These helpers parse the HTML
into rows and cells so text CER can be measured separately from table
structure accuracy. Original HTML and coordinates are preserved.
"""
from __future__ import annotations

import html
import re
from typing import List


_TABLE_RE = re.compile(r"<table\b[^>]*>(.*?)</table>", re.IGNORECASE | re.DOTALL)
_ROW_RE = re.compile(r"<tr\b[^>]*>(.*?)</tr>", re.IGNORECASE | re.DOTALL)
_CELL_RE = re.compile(r"<t[dh]\b[^>]*>(.*?)</t[dh]>", re.IGNORECASE | re.DOTALL)
_TAG_RE = re.compile(r"<[^>]+>")


def _strip_tags(fragment: str) -> str:
    text = _TAG_RE.sub(" ", fragment or "")
    text = html.unescape(text)
    return " ".join(text.split())


def has_table(text: str) -> bool:
    lowered = str(text or "").lower()
    return "<table" in lowered or "<tr" in lowered or "<td" in lowered


def parse_html_table(html_text: str) -> List[List[str]]:
    """Parse the first HTML table into a list of rows, each a list of cell text.

    Returns an empty list when no table is present. Cell text is HTML-unescaped
    and whitespace-normalized. Structure (row/cell order) is preserved.
    """
    tables = _TABLE_RE.findall(str(html_text or ""))
    if not tables:
        # Fall back to treating the whole fragment as one table.
        tables = [str(html_text or "")]
    rows: List[List[str]] = []
    for table_html in tables:
        for row_match in _ROW_RE.findall(table_html):
            cells = [_strip_tags(c) for c in _CELL_RE.findall(row_match)]
            if cells:
                rows.append(cells)
        if rows:
            break
    return rows


def parse_all_tables(html_text: str) -> List[List[List[str]]]:
    """Parse every HTML table into [table][row][cell] text."""
    result: List[List[List[str]]] = []
    tables = _TABLE_RE.findall(str(html_text or ""))
    if not tables:
        tables = [str(html_text or "")] if has_table(html_text) else []
    for table_html in tables:
        rows: List[List[str]] = []
        for row_match in _ROW_RE.findall(table_html):
            cells = [_strip_tags(c) for c in _CELL_RE.findall(row_match)]
            if cells:
                rows.append(cells)
        if rows:
            result.append(rows)
    return result


def table_to_plain_text(html_text: str, separator: str = "\t") -> str:
    """Flatten table HTML to plain text preserving cell and row order.

    Each row becomes one line; cells within a row are joined with `separator`.
    Non-table text outside the table is preserved as its own lines.
    """
    text = str(html_text or "")
    tables = _TABLE_RE.findall(text)
    if not tables:
        return _strip_tags(text)
    lines: List[str] = []
    # Replace each table with its flattened rows, keeping surrounding text.
    def repl(match: re.Match) -> str:
        rows = parse_html_table(match.group(0))
        for row in rows:
            lines.append(separator.join(row))
        return ""
    cleaned = _TABLE_RE.sub(repl, text)
    surrounding = _strip_tags(cleaned)
    if surrounding.strip():
        lines.insert(0, surrounding.strip())
    return "\n".join(line for line in lines if line.strip())


def table_structure_summary(html_text: str) -> dict:
    """Report row count, column counts and cell count for a table."""
    rows = parse_html_table(html_text)
    col_counts = [len(r) for r in rows]
    return {
        "rows": len(rows),
        "columns": max(col_counts) if col_counts else 0,
        "cells": sum(col_counts),
        "ragged": len(set(col_counts)) > 1,
        "column_counts": col_counts,
    }


def separate_text_and_table(region_or_text) -> tuple:
    """Split a region/text into (plain_text, table_html_or_None)."""
    if isinstance(region_or_text, dict):
        text = str(region_or_text.get("text") or "")
    else:
        text = str(region_or_text or "")
    if not has_table(text):
        return _strip_tags(text), None
    return table_to_plain_text(text), text if has_table(text) else None
