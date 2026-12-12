"""Turns a Docling document into the JSON defined in contracts/parsed-document.schema.json."""
from __future__ import annotations

import ctypes
import gc
import os
import re
from collections import Counter
from collections.abc import Iterator
from functools import lru_cache
from importlib.metadata import version
from pathlib import Path

import pypdfium2
from docling.datamodel.base_models import ConversionStatus, InputFormat
from docling.datamodel.pipeline_options import PdfPipelineOptions, RapidOcrOptions
from docling.document_converter import DocumentConverter, ImageFormatOption, PdfFormatOption
from docling_core.types.doc import ContentLayer, DocItemLabel, GroupLabel, PictureItem, TableItem, TextItem

from .detect import BMP, CSV, DOCX, EML, EPUB, HTML, IMAGES, JPEG, MARKDOWN, MSG, PDF, PNG, PPTX, RTF, TIFF, WEBP, XLSX, RejectedFile, read_text
from .structure import apply_headings, number_blocks

PARSER_VERSION = f"ragparser-4+docling-{version('docling')}"
# Docling recognizes a file by its name. Formats without a Docling type are read by our own small readers.
FORMATS = {
    PDF: (InputFormat.PDF, "input.pdf"), DOCX: (InputFormat.DOCX, "input.docx"), PPTX: (InputFormat.PPTX, "input.pptx"),
    MARKDOWN: (InputFormat.MD, "input.md"), HTML: (InputFormat.HTML, "input.html"), EPUB: (InputFormat.EPUB, "input.epub"),
    EML: (InputFormat.EMAIL, "input.eml"), MSG: (InputFormat.EMAIL, "input.msg"),
    PNG: (InputFormat.IMAGE, "input.png"), JPEG: (InputFormat.IMAGE, "input.jpg"), TIFF: (InputFormat.IMAGE, "input.tiff"),
    WEBP: (InputFormat.IMAGE, "input.webp"), BMP: (InputFormat.IMAGE, "input.bmp"),
    XLSX: (None, "input.xlsx"), CSV: (None, "input.csv"), RTF: (None, "input.rtf"),
}
BLOCK_TYPES = {
    DocItemLabel.TITLE: "title",
    DocItemLabel.SECTION_HEADER: "heading",
    DocItemLabel.LIST_ITEM: "listItem",
    DocItemLabel.CODE: "code",
    DocItemLabel.FORMULA: "formula",
    DocItemLabel.CAPTION: "caption",
    DocItemLabel.FOOTNOTE: "footnote",
}
MAX_TEXT = 1_000_000
PAGES_PER_PASS = {False: 40, True: 10}  # keeps memory flat for long PDFs; scanned pages need more each
FEW_CHARACTERS = 25  # a page with less text than this, and a picture, is treated as scanned


@lru_cache(maxsize=2)
def converter(ocr: bool) -> DocumentConverter:
    options = PdfPipelineOptions(artifacts_path="/models")
    options.do_ocr = ocr
    if ocr:
        # ONNX files hold only data. The torch versions of these models are pickles, which can run code.
        options.ocr_options = RapidOcrOptions(backend="onnxruntime", force_full_page_ocr=True)
    options.do_table_structure = True
    options.enable_remote_services = False
    options.accelerator_options.device = "cpu"
    options.accelerator_options.num_threads = int(os.environ.get("OMP_NUM_THREADS", "4"))
    options.queue_max_size = 8  # the default of 100 rendered pages exhausts the container's memory
    options.layout_batch_size = options.table_batch_size = options.ocr_batch_size = 4
    return DocumentConverter(
        allowed_formats=sorted({f for f, _ in FORMATS.values() if f}, key=lambda f: f.value),
        format_options={InputFormat.PDF: PdfFormatOption(pipeline_options=options), InputFormat.IMAGE: ImageFormatOption(pipeline_options=options)},
    )


def preload() -> None:
    """Imports the slow libraries once so child processes inherit them.

    Models must not be loaded here. That starts thread pools, and a process forked afterwards deadlocks.
    """
    import docling.pipeline.standard_pdf_pipeline  # noqa: F401


def _location(item, document) -> dict:
    if not getattr(item, "prov", None):
        return {}
    first = item.prov[0]
    if first.page_no < 1:
        return {}
    location: dict = {"page": first.page_no}
    page = document.pages.get(first.page_no)
    if page and page.size and page.size.width > 0 and page.size.height > 0:
        box = first.bbox.to_top_left_origin(page_height=page.size.height)
        clamp = lambda value: round(min(1.0, max(0.0, value)), 5)
        location["boundingBox"] = {
            "left": clamp(box.l / page.size.width), "top": clamp(box.t / page.size.height),
            "right": clamp(box.r / page.size.width), "bottom": clamp(box.b / page.size.height),
        }
    return location


