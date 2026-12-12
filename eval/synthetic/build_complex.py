"""Questions that need facts from several places. Written before question splitting was built.
"questions-complex" is for tuning. "questions-complex-test" is for the final check only. Run after build_phase3.py."""
import json
from pathlib import Path

HERE = Path(__file__).parent
DOCS = {p.stem: p.read_text("utf-8") for d in ("docs", "docs-long") for p in (HERE / d).glob("*.md")}
norm = lambda s: " ".join(s.replace("|", " | ").split())
H, S, I = "line-handbook", "spare-parts", "it-service-agreement"
PARTS = [[c.strip() for c in l.strip("| ").split("|")] for l in DOCS[S].splitlines() if l.startswith("| SP-")]
row = lambda i: (S, " | ".join(PARTS[i]))
boss = lambda n: (H, f"The line supervisor is {n}")
cycle = lambda n: (H, f"The planned cycle time is {n} seconds")
makes = lambda l, p, n: (H, f"Line {l} makes {p} and is staffed by {n} operators")

TUNE = [
 ("Compare production lines L1 and L6: who supervises each, how many operators do they need, what cooling fluid do they use, and which one has the shorter cycle time?",
  "L1: Marta Oyelaran, 4 operators, Hydrol 32, 38 seconds (shorter). L6: Owen Tierney, 7 operators, Cutmax 7, 43 seconds.",
  ["marta oyelaran", "owen tierney", "4|four", "7|seven", "hydrol 32", "cutmax 7", "38"], [boss("Marta Oyelaran"), boss("Owen Tierney"), (H, "The machines on this line use Hydrol 32"), cycle(38), cycle(43)]),
 ("Among all production lines that use no cooling fluid, which one has the lowest scrap limit, who supervises it, and what is its cycle time? If that whole team cannot work because of an IT problem at 20:00 on a Friday and there is no workaround, when will IT start working on it at the latest?",
  "L4 (0.4 percent), Rafael Quintero, 52 seconds. Priority 2 starts within two hours during service hours, so Monday by 09:00.",
  ["l4", "rafael quintero", "52"], [(H, "Scrap must stay below 0.4 percent"), boss("Rafael Quintero"), cycle(52), (I, "Work starts within two hours during service hours")]),
 ("How did the daily meal limit and the hotel limit change between the 2023 and the 2025 expense policy?", "Meals from 45 to 58 euros; hotels from 140 to 165 euros.", ["45", "58", "140", "165"],
  [("expense-policy-2023", "up to 45 euros per day"), ("expense-policy-2025", "up to 58 euros per day"), ("expense-policy-2023", "up to 140 euros per night"), ("expense-policy-2025", "up to 165 euros per night")]),
 ("Compare Brightmetal and Nordkabel: what is the standard lead time and how long do we have to pay an invoice?", "Brightmetal 15 working days and 45 days; Nordkabel 8 working days and 30 days.", ["15", "45", "8|eight", "30"],
  [("supplier-contract-brightmetal", "Standard lead time is 15 working days"), ("supplier-contract-brightmetal", "due 45 days after receipt"), ("supplier-contract-nordkabel", "Standard lead time is 8 working days"), ("supplier-contract-nordkabel", "due 30 days after receipt")]),
 ("How long did the paint line stoppage and the Vault outage last, and who owns the follow-up action for each?", "11 hours, Tomas Lindqvist; 3 hours 20 minutes, Priya Nandakumar.", ["11", "tomas lindqvist", "20", "priya nandakumar"],
  [("incident-paint-line", "stood still for 11 hours"), ("incident-paint-line", "Tomas Lindqvist owns"), ("incident-vault-outage", "3 hours and 20 minutes"), ("incident-vault-outage", "Priya Nandakumar owns")]),
 ("Who supervises lines L2, L5, and L8, and what does each line make?", "L2 Jonas Weidmann, Kestrel housings; L5 Beatrix Holm, Tern enclosures; L8 Piotr Zawadzki, Halden cable sets.",
  ["jonas weidmann", "beatrix holm", "piotr zawadzki", "housings", "enclosures", "cable sets"], [boss("Jonas Weidmann"), boss("Beatrix Holm"), boss("Piotr Zawadzki")]),
 ("Which production lines use Cutmax 7, and what is the cycle time of each of them?", "L5 (95 seconds) and L6 (43 seconds).", ["l5", "l6", "95", "43"], [(H, "The machines on this line use Cutmax 7"), cycle(95), cycle(43)]),
 ("I start next month. When does my laptop arrive, which courses must I take in the first month, and when may I work from home?", "Three working days before the start; safety and security courses; after probation, which is six months.",
  ["three|3", "safety", "security", "probation"], [("onboarding", "three working days before you start"), ("onboarding", "Complete the safety course and the security course"), ("remote-work", "finished their probation may work from home")]),
 ("What should I do when a controller shows E-104 and when it shows E-310, and which firmware version added network backup of programs?", "E-104: check connector X7. E-310: do not restart, call service. Version 4.1.", ["x7", "service", "4.1"],
  [("tern-controller-manual", "Check connector X7"), ("tern-release-notes", "Programs can now be backed up over the network")]),
 (f"What do parts {PARTS[4][0]} and {PARTS[60][0]} cost, and on which shelves are they?", f"{PARTS[4][4]} on {PARTS[4][2]}; {PARTS[60][4]} on {PARTS[60][2]}.", [PARTS[4][4], PARTS[4][2], PARTS[60][4], PARTS[60][2]], [row(4), row(60)]),
 ("What is the KG-90's grip force and list price, and when will it be launched?", "235 N, 2,480 euros, November 2025.", ["235", "2480", "november"],
  [("kestrel-gripper-datasheet", "KG-90 | 9.0 kg | 235 N"), ("meeting-product-council-july", "set at 2,480 euros"), ("meeting-product-council-june", "from September to November 2025")]),
 ("Compare the cycle time and the supervisor of lines L9 and L10.", "", [], []),
 ("What did the Galway move cost in total, and which supplier sent the largest invoice for it?", "", [], []),
]
TEST = [
 ("Compare lines L3 and L7: who supervises each, how many operators work there, what is the cycle time, and which cooling fluid is used?", "L3: Sunniva Dahl, 3, 24 seconds, none. L7: Ngozi Adeyemi, 8, 130 seconds, Hydrol 46.",
  ["sunniva dahl", "ngozi adeyemi", "3|three", "8|eight", "24", "130", "hydrol 46"], [boss("Sunniva Dahl"), boss("Ngozi Adeyemi"), cycle(24), cycle(130), (H, "The machines on this line use Hydrol 46")]),
 ("Of the production lines with more than five operators, which has the shortest cycle time, who supervises it, and which cooling fluid does it use?", "L6, Owen Tierney, Cutmax 7.", ["l6", "owen tierney", "cutmax 7"],
  [makes("L2", "kestrel housings", 6), makes("L6", "marlin rollers", 7), makes("L7", "halden arm joints", 8), cycle(43), cycle(71), cycle(130)]),
 ("Compare the frame rate and power draw of the OC-5, OC-12, and OC-12X cameras.", "75 fps and 4.2 W; 30 fps and 5.1 W; 140 fps and 9.6 W.", ["75", "4.2", "30", "5.1", "140", "9.6"], [("osprey-camera-datasheet", "OC-12X | 12 megapixels | 140 fps")]),
 ("How long do the Brightmetal and Nordkabel agreements run, and what happens when each one ends?", "Brightmetal 36 months, renews for 12 months unless 90 days' notice is given. Nordkabel 24 months, ends automatically.", ["36", "12", "24"],
  [("supplier-contract-brightmetal", "runs for 36 months"), ("supplier-contract-nordkabel", "runs for 24 months")]),
 ("What does a hot lunch cost for staff, how much can I spend on courses each year, and how many paid days can I take for exams?", "5.40 euros, 1,200 euros, five days.", ["5.40|5.4", "1200", "five|5"],
  [("canteen", "5.40 euros for staff"), ("training-budget", "1,200 euros a year"), ("training-budget", "five paid days a year")]),
 ("How many weeks at full pay does each parent get, and what does the 2025 policy allow per night for a hotel in a capital city?", "26 and 8 weeks; 210 euros.", ["26", "8|eight", "210"],
  [("parental-leave", "26 weeks at full pay"), ("parental-leave", "8 weeks at full pay"), ("expense-policy-2025", "210 euros in capital cities")]),
 ("Which lines use Hydrol 46, who supervises them, and what is the scrap limit of each?", "L2, Jonas Weidmann, 2.0 percent; L7, Ngozi Adeyemi, 0.9 percent.", ["jonas weidmann", "ngozi adeyemi", "2.0|2", "0.9"],
  [(H, "The machines on this line use Hydrol 46"), boss("Jonas Weidmann"), boss("Ngozi Adeyemi"), (H, "Scrap must stay below 2.0 percent"), (H, "Scrap must stay below 0.9 percent")]),
 ("How soon does IT start work on priority 1, priority 2, and priority 3 tickets?", "15 minutes, two hours during service hours, next working day.", ["15 minutes", "two hours|2 hours", "next working day"],
  [(I, "Work starts within 15 minutes"), (I, "Work starts within two hours"), (I, "Work starts on the next working day")]),
 ("How long is the warranty for grippers and for controllers today, and how long was it in 2022?", "24 months, 36 months, and 12 months in 2022.", ["24", "36", "12"], [("warranty-terms", "covered for 24 months"), ("warranty-terms", "covered for 36 months"), ("warranty-faq-old", "covered for 12 months")]),
 ("Who chaired the product council, which rename did it reject, and who coordinates the Galway move?", "Ingrid Solheim; the Osprey range; Aoife Brennan.", ["ingrid solheim", "osprey", "aoife brennan"],
  [("meeting-product-council-july", "rejected the proposal to rename the Osprey range"), ("site-move-galway", "Aoife Brennan coordinates the move")]),
 (f"How many of {PARTS[12][0]} and {PARTS[45][0]} are in stock, and what does each cost?", f"{PARTS[12][3]} at {PARTS[12][4]}; {PARTS[45][3]} at {PARTS[45][4]}.", [PARTS[12][3], PARTS[12][4], PARTS[45][3], PARTS[45][4]], [row(12), row(45)]),
 ("What caused the Vault outage, how many people were affected, and which kind of files must be shared through Vault instead of email?", "An expired TLS certificate; about 340; Restricted files.", ["certificate", "340", "restricted"],
  [("incident-vault-outage", "An expired TLS certificate"), ("incident-vault-outage", "About 340 people"), ("security-handbook", "Restricted files must never be sent by email")]),
 ("Compare the hotel limits in the 2019 and the 2021 travel policies.", "", [], []),
 ("Who leads the night shift on L1 and on L2, and what are their phone numbers?", "", [], []),
]
for name, prefix, items in (("questions-complex", "c", TUNE), ("questions-complex-test", "d", TEST)):
    out = []
    for n, (question, expected, facts, evidence) in enumerate(items, 1):
        for f, quote in evidence: assert norm(quote) in norm(DOCS[f]), (f, quote)
        out.append({"id": f"{prefix}{n:02}", "type": "multiDocument" if evidence else "unanswerable", "question": question, "history": [], "expected": expected, "mustContain": facts,
                    "evidence": [{"file": f + ".md", "quote": q} for f, q in evidence], "approved": True})
    (HERE / f"{name}.json").write_text(json.dumps({"collection": "eval", "questions": out}, indent=1, ensure_ascii=False) + "\n", "utf-8")
    print(name, len(out))
