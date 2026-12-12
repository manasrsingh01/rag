"""Reads spreadsheets as tables with exact values, so that sums and averages can be calculated later.

Formulas are never run. The value that the spreadsheet program saved is used.
"""
from __future__ import annotations

import csv
import io
from collections.abc import Iterable, Iterator
from datetime import date, datetime, time, timedelta
from pathlib import Path

from .detect import RejectedFile, read_text

MAX_CELLS = 1_000_000
MAX_COLUMNS = 1_000
MAX_CELL_TEXT = 30_000


def _text(value) -> str:
    if value is None:
        return ""
    if isinstance(value, bool):
        return "yes" if value else "no"
    if isinstance(value, float):
        return str(int(value)) if value.is_integer() and abs(value) < 1e15 else repr(round(value, 10))
    if isinstance(value, datetime):
        return value.date().isoformat() if value.time() == time() else value.isoformat(" ", "minutes")
    if isinstance(value, (date, time, timedelta)):
        return str(value)
    return " ".join(str(value).split())[:MAX_CELL_TEXT]


def _number(text: str) -> bool:
    try:
        float(text.replace(",", "").strip("%€$£ "))
        return True
    except ValueError:
        return False


def _parts(rows: Iterable[list[str]]) -> Iterator[list[list[str]]]:
    """Separates tables that stand below each other with an empty row between them."""
    part: list[list[str]] = []
    for row in rows:
        if any(row):
            part.append(row)
        elif part:
            yield part
            part = []
    if part:
        yield part


def _header_rows(rows: list[list[str]]) -> int:
    """The first row is a header when its cells are distinct names, and the rows below hold something else."""
    first = [c for c in rows[0] if c]
    if len(rows) < 2 or len(first) < max(1, len(rows[0]) // 2) or any(_number(c) for c in first) or len(set(first)) != len(first):
        return 0
    return 1


def _blocks(rows: Iterable[list[str]], sheet: str | None) -> Iterator[dict]:
    location = {"sheet": sheet[:255]} if sheet else {}
    for part in _parts(rows):
        used = [c for c in range(max(len(r) for r in part)) if any(c < len(r) and r[c] for r in part)]
        part = [[r[c] if c < len(r) else "" for c in used] for r in part]
        # Lines above a table, such as a title, are text and not data.
        while part and len(used) > 1 and sum(map(bool, part[0])) == 1 and len(part) > 1:
            yield {"type": "paragraph", "text": next(c for c in part.pop(0) if c), "location": location}
        if len(part) == 1 and sum(map(bool, part[0])) == 1:
            yield {"type": "paragraph", "text": next(c for c in part[0] if c), "location": location}
            continue
        headers = _header_rows(part)
        cells = [{"row": r, "column": c, "text": value, **({"isHeader": True} if r < headers else {})}
                 for r, row in enumerate(part) for c, value in enumerate(row) if value]
        yield {"type": "table", "text": "\n".join(" | ".join(row) for row in part)[:1_000_000], "location": location,
               "table": {"rowCount": len(part), "columnCount": len(used), "cells": cells}}


def _limited(rows: Iterable[Iterable], state: dict) -> Iterator[list[str]]:
    for row in rows:
        row = [_text(value) for value in row][:MAX_COLUMNS]
        while row and not row[-1]:
            row.pop()
        state["cells"] += len(row)
        if state["cells"] > MAX_CELLS:
            state["cut"] = True
            return
        yield row


def read_xlsx(path: Path) -> tuple[list[dict], list[dict], list[dict]]:
    """Returns blocks, warnings, and errors."""
    from openpyxl import load_workbook

    try:
        workbook = load_workbook(path, read_only=True, data_only=True, keep_links=False)
        formulas = load_workbook(path, read_only=True, data_only=False, keep_links=False)
    except Exception:
        raise RejectedFile("corrupt_file", "The workbook could not be read.") from None
    blocks: list[dict] = []
    state = {"cells": 0, "cut": False}
    unsaved = hidden = 0
    for sheet in workbook.worksheets:
        if sheet.sheet_state != "visible":
            hidden += 1
            continue
        sheet.reset_dimensions()  # the stored size can be wrong
        found = list(_blocks(_limited(sheet.iter_rows(values_only=True), state), sheet.title))
        if found:
            blocks.append({"type": "heading", "text": f"Sheet {sheet.title}"[:2000], "level": 1, "location": {"sheet": sheet.title[:255]}})
            blocks.extend(found)
        if not state["cut"]:
            other = formulas[sheet.title]
            other.reset_dimensions(); sheet.reset_dimensions()
            for saved, written in zip(sheet.iter_rows(values_only=True), other.iter_rows(values_only=True)):
                unsaved += sum(1 for s, w in zip(saved, written) if s is None and isinstance(w, str) and w.startswith("="))
    warnings = []
    if unsaved:
        warnings.append({"code": "formula_without_value", "message": f"{unsaved} formulas have no saved result. Open and save the file in a spreadsheet program."})
    if hidden:
        warnings.append({"code": "hidden_sheet_skipped", "message": f"{hidden} hidden sheets were skipped."})
    return blocks, warnings, _cut(state)


def read_csv(path: Path) -> tuple[list[dict], list[dict], list[dict]]:
    text = read_text(path)
    lines = [line for line in text[:20_000].splitlines() if line.strip()][:20]
    # The separator that splits the first lines into the same number of columns, and most columns, wins.
    def score(separator: str) -> tuple[bool, int]:
        widths = [len(row) for row in csv.reader(lines, delimiter=separator)]
        return (bool(widths) and min(widths) == max(widths) and widths[0] > 1, max(widths, default=0))
    separator = max(",;\t|", key=score)
    csv.field_size_limit(10_000_000)
    state = {"cells": 0, "cut": False}
    try:
        blocks = list(_blocks(_limited(csv.reader(io.StringIO(text, newline=""), delimiter=separator), state), None))
    except csv.Error:
        raise RejectedFile("corrupt_file", "The table could not be read.") from None
    return blocks, [], _cut(state)


def _cut(state: dict) -> list[dict]:
    return [{"code": "table_too_large", "message": f"Only the first {MAX_CELLS} cells were read."}] if state["cut"] else []
