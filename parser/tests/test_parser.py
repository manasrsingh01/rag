import zipfile

import pytest

from ragparser.detect import DOCX, MARKDOWN, PDF, RejectedFile, verify
from ragparser.structure import apply_headings


def heading(text, page=None, top=None, **extra):
    location = {"page": page, "boundingBox": {"left": 0, "top": top, "right": 1, "bottom": 1}} if page else {}
    return {"type": "heading", "text": text, "location": location, **extra}


def text(value):
    return {"type": "paragraph", "text": value, "location": {}}


def test_title_is_the_topmost_heading_even_when_read_last():
    blocks = [heading("Overview", 1, 0.2), text("a"), heading("Outlook", 1, 0.5), heading("Report 2007", 1, 0.05), heading("Appendix", 2, 0.01), text("b")]
    assert apply_headings(blocks) == "Report 2007"
    assert [b["text"] for b in blocks] == ["Report 2007", "Overview", "a", "Outlook", "Appendix", "b"]
    assert blocks[2]["headingPath"] == ["Report 2007", "Overview"]
    assert blocks[5]["headingPath"] == ["Report 2007", "Appendix"]


def test_declared_title_and_levels():
    blocks = [{**heading("Doc"), "type": "title"}, heading("One", level=1), heading("One A", level=2), text("a"), heading("Two", level=1), text("b")]
    assert apply_headings(blocks) == "Doc"
    assert blocks[3]["headingPath"] == ["Doc", "One", "One A"]
    assert blocks[5]["headingPath"] == ["Doc", "Two"]
    assert [b["order"] for b in blocks] == list(range(6))


def test_document_without_headings():
    blocks = [text("a")]
    assert apply_headings(blocks) is None
    assert blocks[0]["headingPath"] == []


def rejected(path, expected):
    with pytest.raises(RejectedFile) as error:
        verify(path, expected)
    return error.value.code


def test_detects_by_content(tmp_path):
    file = tmp_path / "f"
    file.write_bytes(b"%PDF-1.7 x")
    assert verify(file, PDF) == PDF
    assert rejected(file, DOCX) == "type_mismatch"
    file.write_text("# Hi")
    assert verify(file, MARKDOWN) == MARKDOWN
    assert rejected(file, PDF) == "type_mismatch"
    file.write_bytes(b"")
    assert rejected(file, MARKDOWN) == "empty_file"
    file.write_bytes(b"MZ\x00\x01")
    assert rejected(file, MARKDOWN) == "unsupported_type"


def test_rejects_unsafe_archives(tmp_path):
    file = tmp_path / "f"
    with zipfile.ZipFile(file, "w", zipfile.ZIP_DEFLATED) as z:
        z.writestr("word/document.xml", b"\0" * 20_000_000)
    assert rejected(file, DOCX) == "archive_bomb"
    with zipfile.ZipFile(file, "w") as z:
        for i in range(10_001):
            z.writestr(str(i), "")
    assert rejected(file, DOCX) == "archive_too_many_entries"
    file.write_bytes(b"PK\x03\x04 broken")
    assert rejected(file, DOCX) == "corrupt_file"
