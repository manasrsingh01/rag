"""Generates one made-up document per format, each with known facts, plus scans and hostile files.

Run: uv run --with reportlab --with python-pptx --with openpyxl --with pillow tests/samples/generate_formats.py <output-folder>
"""
import email.message, io, json, random, sys, zipfile
from datetime import date, timedelta
from pathlib import Path

from openpyxl import Workbook
from PIL import Image, ImageDraw, ImageFilter, ImageFont
from pptx import Presentation
from pptx.util import Inches
from reportlab.lib.pagesizes import A4
from reportlab.lib.utils import ImageReader
from reportlab.pdfgen import canvas

random.seed(11)
out = Path(sys.argv[1]); good = out / "formats"; bad = out / "formats-hostile"
good.mkdir(parents=True, exist_ok=True); bad.mkdir(exist_ok=True)
facts = {}  # file -> texts the parser must return

# PowerPoint with a table and speaker notes
deck = Presentation()
s = deck.slides.add_slide(deck.slide_layouts[0]); s.shapes.title.text = "Solvang Plant Opening"; s.placeholders[1].text = "Steering group, March 2026"
s = deck.slides.add_slide(deck.slide_layouts[1]); s.shapes.title.text = "Milestones"
s.placeholders[1].text = "The roof is closed on 14 April 2026.\nThe first robot arrives on 2 June 2026."
s.notes_slide.notes_text_frame.text = "Say that the crane permit is still open with the city."
s = deck.slides.add_slide(deck.slide_layouts[5]); s.shapes.title.text = "Budget by area"
table = s.shapes.add_table(4, 3, Inches(1), Inches(2), Inches(7), Inches(2)).table
for r, row in enumerate([["Area", "Budget (EUR)", "Owner"], ["Building", "2,400,000", "Ingrid Solheim"], ["Robots", "1,150,000", "Pavel Dvorak"], ["Training", "180,000", "Lina Haddad"]]):
    for c, value in enumerate(row): table.cell(r, c).text = value
deck.save(good / "plant-opening.pptx")
facts["plant-opening.pptx"] = ["14 April 2026", "crane permit", "Pavel Dvorak"]

# Excel: 240 orders on one sheet, a small second table, a hidden sheet, and a formula without a saved value
book = Workbook(); sheet = book.active; sheet.title = "Orders 2025"
sheet.append(["Order", "Date", "Region", "Product", "Units", "Revenue (EUR)"])
regions, products = ["North", "South", "East", "West"], {"Kestrel": 310.5, "Osprey": 890.0, "Tern": 1240.25}
orders = []
for i in range(240):
    product = random.choice(list(products)); units = random.randint(1, 40)
    row = [f"PO-{7000 + i}", date(2025, 1, 2) + timedelta(days=int(i * 1.5)), random.choice(regions), product, units, round(units * products[product], 2)]
    orders.append(row); sheet.append(row)
second = book.create_sheet("Targets"); second.append(["Sales targets for 2026"]); second.append([]); second.append(["Region", "Target (EUR)"])
for region, target in zip(regions, [900000, 750000, 820000, 640000]): second.append([region, target])
second.append(["Total", "=SUM(B4:B7)"])
hidden = book.create_sheet("Secret"); hidden.append(["hidden value 99321"]); hidden.sheet_state = "hidden"
book.save(good / "orders-2025.xlsx")
facts["orders-2025.xlsx"] = ["PO-7123", "Sales targets for 2026", "820000"]

# CSV with a semicolon, Windows encoding, and quoted separators
rows = [["Machine", "Site", "Downtime (minutes)", "Cause"]] + [[f"M-{100 + i}", random.choice(["Esbjerg", "Málaga", "Köln"]), str(random.randint(5, 300)), random.choice(["Belt; worn", "Sensor", "Power"])] for i in range(90)]
(good / "downtime.csv").write_bytes("\r\n".join(";".join(f'"{v}"' if ";" in v else v for v in row) for row in rows).encode("cp1252"))
facts["downtime.csv"] = ["M-145", "Málaga", "Belt; worn"]

