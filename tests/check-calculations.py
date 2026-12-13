"""Asks the running application about made-up spreadsheets and compares the answers with exact results.

Usage: python3 tests/check-calculations.py [tune|tune-2|held-back]     LocalRag must be running. Takes about 4 minutes.
The "tune" sets were used while improving the instructions, the "held-back" ones only to check them.
"""
import csv, json, os, random, re, subprocess, sys, tempfile, time, urllib.request
from datetime import date, timedelta
from pathlib import Path

home = Path(os.environ.get("RAG_HOME", Path.home() / "Library/Application Support/LocalRag"))
key = subprocess.run([Path(__file__).parents[1] / "rag", "key"], capture_output=True, text=True, check=True).stdout.strip()
base = "http://127.0.0.1:5210/api/v1"

def call(path, body=None, method=None):
    r = urllib.request.Request(base + path, None if body is None else json.dumps(body).encode(), {"Authorization": f"Bearer {key}", "Content-Type": "application/json"}, method=method)
    with urllib.request.urlopen(r, timeout=180) as reply: return reply.read().decode()

def ask(collection, question):
    start = time.monotonic(); sources = done = None
    for line in call("/ask", {"collectionId": collection, "question": question}).splitlines():
        if not line.startswith("data: "): continue
        event = json.loads(line[6:])
        sources = event if "passages" in event else sources
        done = event if "answer" in event else done
    calculation = next((p["text"] for p in (sources or {}).get("passages", []) if p["headingPath"] == "Calculation"), None)
    return done or {"answer": "(failed)", "problems": []}, calculation, time.monotonic() - start

random.seed(20261213)
work = Path(tempfile.mkdtemp(prefix="localrag-calc-", dir="/private/tmp"))
def table(name, header, rows):
    with open(work / name, "w", newline="") as f: csv.writer(f).writerows([header, *rows])
    return rows

stops = table("machine-stops.csv", ["Machine", "Site", "Downtime (minutes)", "Cause"],
    [[f"M-{100 + i}", random.choice(["Esbjerg", "Malmo", "Bremen"]), random.randint(5, 299), random.choice(["Power", "Sensor", "Worn belt"])] for i in range(90)])
loans = table("library-loans.csv", ["Title", "Branch", "Genre", "Loans", "Late fees (EUR)", "Added"],
    [[f"Book {i:03}", random.choice(["Harbour", "Old Town", "Westend", "Hillside"]), random.choice(["Crime", "Travel", "History", "Science"]), random.randint(0, 180), f"{random.uniform(0, 60):.2f}",
      (date(2023, 1, 1) + timedelta(days=random.randint(0, 1090))).isoformat()] for i in range(1, 141)])
trips = table("van-trips.csv", ["Trip", "Driver", "Destination", "Distance km", "Fuel litres", "Date", "Delayed"],
    [[f"T{i:04}", random.choice(["Amara", "Jonas", "Priya", "Luca", "Wren"]), random.choice(["Lyon", "Ghent", "Turin", "Basel"]), random.randint(40, 900), f"{random.uniform(5, 90):.1f}",
      (date(2025, 1, 1) + timedelta(days=random.randint(0, 364))).isoformat(), random.choice(["yes", "no", "no"])] for i in range(1, 121)])

def total(rows, column, test=lambda r: True): return sum(float(r[column]) for r in rows if test(r))
def count(rows, test): return sum(1 for r in rows if test(r))
def mean(rows, column, test=lambda r: True): return total(rows, column, test) / count(rows, test)
sites, branches = ["Esbjerg", "Malmo", "Bremen"], ["Harbour", "Old Town", "Westend", "Hillside"]
longest = max(stops, key=lambda r: r[2]); busiest = max(loans, key=lambda r: r[3])
power = [r for r in stops if r[1] == "Esbjerg" and r[3] == "Power"]