def _table(item: TableItem, document) -> tuple[dict, str]:
    cells, grid = [], {}
    for cell in item.data.table_cells:
        text = cell.text.strip()[:100_000]
        entry = {"row": cell.start_row_offset_idx, "column": cell.start_col_offset_idx, "text": text}
        if cell.row_span > 1:
            entry["rowSpan"] = cell.row_span
        if cell.col_span > 1:
            entry["columnSpan"] = cell.col_span
        if cell.column_header:
            entry["isHeader"] = True
        cells.append(entry)
        grid.setdefault(entry["row"], {})[entry["column"]] = " ".join(text.split())
    columns = item.data.num_cols
    text = "\n".join(" | ".join(row.get(c, "") for c in range(columns)) for _, row in sorted(grid.items()))
    return {"rowCount": item.data.num_rows, "columnCount": columns, "cells": cells}, text[:MAX_TEXT]


def _picture_text(item: PictureItem, document) -> str:
    """Text inside a picture, such as a diagram, or a table that was mistaken for one. Words on one line stay together."""
    words = []
    for child in item.children:
        child = child.resolve(document)
        if isinstance(child, TextItem) and child.text.strip() and child.prov:
            page = document.pages[child.prov[0].page_no]
            words.append((child.prov[0].bbox.to_top_left_origin(page_height=page.size.height), " ".join(child.text.split())))
    lines: list[list] = []
    for box, text in sorted(words, key=lambda w: (w[0].t + w[0].b) / 2):
        middle = (box.t + box.b) / 2
        if lines and abs(middle - lines[-1][0]) < (box.b - box.t) / 2:
            lines[-1][1].append((box.l, text))
        else:
            lines.append([middle, [(box.l, text)]])
    return "\n".join(" | ".join(text for _, text in sorted(line)) for _, line in lines)


def _characters(page) -> int:
    text = page.get_textpage()
    try:
        return len("".join(text.get_text_bounded().split()))
    finally:
        text.close()


def _is_scanned(page, characters: int) -> bool:
    """True when the page is a picture with no usable text of its own."""
    return characters < FEW_CHARACTERS and any(True for _ in page.get_objects(filter=[pypdfium2.raw.FPDF_PAGEOBJ_IMAGE], max_depth=3))


def _ranges(scanned: list[bool]) -> Iterator[tuple[int, int, bool]]:
    """Runs of neighbouring pages that need the same treatment, counted from 1."""
    first = 0
    for i in range(1, len(scanned) + 1):
        if i == len(scanned) or scanned[i] != scanned[first] or i - first == PAGES_PER_PASS[scanned[first]]:
            yield first + 1, i, scanned[first]
            first = i


def _passes(path: Path, input_format: InputFormat, max_pages: int, timeout_seconds: int, expected: dict[int, int]) -> Iterator[tuple]:
    """Yields Docling results with whether OCR was used: one for most formats, one per page range for PDF.

    Fills in how many characters each page with text of its own should give.
    """
    if input_format != InputFormat.PDF:
        ocr = input_format == InputFormat.IMAGE
        yield converter(ocr).convert(path, raises_on_error=False), ocr
        return
    try:
        with pypdfium2.PdfDocument(path) as pdf:
            if len(pdf) > max_pages:
                raise RejectedFile("too_many_pages", "The document has too many pages.")
            scanned = []
            for number, page in enumerate(pdf, 1):
                characters = _characters(page)
                scanned.append(_is_scanned(page, characters))
                if not scanned[-1]:
                    expected[number] = characters
                page.close()
    except pypdfium2.PdfiumError as error:
        if "password" in str(error).lower():
            raise RejectedFile("encrypted_file", "The file is password protected.") from None
        raise RejectedFile("corrupt_file", "The PDF could not be read.") from None
    for first, last, ocr in _ranges(scanned):
        active = converter(ocr)
        active.format_to_options[input_format].pipeline_options.document_timeout = timeout_seconds
        yield active.convert(path, raises_on_error=False, page_range=(first, last)), ocr
        gc.collect()
        ctypes.CDLL(None).malloc_trim(0)  # gives freed page pictures back, so long scans do not add up


def _own_reader(path: Path, media_type: str) -> tuple[list[dict], list[dict], list[dict]]:
    from . import sheets

    if media_type == XLSX:
        return sheets.read_xlsx(path)
    if media_type == CSV:
        return sheets.read_csv(path)
    from striprtf.striprtf import rtf_to_text

    paragraphs = rtf_to_text(read_text(path), errors="ignore").split("\n")
    return [{"type": "paragraph", "text": p.strip()[:MAX_TEXT], "location": {}} for p in paragraphs if p.strip()], [], []


def _result(media_type: str, blocks: list[dict], warnings: list[dict], errors: list[dict], **metadata) -> dict:
    title = apply_headings(blocks) if media_type != XLSX else number_blocks(blocks)
    return {"parserVersion": PARSER_VERSION, "status": "partial" if errors else "succeeded",
            "metadata": {"detectedMediaType": media_type, **({"title": title} if title else {}), **metadata},
            "blocks": blocks, "warnings": warnings, "errors": errors}


