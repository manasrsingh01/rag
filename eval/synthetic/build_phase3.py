"""Long made-up documents, an exact-lookup set, and a final test written before Phase 3 was built.
Run after build.py. Needs tests/samples/out/facts.json from tests/samples/generate.py."""
import json, random
from pathlib import Path

HERE = Path(__file__).parent
ROOT = HERE.parents[1]
rng = random.Random(11)

# ---- Long documents: many similar sections, so passages must be told apart ----
LINES = {  # line: (product, operator count, cycle seconds, scrap limit %, coolant, supervisor, quirk)
 "L1": ("Kestrel fingers", 4, 38, 1.2, "Hydrol 32", "Marta Oyelaran", "The infeed belt slips when the hall is colder than 12 degrees; run it empty for five minutes first."),
 "L2": ("Kestrel housings", 6, 71, 2.0, "Hydrol 46", "Jonas Weidmann", "The lathe door sensor gives false alarms after cleaning. Dry it with compressed air."),
 "L3": ("Osprey lens tubes", 3, 24, 0.6, "none", "Sunniva Dahl", "Lens tubes attract dust, so the ioniser must be on before the first tray is opened."),
 "L4": ("Osprey sensor boards", 5, 52, 0.4, "none", "Rafael Quintero", "Boards left out of the dry cabinet for more than eight hours must be baked at 60 degrees overnight."),
 "L5": ("Tern enclosures", 4, 95, 2.5, "Cutmax 7", "Beatrix Holm", "The press brake drifts by two tenths after long breaks. Bend and measure a scrap piece before continuing."),
 "L6": ("Marlin rollers", 7, 43, 1.8, "Cutmax 7", "Owen Tierney", "Rollers above 1200 mm need two people at the unloading station."),
 "L7": ("Halden arm joints", 8, 130, 0.9, "Hydrol 46", "Ngozi Adeyemi", "Torque wrenches are checked every morning against the master in the cage, not against each other."),
 "L8": ("Halden cable sets", 5, 60, 1.1, "none", "Piotr Zawadzki", "Crimp tools are colour coded. A blue tool on a yellow terminal looks fine but fails after a few weeks."),
}
doc = ["# Production Line Handbook", "This handbook describes each production line, how it is started, and what to watch for.", ""]
for k, (prod, ops, cyc, scrap, cool, boss, quirk) in LINES.items():
    n = k[1]
    doc += [f"## Line {k}: {prod}", f"Line {k} makes {prod.lower()} and is staffed by {ops} operators per shift. The line supervisor is {boss}.", "",
            f"### Start-up of {k}", f"Switch on extraction and lighting, then the main cabinet. Wait until the panel shows ready before releasing the guard. Load program PRG-{n}0{n}4 and run three pieces at half speed. The first piece is always measured in full and the result is written on the run card. Do not start the second cycle until the run card is signed.", "",
            f"### Targets for {k}", f"The planned cycle time is {cyc} seconds. Scrap must stay below {scrap} percent per shift. When either value is missed for two shifts in a row, the supervisor calls a short meeting at the line.", "",
            f"### Fluids on {k}", (f"The machines on this line use {cool}. Levels are checked on Mondays and topped up only with the same product." if cool != "none" else "No cooling fluid is used on this line. Liquids of any kind must be kept away from the benches."), "",
            f"### Good to know about {k}", quirk, "",
            f"### Closing {k}", "Return the tools to their marked places, empty the chip bin, and lower the pressure to the standby value. Leave the run card in the tray for the next shift and write down anything unusual, even if it seems minor.", ""]

PARTS = []
NAMES = ["Drive belt", "Bearing set", "Seal kit", "Encoder cable", "Motor brake", "Finger pad", "Limit switch", "Fan unit", "Gear grease", "Control board", "Pressure sensor", "Roller pin"]
for i in range(72):
    PARTS.append((f"SP-{7103 + i * 37}", f"{NAMES[i % 12]} {chr(65 + i // 12)}{rng.randint(2, 9)}", f"{rng.choice('ABCDEF')}{rng.randint(1, 40):02}-{rng.randint(1, 6)}", rng.randint(2, 90), round(rng.uniform(3, 480), 2)))
parts = ["# Spare Parts Catalogue", "Prices are in euros and exclude tax. Shelf codes refer to the central store.", "", "## Stock list", "| Part number | Name | Shelf | In stock | Price |", "| --- | --- | --- | --- | --- |"]
parts += [f"| {a} | {b} | {c} | {d} | {e:.2f} |" for a, b, c, d, e in PARTS]
parts += ["", "## Ordering", "Order spare parts through the store counter before 14:00 for delivery to the line the same day. Parts above 300 euros need the approval of a supervisor.", "", "## Returns", "Unused parts can be returned within three weeks if the bag is still sealed."]