# Each question with everything that the answer must contain: numbers are compared after rounding, texts as written.
TUNE = [
    ("What is the average downtime in minutes of the machines in Esbjerg?", [mean(stops, 2, lambda r: r[1] == "Esbjerg")]),
    ("What is the average downtime of all machines?", [mean(stops, 2)]),
    ("What is the average downtime in minutes for each site?", [mean(stops, 2, lambda r, s=s: r[1] == s) for s in sites]),
    ("How much downtime did sensor faults cause in total?", [total(stops, 2, lambda r: r[3] == "Sensor")]),
    ("Which machine had the longest downtime?", [longest[0]]),
    ("How many machines were down for more than 200 minutes?", [count(stops, lambda r: r[2] > 200)]),
    ("What is the total downtime of the machines in Bremen?", [total(stops, 2, lambda r: r[1] == "Bremen")]),
    ("List the downtime of each machine in Esbjerg that had a power failure.", [x for r in power for x in (r[0], r[2])]),
    ("How long was machine M-117 down, and why?", [stops[17][2], stops[17][3]]),
    ("Which site had the most downtime?", [max(sites, key=lambda s: total(stops, 2, lambda r: r[1] == s))]),
]
TUNE_2 = [
    ("How many loans did the books of the Harbour branch have altogether?", [total(loans, 3, lambda r: r[1] == "Harbour")]),
    ("What is the average number of loans per crime book?", [mean(loans, 3, lambda r: r[2] == "Crime")]),
    ("How much did the library collect in late fees for travel books?", [total(loans, 4, lambda r: r[2] == "Travel")]),
    ("How many books were added in 2024?", [count(loans, lambda r: r[5].startswith("2024"))]),
    ("Which book was borrowed most often?", [busiest[0], busiest[3]]),
    ("How many books does each branch have?", [count(loans, lambda r, b=b: r[1] == b) for b in branches]),
    ("How many books were never borrowed or borrowed fewer than 10 times?", [count(loans, lambda r: r[3] < 10)]),
    ("Which genre brought in the highest late fees?", [max(["Crime", "Travel", "History", "Science"], key=lambda g: total(loans, 4, lambda r: r[2] == g))]),
    ("What percentage of the books are history books?", [100 * count(loans, lambda r: r[2] == "History") / len(loans)]),
    ("In which branch is Book 077, and how many loans does it have?", [loans[76][1], loans[76][3]]),
    ("What are the total late fees of science books in the Westend branch?", [total(loans, 4, lambda r: r[2] == "Science" and r[1] == "Westend")]),
    ("What is the difference between the total loans of Old Town and Hillside?", [abs(total(loans, 3, lambda r: r[1] == "Old Town") - total(loans, 3, lambda r: r[1] == "Hillside"))]),
]
HELD_BACK = [
    ("How many trips did Priya make?", [count(trips, lambda r: r[1] == "Priya")]),
    ("What distance did Jonas drive in total?", [total(trips, 3, lambda r: r[1] == "Jonas")]),
    ("What share of the trips were delayed, in percent?", [100 * count(trips, lambda r: r[6] == "yes") / len(trips)]),
    ("How many trips went to each destination?", [count(trips, lambda r, d=d: r[2] == d) for d in ("Lyon", "Ghent", "Turin", "Basel")]),
    ("What was the average fuel use per trip to Turin?", [mean(trips, 4, lambda r: r[2] == "Turin")]),
    ("Which driver covered the greatest distance overall?", [max(("Amara", "Jonas", "Priya", "Luca", "Wren"), key=lambda d: total(trips, 3, lambda r: r[1] == d))]),
    ("How many litres of fuel were used per 100 km over all trips?", [100 * total(trips, 4) / total(trips, 3)]),
    ("How many trips took place in March 2025?", [count(trips, lambda r: r[5].startswith("2025-03"))]),
    ("Where did trip T0058 go, and how far was it?", [trips[57][2], trips[57][3]]),
    ("How many trips to Basel were longer than 500 km?", [count(trips, lambda r: r[2] == "Basel" and r[3] > 500)]),
    ("What was the shortest trip to Ghent in km?", [min(r[3] for r in trips if r[2] == "Ghent")]),
    ("How many different drivers were delayed at least once?", [len({r[1] for r in trips if r[6] == "yes"})]),
]

def holds(answer, wanted):
    if isinstance(wanted, str): return wanted.lower() in answer.lower()
    numbers = [n for n in re.findall(r"(?<![\w.-])\d+(?:\.\d+)?", re.sub(r"\[S\d+\]", "", answer.replace(",", "")))]
    return any(round(float(wanted), min(2, len(n.partition(".")[2]))) == round(float(n), 2) and (float(wanted).is_integer() or "." in n or wanted > 100) for n in numbers)

sets = {"tune": TUNE, "tune-2": TUNE_2, "held-back": HELD_BACK}
collection = json.loads(call("/collections", {"name": f"calculations {os.getpid()}"}))["id"]
wrong = 0
try:
    call(f"/collections/{collection}/folder", {"folder": str(work)}, "PUT")
    for _ in range(90):
        time.sleep(2); state = next(c for c in json.loads(call("/collections")) if c["id"] == collection)
        if state["documents"] == 3 and state["working"] == 0: break
    else: sys.exit("The documents were not imported.")
    for name in sys.argv[1:] or sets:
        right = 0; times = []
        for question, wanted in sets[name]:
            done, calculation, took = ask(collection, question); times.append(took)
            ok = all(holds(done["answer"], w) for w in wanted); right += ok
            print(f"{'ok   ' if ok else 'WRONG'} {took:4.1f}s {question}")
            if not ok:
                print(f"        expected {[round(w, 2) if not isinstance(w, str) else w for w in wanted]}\n        answer   {done['answer'][:300]!r}\n        flagged  {bool(done.get('problems'))}, refused {done.get('refused')}\n        {(calculation or 'no calculation')[-420:]!r}")
        wrong += len(sets[name]) - right
        print(f"== {name}: {right} of {len(sets[name])} right, median {sorted(times)[len(times) // 2]:.1f} s per answer\n", flush=True)
finally:
    call(f"/collections/{collection}", method="DELETE"); subprocess.run(["rm", "-rf", str(work)])
sys.exit(1 if wrong else 0)
