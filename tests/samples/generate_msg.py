"""Writes a made-up Outlook message. Run: uv run --with extract-msg tests/samples/generate_msg.py <file.msg>"""
import struct, sys
from extract_msg import OleWriter

writer = OleWriter()
utf = lambda text: text.encode("utf-16-le")
streams = {"0037": utf("Forklift training"), "1000": utf("Hello,\r\n\r\nthe forklift training takes place in hall B on 21 April 2026.\r\nBring licence form FL-30.\r\n\r\nRuben"),
           "0C1A": utf("Ruben Castellano"), "0C1F": utf("ruben@example.com"), "0E04": utf("Warehouse team"), "001A": utf("IPM.Note")}
entries = b""
for tag, data in streams.items():
    writer.addEntry(f"__substg1.0_{tag}001F", data)
    entries += struct.pack("<HHIII", 0x001F, int(tag, 16), 6, len(data) + 2, 0)
entries += struct.pack("<HHIQ", 0x0040, 0x0039, 6, 134_200_000_000_000_000)  # sent in April 2026
writer.addEntry("__properties_version1.0", struct.pack("<8xIIII8x", 0, 0, 0, 0) + entries)
writer.addEntry("__nameid_version1.0", storage=True)
for tag in ("0002", "0003", "0004"): writer.addEntry(["__nameid_version1.0", f"__substg1.0_{tag}0102"], b"")
writer.write(sys.argv[1])