(good / "visitor-guide.html").write_text("""<!DOCTYPE html><html><head><title>Visitor guide</title><script>alert('script text 5512')</script><style>p{color:red}</style></head>
<body><nav>Home | About</nav><h1>Visitor guide</h1><h2>Parking</h2><p>Visitors park in <b>zone P4</b>. The barrier code changes every Monday.</p>
<h2>Safety shoes</h2><p>Size 36 to 48 can be borrowed at reception.</p><img src="http://tracker.example/pixel.gif"><iframe src="file:///etc/passwd"></iframe>
<table><tr><th>Day</th><th>Opening hours</th></tr><tr><td>Friday</td><td>07:30 to 15:15</td></tr></table></body></html>""", "utf-8")
facts["visitor-guide.html"] = ["Visitors park in zone P4. The barrier", "07:30 to 15:15"]

with zipfile.ZipFile(good / "lubrication-handbook.epub", "w") as z:
    z.writestr("mimetype", "application/epub+zip")
    z.writestr("META-INF/container.xml", '<?xml version="1.0"?><container version="1.0" xmlns="urn:oasis:names:tc:opendocument:xmlns:container"><rootfiles><rootfile full-path="OEBPS/content.opf" media-type="application/oebps-package+xml"/></rootfiles></container>')
    z.writestr("OEBPS/content.opf", '<?xml version="1.0"?><package xmlns="http://www.idpf.org/2007/opf" version="3.0" unique-identifier="i"><metadata xmlns:dc="http://purl.org/dc/elements/1.1/"><dc:identifier id="i">x1</dc:identifier><dc:title>Lubrication handbook</dc:title><dc:language>en</dc:language></metadata><manifest><item id="a" href="a.xhtml" media-type="application/xhtml+xml"/><item id="b" href="b.xhtml" media-type="application/xhtml+xml"/></manifest><spine><itemref idref="a"/><itemref idref="b"/></spine></package>')
    for name, title, text in (("a", "Choosing grease", "Use lithium grease below 120 degrees Celsius."), ("b", "Intervals", "Grease the main spindle every 750 operating hours.")):
        z.writestr(f"OEBPS/{name}.xhtml", f'<?xml version="1.0"?><html xmlns="http://www.w3.org/1999/xhtml"><head><title>{title}</title></head><body><h1>{title}</h1><p>{text}</p></body></html>')
facts["lubrication-handbook.epub"] = ["750 operating hours", "lithium grease"]

mail = email.message.EmailMessage()
mail["From"] = "Nadia Brandt <nadia@example.com>"; mail["To"] = "Team <team@example.com>"; mail["Subject"] = "Compressor delivery moved"; mail["Date"] = "Tue, 03 Feb 2026 09:12:00 +0100"
mail.set_content("Hello all,\n\nthe new compressor arrives on 19 February instead of 12 February.\nThe carrier is Holm Logistics, reference HL-88213.\n\nNadia")
mail.add_attachment(b"attached words 7741", maintype="application", subtype="octet-stream", filename="plan.bin")
(good / "compressor.eml").write_bytes(mail.as_bytes())
facts["compressor.eml"] = ["19 February", "HL-88213", "Nadia Brandt"]

(good / "cleaning-plan.rtf").write_text(r"{\rtf1\ansi\deff0{\fonttbl{\f0 Arial;}}{\b Cleaning plan}\par The wash bay is cleaned every Wednesday at 06:40.\par Use cleaner Alkaline K7 only. T\'fcr 3 stays closed.\par}", "ascii")
facts["cleaning-plan.rtf"] = ["Wednesday at 06:40", "Alkaline K7", "Tür 3"]

# Scans: text drawn as a picture, slightly turned and noisy
def font(size):
    for path in ("/System/Library/Fonts/Supplemental/Arial.ttf", "/Library/Fonts/Arial.ttf"):
        if Path(path).exists(): return ImageFont.truetype(path, size)
    return ImageFont.load_default(size)

def scan(title, lines, noise=14, turn=0.4, size=34):
    page = Image.new("L", (1654, 2339), 250); draw = ImageDraw.Draw(page)
    draw.text((150, 160), title, fill=20, font=font(58))
    y = 300
    for line in lines:
        draw.text((150, y), line, fill=35, font=font(size)); y += int(size * 1.6)
    page = page.rotate(turn, fillcolor=250, resample=Image.BICUBIC).filter(ImageFilter.GaussianBlur(0.8))
    grain = Image.effect_noise(page.size, noise)
    return Image.blend(page, grain, 0.08).convert("L")