TOPICS = [
 ("Scope", "This agreement covers the support that the internal IT department gives to all sites. Project work is agreed separately."),
 ("Service hours", "The service desk answers calls on working days from 07:00 to 18:00. Outside these hours an on-call engineer handles only priority 1 tickets."),
 ("Priority 1", "A ticket has priority 1 when a whole site or a safety system is affected. Work starts within 15 minutes and continues day and night. Updates are sent every hour."),
 ("Priority 2", "A ticket has priority 2 when a team cannot work and there is no way around the problem. Work starts within two hours during service hours."),
 ("Priority 3", "Everything that slows down one person has priority 3. Work starts on the next working day at the latest."),
 ("Planned maintenance", "Maintenance takes place on the third Sunday of the month between 02:00 and 06:00. It is announced seven days ahead on the intranet."),
 ("Backups", "Shared drives are backed up every night and the copies are kept for 35 days. Laptops are not backed up, so work must be saved to a shared drive."),
 ("Restoring files", "A lost file is normally restored within four working hours. Please give the folder name and the last date on which the file was seen."),
 ("New equipment", "Standard laptops are delivered within ten working days. Special equipment needs a quotation and the approval of the cost centre owner."),
 ("Printers", "Toner is changed by the cleaning company. Jams that cannot be cleared by hand are reported with the number on the yellow sticker."),
 ("Software requests", "Programs from the approved list are installed within one working day. Other programs go through a security review that takes up to three weeks."),
 ("Accounts of leavers", "Accounts are closed at 18:00 on the last working day. The mailbox is kept for 90 days and can be opened by the manager on request."),
 ("Escalation", "If a ticket is stuck, call the duty manager. If that does not help within one working day, write to Henrike Vossberg, who heads the department."),
 ("Reporting", "A monthly report shows how many tickets were solved on time. The goal is 95 percent for priority 1 and 90 percent for all others."),
]
sla = ["# IT Service Agreement", ""]
for h, t in TOPICS: sla += [f"## {h}", t, ""]

LONG = {"line-handbook": "\n".join(doc), "spare-parts": "\n".join(parts), "it-service-agreement": "\n".join(sla)}
SHORT = {p.stem: p.read_text("utf-8") for p in (HERE / "docs").glob("*.md")}
DOCS = {**SHORT, **LONG}
norm = lambda s: " ".join(s.replace("|", " | ").split())

def make(items):
    out = []
    for n, (kind, question, expected, facts, evidence, *history) in enumerate(items, 1):
        for f, quote in evidence: assert norm(quote) in norm(DOCS[f]), (f, quote)
        out.append({"id": f"t{n:02}", "type": kind, "question": question, "history": [{"question": a, "answer": b} for a, b in history], "expected": expected,
                    "mustContain": facts, "evidence": [{"file": f + ".md", "quote": quote} for f, quote in evidence], "approved": True})
    return out

F, T, M, U, N = "factual", "table", "multiDocument", "followUp", "unanswerable"
H, S, I = "line-handbook", "spare-parts", "it-service-agreement"
row = {a: (a, b, c, d, e) for a, b, c, d, e in PARTS}
def part(i): return PARTS[i]
def line(i): a, b, c, d, e = PARTS[i]; return f"{a} | {b} | {c} | {d} | {e:.2f}"

