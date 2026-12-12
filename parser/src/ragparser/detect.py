"""Checks what a file really is before any parser touches it."""
from __future__ import annotations

import re
import zipfile
from pathlib import Path

PDF = "application/pdf"
_OFFICE = "application/vnd.openxmlformats-officedocument."
DOCX = _OFFICE + "wordprocessingml.document"
PPTX = _OFFICE + "presentationml.presentation"
XLSX = _OFFICE + "spreadsheetml.sheet"
MARKDOWN = "text/markdown"
HTML = "text/html"
CSV = "text/csv"
RTF = "application/rtf"
EPUB = "application/epub+zip"
EML = "message/rfc822"
MSG = "application/vnd.ms-outlook"
PNG, JPEG, TIFF, WEBP, BMP = "image/png", "image/jpeg", "image/tiff", "image/webp", "image/bmp"
IMAGES = {PNG, JPEG, TIFF, WEBP, BMP}

MAX_ENTRIES = 10_000
MAX_EXPANDED_BYTES = 1_000_000_000
MAX_RATIO = 200
RATIO_FLOOR_BYTES = 10_000_000  # small, highly repetitive XML is normal


class RejectedFile(Exception):
    """The file must not be parsed. `code` goes into the result; it never contains document text."""

    def __init__(self, code: str, message: str):
        super().__init__(message)
        self.code = code
        self.message = message


def check_archive(path: Path) -> list[str]:
    """Rejects zip bombs from the directory listing, before anything is expanded."""
    try:
        with zipfile.ZipFile(path) as archive:
            entries = archive.infolist()
    except (zipfile.BadZipFile, OSError, ValueError, NotImplementedError):
        raise RejectedFile("corrupt_file", "The archive could not be read.") from None
    if len(entries) > MAX_ENTRIES:
        raise RejectedFile("archive_too_many_entries", "The archive has too many entries.")
    if any(entry.flag_bits & 0x1 for entry in entries):
        raise RejectedFile("encrypted_file", "The file is password protected.")
    expanded = sum(entry.file_size for entry in entries)
    packed = max(1, sum(entry.compress_size for entry in entries))
    if expanded > MAX_EXPANDED_BYTES or (expanded > RATIO_FLOOR_BYTES and expanded / packed > MAX_RATIO):
        raise RejectedFile("archive_bomb", "The archive expands to an unsafe size.")
    return [entry.filename for entry in entries]


def _archive_type(path: Path) -> str:
    names = set(check_archive(path))
    for member, media_type in (("word/document.xml", DOCX), ("ppt/presentation.xml", PPTX), ("xl/workbook.xml", XLSX)):
        if member in names:
            return media_type
    if "META-INF/container.xml" in names:
        if "META-INF/encryption.xml" in names and "META-INF/rights.xml" in names:
            raise RejectedFile("encrypted_file", "The book is copy protected.")
        return EPUB
    raise RejectedFile("unsupported_type", "The archive is not a supported document.")


def _ole_type(path: Path) -> str:
    """Outlook messages, old Office files, and password-protected Office files share this container."""
    import olefile

    try:
        with olefile.OleFileIO(path) as container:
            if container.exists("__properties_version1.0"):
                return MSG
            if container.exists("EncryptedPackage"):
                raise RejectedFile("encrypted_file", "The file is password protected.")
    except RejectedFile:
        raise
    except Exception:
        raise RejectedFile("corrupt_file", "The file could not be read.") from None
    raise RejectedFile("legacy_office", "Old Office formats are not supported.")


def read_text(path: Path) -> str:
    """UTF-8 and UTF-16 are recognized. Anything else is read as Windows text, which older programs write."""
    data = path.read_bytes()
    if data.startswith((b"\xff\xfe", b"\xfe\xff")):
        encoding = "utf-16"
    else:
        if b"\x00" in data:
            raise RejectedFile("unsupported_type", "The file is binary and not a supported document.")
        encoding = "utf-8-sig"
    try:
        return data.decode(encoding)
    except UnicodeDecodeError:
        return data.decode("cp1252", errors="replace")


def detect(path: Path, expected: str) -> str:
    """Text formats cannot be told apart for certain, so for those the expected type is checked instead."""
    if path.stat().st_size == 0:
        raise RejectedFile("empty_file", "The file is empty.")
    with path.open("rb") as stream:
        head = stream.read(8192)
    if b"%PDF-" in head[:1024]:
        return PDF
    if head.startswith(b"PK\x03\x04"):
        return _archive_type(path)
    if head.startswith(b"\xd0\xcf\x11\xe0\xa1\xb1\x1a\xe1"):
        return _ole_type(path)
    if head.startswith(b"{\\rtf"):
        return RTF
    for signature, media_type in ((b"\x89PNG\r\n\x1a\n", PNG), (b"\xff\xd8\xff", JPEG), (b"II*\x00", TIFF), (b"MM\x00*", TIFF), (b"BM", BMP)):
        if head.startswith(signature) and (media_type != BMP or expected == BMP):
            return media_type
    if head.startswith(b"RIFF") and head[8:12] == b"WEBP":
        return WEBP
    if b"\x00" in head and not (expected == CSV and head.startswith((b"\xff\xfe", b"\xfe\xff"))):
        raise RejectedFile("unsupported_type", "The file is binary and not a supported document.")
    if expected == MARKDOWN:
        try:
            path.read_bytes().decode("utf-8")
        except UnicodeDecodeError:
            raise RejectedFile("unsupported_encoding", "The text file is not UTF-8.") from None
        return MARKDOWN
    if expected == CSV:
        return CSV
    if expected == HTML and re.search(rb"<(!doctype|html|head|body|div|p|h[1-6]|table|article|section|span|meta)\b", head, re.I):
        return HTML
    if expected == EML and re.search(rb"^(from|to|subject|date|received|return-path|message-id|mime-version):", head, re.I | re.M):
        return EML
    raise RejectedFile("type_mismatch", "The content does not match the file extension.")


def verify(path: Path, expected: str) -> str:
    actual = detect(path, expected)
    if actual != expected:
        raise RejectedFile("type_mismatch", "The content does not match the file extension.")
    return actual