certificate = ["Pressure vessel: V-2207", "Test pressure: 16.5 bar for 30 minutes", "Inspector: Henrik Aasland", "Valid until: 31 October 2027", "",
               "The vessel was filled with water and held at test pressure.", "No leaks and no permanent deformation were found.", "The next inspection must be booked three months before expiry."]
scan("Pressure test certificate", certificate).save(good / "certificate.png")
facts["certificate.png"] = ["V-2207", "16.5 bar", "Henrik Aasland"]
def pdf(path, pages):
    c = canvas.Canvas(str(path), pagesize=A4)
    for page in pages:
        if isinstance(page, Image.Image):
            data = io.BytesIO(); page.save(data, "JPEG", quality=70); data.seek(0)
            c.drawImage(ImageReader(data), 0, 0, *A4)
        else:
            c.setFont("Helvetica-Bold", 18); c.drawString(70, 770, page[0]); c.setFont("Helvetica", 11)
            for i, line in enumerate(page[1:]): c.drawString(70, 730 - 18 * i, line)
        c.showPage()
    c.save()
delivery = ["Supplier: Vestfold Stål AS", "Delivery note: DN-55120", "14 plates of steel S355, 12 mm thick", "Total weight: 3,860 kg", "Received by: Tuva Nygård", "Damaged: one plate, corner bent"]
pdf(good / "delivery-scan.pdf", [scan("Delivery note", delivery), scan("Conditions", ["Claims must be reported within 8 days.", "Payment is due 45 days after delivery."], turn=-0.6)])
facts["delivery-scan.pdf"] = ["DN-55120", "3,860 kg", "within 8 days"]
pdf(good / "mixed.pdf", [["Crane inspection report", "The crane at dock 3 was inspected on 9 May 2026.", "The load limit stays at 12.5 tonnes."], scan("Signed appendix", ["Wire rope replaced on 11 May 2026.", "Signed by Mikkel Thorsen."]),
                         ["Follow-up", "The next inspection is due in May 2027.", "Costs are charged to cost centre 4410."]])
facts["mixed.pdf"] = ["12.5 tonnes", "Mikkel Thorsen", "cost centre 4410"]
pdf(good / "scan-30-pages.pdf", [scan(f"Shift log page {n}", [f"Entry {n}: pump P-{300 + n} ran at {40 + n} percent load."] + certificate * 3) for n in range(1, 31)])
facts["scan-30-pages.pdf"] = ["P-317", "57 percent"]

# Reading order across two columns, and a table with merged cells and two header rows
from reportlab.lib import colors
from reportlab.lib.styles import getSampleStyleSheet
from reportlab.platypus import BaseDocTemplate, Frame, PageTemplate, Paragraph, SimpleDocTemplate, Spacer, Table, TableStyle

styles = getSampleStyleSheet()
columns = BaseDocTemplate(str(good / "two-columns.pdf"), pagesize=A4); width = (A4[0] - 120) / 2
columns.addPageTemplates(PageTemplate(frames=[Frame(50, 50, width, A4[1] - 100), Frame(70 + width, 50, width, A4[1] - 100)]))
story = [Paragraph("Night shift handbook", styles["Title"])]
for n in range(1, 13):
    story += [Paragraph(f"Rule {n}", styles["Heading2"]), Paragraph(f"Step {n} begins when step {n - 1} has been signed off. " + "The operator notes the time, the counter, and the name of the colleague who checked it. " * 3 + f"Step {n} ends here.", styles["BodyText"])]
columns.build(story)
facts["two-columns.pdf"] = [f"Step {n} ends here." for n in range(1, 13)]
rows = [["Site", "2024", "", "2025", ""], ["", "Units", "Returns", "Units", "Returns"], ["Arvika", "4,120", "31", "4,480", "22"], ["Bodmin", "2,905", "18", "3,010", "27"], ["Cadiz", "closed", "", "1,200", "9"]]
table = Table(rows, colWidths=[90, 70, 70, 70, 70], style=TableStyle([("GRID", (0, 0), (-1, -1), 0.5, colors.grey), ("BACKGROUND", (0, 0), (-1, 1), colors.lightgrey), ("SPAN", (0, 0), (0, 1)), ("SPAN", (1, 0), (2, 0)), ("SPAN", (3, 0), (4, 0)), ("SPAN", (1, 4), (2, 4)), ("ALIGN", (1, 0), (-1, -1), "CENTER")]))
SimpleDocTemplate(str(good / "merged-table.pdf"), pagesize=A4).build([Paragraph("Output by site", styles["Title"]), Paragraph("The table compares two years.", styles["BodyText"]), Spacer(1, 12), table])
facts["merged-table.pdf"] = ["4,480", "Bodmin", "closed"]