def convert(path: Path, media_type: str, max_pages: int, timeout_seconds: int) -> dict:
    """Returns every contract field except schemaVersion, jobId, and sourceSha256."""
    if FORMATS[media_type][0] is None:
        return _result(media_type, *_own_reader(path, media_type))
    blocks: list[dict] = []
    warnings: list[dict] = []
    pages: set[int] = set()
    pages_with_text: set[int] = set()
    complete, usable = True, False

    expected: dict[int, int] = {}
    by_layout = media_type in IMAGES | {PDF}  # a model decides what each part of the page is, and can be wrong
    layers = {ContentLayer.BODY} | ({ContentLayer.NOTES} if media_type == PPTX else {ContentLayer.FURNITURE} if by_layout else set())
    for result, ocr in _passes(path, FORMATS[media_type][0], max_pages, timeout_seconds, expected):
        complete &= result.status == ConversionStatus.SUCCESS
        if result.status not in (ConversionStatus.SUCCESS, ConversionStatus.PARTIAL_SUCCESS):
            continue
        usable = True
        document = result.document
        pages.update(document.pages)
        inside_tables: set[str] = set()
        sentence = None  # the group that the last block came from
        confidence = {n: p.ocr_score for n, p in result.confidence.pages.items()} if ocr else {}
        for item, _ in document.iterate_items(included_content_layers=layers):
            if item.parent and item.parent.cref in inside_tables:
                inside_tables.add(item.self_ref)  # cell content is already in the table
                continue
            table = None
            if isinstance(item, TableItem):
                inside_tables.add(item.self_ref)
                table, text = _table(item, document)
                kind = "table"
            elif isinstance(item, PictureItem) and by_layout:
                text, kind = _picture_text(item, document)[:MAX_TEXT], "imageText"
            elif isinstance(item, TextItem):
                text, kind = item.text.strip()[:MAX_TEXT], BLOCK_TYPES.get(item.label, "paragraph")
            else:
                continue
            if not text:
                continue
            # A sentence with bold or linked words arrives in parts.
            parent = item.parent.resolve(document) if item.parent else None
            group = item.parent.cref if parent is not None and getattr(parent, "label", None) == GroupLabel.INLINE else None
            if group and group == sentence:
                gap = "" if text[0] in ".,;:!?)%" or blocks[-1]["text"].endswith("(") else " "
                blocks[-1]["text"] = (blocks[-1]["text"] + gap + text)[:MAX_TEXT]
                continue
            sentence = group

            block = {"type": kind, "text": text, "location": _location(item, document)}
            if kind == "heading":
                block["level"] = getattr(item, "level", 1)
            if table:
                block["table"] = table
            page = block["location"].get("page")
            if page:  # a paragraph can continue on the next page
                parts = item.prov if isinstance(item, TextItem) and len(item.prov) > 1 else []
                counts = Counter()  # it can also continue in another column of the same page
                for part in parts:
                    counts[part.page_no] += len("".join(text[slice(*part.charspan)].split()))
                block["characters"] = counts or {page: len("".join(text.split()))}
                pages_with_text.update(block["characters"])
            if media_type in IMAGES | {EPUB, HTML, EML, MSG, MARKDOWN} and not (media_type == TIFF and len(pages) > 1):
                block["location"].pop("page", None)  # these have no pages a reader could look up
            if media_type == PPTX and page:
                block["location"]["slide"] = block["location"].pop("page")
            if 0 <= confidence.get(page, -1) <= 1:  # NaN when nothing was read
                block["ocrConfidence"] = round(confidence[page], 3)
            if item.content_layer == ContentLayer.FURNITURE:
                block["furniture"] = re.sub(r"\d+", "#", text)
            blocks.append(block)

    if not usable:
        # Docling messages can quote document content, so they are not passed on.
        return {"parserVersion": PARSER_VERSION, "status": "failed", "metadata": {"detectedMediaType": media_type},
                "blocks": [], "warnings": [], "errors": [{"code": "parse_failed", "message": "The document could not be parsed."}]}

    # Headers and footers repeat. A line that occurs once is more likely to be content, or at least harmless.
    repeats = Counter(b["furniture"] for b in blocks if "furniture" in b)
    blocks = [b for b in blocks if repeats[b.pop("furniture", None)] <= 1]
    found = Counter()
    for block in blocks:
        found.update(block.pop("characters", {}))

    metadata: dict = {}
    if media_type in (PDF, PPTX):
        metadata["pageCount"] = len(pages)
    if media_type in IMAGES | {PDF}:
        warnings = [{"code": "page_without_text", "message": "No text found. The page may be blank or a picture.", "page": page}
                    for page in sorted(pages) if page not in pages_with_text][:10_000]
    furniture = sum(repeats.values()) and 200  # repeated headers and footers are left out on purpose
    warnings += [{"code": "text_missing", "message": "Less text was found than the page contains.", "page": page}
                 for page, characters in sorted(expected.items()) if characters - furniture > 100 and found[page] < (characters - furniture) * 0.8]
    poor = sorted({b["location"].get("page", 1) for b in blocks if b.get("ocrConfidence", 1) < 0.8})
    warnings += [{"code": "ocr_uncertain", "message": "The scan was hard to read, so text may be wrong.", "page": page} for page in poor][:10_000 - len(warnings)]
    errors = [] if complete else [{"code": "partly_parsed", "message": "Some pages could not be parsed."}]
    return _result(media_type, blocks, warnings, errors, **metadata)