TEST = make([
 (F, "Why do the lens tubes get dirty and what prevents it?", "They attract dust; switch on the ioniser before opening the first tray.", ["ioniser|ionizer"], [(H, "the ioniser must be on before the first tray is opened")]),
 (F, "What do I do with circuit boards that sat outside the cabinet all day?", "Bake them at 60 degrees overnight if they were out for more than eight hours.", ["60"], [(H, "must be baked at 60 degrees overnight")]),
 (F, "Who is in charge of the line that makes Marlin rollers?", "Owen Tierney.", ["owen tierney"], [(H, "The line supervisor is Owen Tierney")]),
 (F, "How many people work each shift on line L7?", "8.", ["8|eight"], [(H, "staffed by 8 operators per shift")]),
 (F, "What is the highest reject rate allowed on L5?", "2.5 percent per shift.", ["2.5"], [(H, "Scrap must stay below 2.5 percent")]),
 (F, "Which program do I load on L3?", "PRG-3034.", ["prg-3034"], [(H, "Load program PRG-3034")]),
 (F, "Which cooling fluid goes into the machines on L1?", "Hydrol 32.", ["hydrol 32"], [(H, "The machines on this line use Hydrol 32")]),
 (F, "My crimped terminals fail a few weeks later. What might I be doing wrong?", "Using the wrong colour tool, such as a blue tool on a yellow terminal.", ["blue|colour|color"], [(H, "A blue tool on a yellow terminal looks fine but fails after a few weeks")]),
 (F, "How quickly does IT react when an entire site is down?", "Within 15 minutes, around the clock.", ["15 minutes"], [(I, "Work starts within 15 minutes")]),
 (F, "Is anything saved only on my laptop protected if it dies?", "No, laptops are not backed up.", [], [(I, "Laptops are not backed up")]),
 (F, "How long can my boss read my email after I have left the company?", "90 days.", ["90"], [(I, "The mailbox is kept for 90 days")]),
 (F, "When could systems be offline because of scheduled work?", "The third Sunday of the month, 02:00 to 06:00.", ["third sunday"], [(I, "third Sunday of the month between 02:00 and 06:00")]),
 (F, "Who do I contact as a last resort when the help desk does nothing?", "Henrike Vossberg.", ["henrike vossberg"], [(I, "write to Henrike Vossberg")]),
 (F, "By when must I order a spare part to get it today?", "Before 14:00.", ["14:00"], [(S, "before 14:00")]),
 (F, "I want a program that isn't on the approved list. How long will it take?", "Up to three weeks, for a security review.", ["three weeks|3 weeks"], [(I, "a security review that takes up to three weeks")]),
 *[(T, f"What does part {part(i)[0]} cost?", f"{part(i)[4]:.2f} euros.", [f"{part(i)[4]:.2f}|{part(i)[4]:g}"], [(S, line(i))]) for i in (9, 40, 66)],
 *[(T, f"On which shelf is {part(i)[0]}?", part(i)[2], [part(i)[2]], [(S, line(i))]) for i in (21, 57)],
 (T, f"How many of {part(33)[0]} do we have left?", f"{part(33)[3]}.", [str(part(33)[3])], [(S, line(33))]),
 (T, f"What is the part number of the {part(50)[1]}?", part(50)[0], [part(50)[0]], [(S, line(50))]),
 (M, "Which takes longer per piece, L7 or L5?", "L7: 130 seconds against 95.", [], [(H, "The planned cycle time is 130 seconds"), (H, "The planned cycle time is 95 seconds")]),
 (M, "Does L2 or L4 tolerate more scrap?", "L2: 2.0 percent against 0.4.", [], [(H, "Scrap must stay below 2.0 percent"), (H, "Scrap must stay below 0.4 percent")]),
 (M, "I lost my laptop and all my files were on it. Who do I tell, and can the files be restored?", "Tell the service desk within one hour. Laptops are not backed up, so files saved only there cannot be restored.", [], [("security-handbook", "within one hour"), (I, "Laptops are not backed up")]),
 (M, f"Do I need a supervisor's approval to order {max(PARTS, key=lambda p: p[4])[0]}?", "Yes, it costs more than 300 euros.", [], [(S, " | ".join([*map(str, max(PARTS, key=lambda p: p[4])[:4]), f"{max(PARTS, key=lambda p: p[4])[4]:.2f}"])), (S, "Parts above 300 euros need the approval of a supervisor")]),
 (U, "And who supervises it?", "Beatrix Holm.", ["beatrix holm"], [(H, "The line supervisor is Beatrix Holm")], ("What does line L5 make?", "Line L5 makes Tern enclosures [S1].")),
 (U, "How long are those copies kept?", "35 days.", ["35"], [(I, "the copies are kept for 35 days")], ("Are shared drives backed up?", "Yes, every night [S1].")),
 (U, "What about priority 2?", "Within two hours during service hours.", ["two hours|2 hours"], [(I, "Work starts within two hours")], ("How fast does IT start on a priority 1 ticket?", "Within 15 minutes [S1].")),
 (N, "What does part SP-9999 cost?", "", [], []),
 (N, "Who supervises line L9?", "", [], []),
 (N, "Which coolant brand does the canteen fridge use?", "", [], []),
 (N, "What is the cycle time target for 2027 on L2?", "", [], []),
 (N, "How many tickets did IT solve last month?", "", [], []),
 (N, "What is the phone number of the duty manager?", "", [], []),
])

# ---- Exact lookups among near-identical documents, from the Phase 1 samples ----
facts = json.loads((ROOT / "tests/samples/out/facts.json").read_text())
lookups = []
for n, f in enumerate(facts):
    i = int(f["file"][:3]); kind = i % 4
    quote = [f"to {f['answer']} newton metres", f"receive {f['answer']} days", f"for {f['answer']} minutes", f"Q3 | {f['answer']}"][kind]
    lookups.append({"id": f"x{n:03}", "type": T if kind == 3 else F, "question": f["question"], "history": [], "expected": f["answer"], "mustContain": [f["answer"]],
                    "evidence": [{"file": f["file"], "quote": quote}], "approved": True})

(HERE / "docs-long").mkdir(exist_ok=True)
for name, body in LONG.items(): (HERE / "docs-long" / f"{name}.md").write_text(body + "\n", "utf-8")
for name, items in (("questions-phase3-test", TEST), ("questions-lookups", lookups)):
    (HERE / f"{name}.json").write_text(json.dumps({"collection": "eval", "questions": items}, indent=1, ensure_ascii=False) + "\n", "utf-8")
print(len(TEST), "test questions,", len(lookups), "lookups;", {k: len(v.split()) for k, v in LONG.items()}, "words")