# Read by .NET
(good / "settings.json").write_text(json.dumps({"line": {"name": "L12", "maxSpeed": 85, "safety": {"lightCurtain": True}}, "recipes": [{"code": f"R{i}", "temperature": 150 + i, "minutes": 20 + i} for i in range(6)]}, indent=1))
facts["settings.json"] = ["maxSpeed", "R4", "154"]
(good / "parts.xml").write_text('<?xml version="1.0"?><catalogue site="Esbjerg"><part id="QX-19"><name>Ball valve</name><stock>41</stock></part><part id="QX-20"><name>Check valve</name><stock>7</stock></part></catalogue>')
facts["parts.xml"] = ["QX-20", "Check valve", "Esbjerg"]
(good / "readme.txt").write_text("Handover notes\n\nThe spare key for cabinet 9 is with Oskar Lund.\n\nThe alarm test takes place on the first Tuesday of the month.\n")
facts["readme.txt"] = ["cabinet 9", "Oskar Lund"]
(good / "pump_control.py").write_text('"""Controls the cooling pump."""\n\nMAX_PRESSURE_BAR = 7.5\n\n\nclass PumpController:\n    """Starts and stops the pump."""\n\n    def start(self, pressure):\n        if pressure > MAX_PRESSURE_BAR:\n            raise ValueError("pressure too high")\n        self.running = True\n\n    def stop(self):\n        self.running = False\n')
facts["pump_control.py"] = ["MAX_PRESSURE_BAR = 7.5", "pressure too high"]

# Hostile
xxe = '<?xml version="1.0"?><!DOCTYPE a [<!ENTITY x SYSTEM "file:///etc/passwd">]><a>&x;</a>'
(bad / "xxe.xml").write_text(xxe)
(bad / "laughs.xml").write_text('<?xml version="1.0"?><!DOCTYPE l [<!ENTITY a "lol">' + "".join(f'<!ENTITY {chr(98 + i)} "{("&" + chr(97 + i) + ";") * 10}">' for i in range(9)) + ']><l>&j;</l>')
(bad / "deep.json").write_text("[" * 100_000 + "]" * 100_000)
for name, member, root in (("bomb.xlsx", "xl/workbook.xml", "xl/worksheets/sheet1.xml"), ("bomb.pptx", "ppt/presentation.xml", "ppt/slides/slide1.xml")):
    with zipfile.ZipFile(bad / name, "w", zipfile.ZIP_DEFLATED) as z: z.writestr(member, "<a/>"); z.writestr(root, b"0" * 300_000_000)
with zipfile.ZipFile(good / "orders-2025.xlsx") as source, zipfile.ZipFile(bad / "xxe.xlsx", "w") as target:
    for item in source.infolist():
        data = source.read(item)
        if item.filename == "xl/workbook.xml": data = b'<?xml version="1.0"?><!DOCTYPE a [<!ENTITY x SYSTEM "file:///etc/passwd">]>' + data.split(b"?>", 1)[-1].replace(b"Targets", b"&x;")
        target.writestr(item.filename, data)
Image.new("1", (30_000, 30_000)).save(bad / "huge.png")
(bad / "fake.png").write_bytes(b"\x89PNG\r\n\x1a\n" + b"not a picture" * 10)
(bad / "old.doc.msg").write_bytes(b"\xd0\xcf\x11\xe0\xa1\xb1\x1a\xe1" + b"\0" * 2000)
(out / "formats-facts.json").write_text(json.dumps(facts, indent=1, ensure_ascii=False))
(out / "formats-orders.json").write_text(json.dumps([[str(v) for v in row] for row in orders]))
print(len(facts), "documents")
