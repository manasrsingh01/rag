"""Asks the running application about made-up documents that contradict each other, and checks that the current one wins.

Usage: python3 tests/check-dates.py [tune|final]     LocalRag must be running. Takes about 4 minutes.
"""
import json, os, re, shutil, subprocess, sys, tempfile, time, urllib.request
from pathlib import Path

root = Path(__file__).parents[1]; sys.path.insert(0, str(root / "eval/synthetic"))
from build_dates import DOCS, QUESTIONS
key = subprocess.run([root / "rag", "key"], capture_output=True, text=True, check=True).stdout.strip()

def call(path, body=None, method=None):
    r = urllib.request.Request("http://127.0.0.1:5210/api/v1" + path, None if body is None else json.dumps(body).encode(), {"Authorization": f"Bearer {key}", "Content-Type": "application/json"}, method=method)
    with urllib.request.urlopen(r, timeout=900) as reply: return reply.read().decode()

def where(text, words): return min((i for w in words if (i := text.find(w.lower())) >= 0), default=-1)

def judge(q, answer, refused, cited):
    """Returns what is wrong, or None."""
    if q.get("refuse"): return None if refused else "should have refused"
    text = re.sub(r"\[S\d+\]", "", answer).lower()
    missing = [m for m in q["must"] if where(text, m.split("|")) < 0]
    if missing: return f"lacks {missing}"
    old = where(text, q["old"]); new = where(text, q.get("lead") or q["must"][0].split("|"))
    if old >= 0 and not 0 <= new < old: return "names the old or wrong value first"
    if old >= 0 and not re.search(r"older|earlier|previous|outdated|former|replaced|no longer|used to|\bold\b", text): return "does not say which one is out of date"
    if re.search(r"sources? (disagree|differ|conflict)", text[:120]): return "does not decide"
    extra = [c for c in cited if any(c == a + ".md" for a in q.get("avoid", []))]
    return f"uses an unrelated document: {extra}" if extra else None

work = Path(tempfile.mkdtemp(prefix="localrag-dates-", dir="/private/tmp"))
subprocess.run([sys.executable, root / "eval/synthetic/build_dates.py", work], check=True, stdout=subprocess.DEVNULL)
collection = json.loads(call("/collections", {"name": f"dates {os.getpid()}"}))["id"]; wrong = 0
try:
    call(f"/collections/{collection}/folder", {"folder": str(work)}, "PUT")
    for _ in range(90):
        time.sleep(2); state = next(c for c in json.loads(call("/collections")) if c["id"] == collection)
        if state["documents"] == len(DOCS) and state["working"] == 0: break
    else: sys.exit("The documents were not imported.")
    for name in sys.argv[1:] or QUESTIONS:
        right = 0
        for q in QUESTIONS[name]:
            sources, done = [], None
            for line in call("/ask", {"collectionId": collection, "question": q["q"]}).splitlines():
                if not line.startswith("data: "): continue
                event = json.loads(line[6:]); sources = event.get("passages", sources); done = event if "answer" in event else done
            done = done or {"answer": "(failed)", "refused": False, "cited": []}
            cited = [Path(p["path"]).name for p in sources if p["label"] in done["cited"]]
            problem = judge(q, done["answer"], done["refused"], cited); right += problem is None
            print(f"{'ok   ' if problem is None else 'WRONG'} {q['q']}\n        {done['answer'][:260]!r}" + (f"\n        {problem}" if problem else ""), flush=True)
        wrong += len(QUESTIONS[name]) - right; print(f"== {name}: {right} of {len(QUESTIONS[name])} right\n", flush=True)
finally:
    call(f"/collections/{collection}", method="DELETE"); shutil.rmtree(work)
sys.exit(1 if wrong else 0)
