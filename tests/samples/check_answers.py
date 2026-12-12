"""Asks one question per made-up document through the CLI. A smoke test, not the Phase 2 evaluation.
Usage: check_answers.py <samples-folder> [every-nth]"""
import json, re, statistics, subprocess, sys
from pathlib import Path
out = Path(sys.argv[1]); step = int(sys.argv[2]) if len(sys.argv) > 2 else 1
facts = json.loads((out / "facts.json").read_text())[::step]
right = cited = flagged = 0; retrieval, first, total = [], [], []
for fact in facts:
    text = subprocess.run(["./rag", "ask", "--debug", fact["question"]], capture_output=True, text=True).stdout
    answer = text.split("\nSources")[0].split("\nRetrieved")[0]
    claims = re.sub(r"\[S\d+\]", "", answer)
    ok = re.search(rf"(?<!\d){fact['answer']}(?!\d)", claims) is not None
    source = fact["file"] in text.split("\nSources")[-1].split("\nCheck this")[0].split("\nRetrieved")[0]
    right += ok; cited += source; flagged += "Check this answer" in text
    if not (ok and source): print("MISS", fact, "->", answer.strip()[:200].replace("\n", " "))
    if m := re.search(r"Retrieved \((\d+) ms; first token (\d*) ms; total (\d+)", text):
        retrieval.append(int(m[1])); total.append(int(m[3]))
        if m[2]: first.append(int(m[2]))
p95 = lambda v: sorted(v)[min(len(v) - 1, int(len(v) * 0.95))] if v else None
print(f"{len(facts)} questions: {right} correct, {cited} cite the right file, {flagged} flagged for checking")
for name, v in (("retrieval", retrieval), ("first token", first), ("total", total)):
    if v: print(f"{name:12} median {statistics.median(v):.0f} ms, p95 {p95(v)} ms, max {max(v)} ms")
