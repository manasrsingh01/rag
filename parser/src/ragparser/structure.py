"""Rebuilds the heading structure from blocks in reading order."""
from __future__ import annotations


def find_title(blocks: list[dict]) -> int | None:
    """Index of the block that is the document's title.

    Layout analysis does not always return the title of a PDF first, so on page 1 position decides, not order.
    """
    for index, block in enumerate(blocks):
        if block["type"] == "title":
            return index
    headings = [(i, b) for i, b in enumerate(blocks) if b["type"] == "heading"]
    if not headings:
        return None
    placed = [(b["location"]["boundingBox"]["top"], i) for i, b in headings
              if b["location"].get("page") == 1 and "boundingBox" in b["location"]]
    return min(placed)[1] if placed else headings[0][0]


def apply_headings(blocks: list[dict]) -> str | None:
    """Moves the title to the front, then sets order, headingPath, and headingLevel. Returns the title."""
    title_index = find_title(blocks)
    title = None
    if title_index is not None:
        block = blocks.pop(title_index)
        title = block["text"][:2000]
        block["type"] = "title"
        blocks.insert(0, block)
    number_blocks(blocks)
    return title


def number_blocks(blocks: list[dict]) -> None:
    """Sets order, headingPath, and headingLevel."""
    path: list[tuple[int, str]] = []
    for order, block in enumerate(blocks):
        level = block.pop("level", 1)
        is_heading = block["type"] in ("title", "heading")
        if is_heading:
            level = 0 if block["type"] == "title" else max(1, level)
            while path and path[-1][0] >= level:
                path.pop()
        block["order"] = order
        block["headingPath"] = [text for _, text in path][-20:]
        if block["type"] == "heading":
            block["headingLevel"] = min(level, 20)
        if is_heading:
            path.append((level, block["text"][:2000]))
