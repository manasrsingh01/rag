"""Sends files through the running parser container and validates each result. Usage: drive.py <files...>

FACTS=<json>    texts that must be found in each file
GOLDEN=<folder> compares with the saved result for each file there. With UPDATE=1, saves the results instead: check every change by eye.
SHOW=1          prints the first blocks
"""
from collections import Counter
import hashlib, json, os, shutil, sys, time, uuid
from pathlib import Path
from jsonschema import Draft7Validator

root = Path(__file__).parents[2]
jobs = Path(os.environ["RAG_HOME"]) / "jobs"
schema = Draft7Validator(json.loads((root / "contracts/parsed-document.schema.json").read_text()))
OFFICE = "application/vnd.openxmlformats-officedocument."
TYPES = {".pdf": "application/pdf", ".md": "text/markdown", ".docx": OFFICE + "wordprocessingml.document", ".pptx": OFFICE + "presentationml.presentation",
         ".xlsx": OFFICE + "spreadsheetml.sheet", ".csv": "text/csv", ".html": "text/html", ".rtf": "application/rtf", ".epub": "application/epub+zip",
         ".eml": "message/rfc822", ".msg": "application/vnd.ms-outlook", ".png": "image/png", ".jpg": "image/jpeg"}
facts = json.loads(Path(os.environ["FACTS"]).read_text()) if "FACTS" in os.environ else {}  # texts that must be found, by file name
missing = 0
for name in sys.argv[1:]:
    source = Path(name); job = str(uuid.uuid4()); folder = jobs / job; folder.mkdir()
    shutil.copyfile(source, folder / "input.bin")
    sha = hashlib.sha256(source.read_bytes()).hexdigest()
    (folder / "m.tmp").write_text(json.dumps({"jobId": job, "sourceSha256": sha, "expectedMediaType": TYPES[source.suffix],
        "maxPages": 5000, "timeoutSeconds": int(os.environ.get("T", "600"))}))
    start = time.monotonic(); (folder / "m.tmp").rename(folder / "manifest.json")
    while not (folder / "result.json").exists():
        if not (jobs / "parser.ready").exists(): shutil.rmtree(folder); sys.exit("The parser was stopped during the check. Run scripts/parser-up.sh and try again.")
        time.sleep(0.02)
    took = time.monotonic() - start
    r = json.loads((folder / "result.json").read_text()); shutil.rmtree(folder)
    problems = [e.message[:80] for e in schema.iter_errors(r)]
    if "GOLDEN" in os.environ:
        place = lambda b: next((f"{k} {v}" for k, v in b["location"].items() if k != "boundingBox"), "")
        now = [r["metadata"], *([b["type"], place(b), " > ".join(b["headingPath"]), b["text"], [[c["row"], c["column"], c.get("rowSpan", 1), c.get("columnSpan", 1), c.get("isHeader", False), c["text"]] for c in b["table"]["cells"]] if "table" in b else None] for b in r["blocks"]),
               [w["code"] for w in r["warnings"]]]
        saved = Path(os.environ["GOLDEN"]) / (source.name + ".json")
        text = "[\n" + ",\n".join(json.dumps(line, ensure_ascii=False) for line in now) + "\n]\n"
        if "UPDATE" in os.environ: saved.write_text(text)
        elif not saved.exists() or saved.read_text() != text: problems.append("differs from the golden file")
    missing += len(problems)
    pages = r["metadata"].get("pageCount")
    everything = " ".join(b["text"] for b in r["blocks"])
    lost = [fact for fact in facts.get(source.name, []) if fact not in everything]
    missing += len(lost)
    print(f'{source.name:24} {r["status"]:9} {took:6.2f}s pages={pages} blocks={len(r["blocks"])} tables={sum("table" in b for b in r["blocks"])} warn={dict(Counter(w["code"] for w in r["warnings"]))} err={[e["code"] for e in r["errors"]]} contract={"ok" if not problems else problems[:2]} missing={lost}', flush=True)
    if os.environ.get("SHOW"):
        for b in r["blocks"][:14]: print("   ", b["type"], b["headingPath"], {k: v for k, v in b["location"].items() if k != "boundingBox"}, b.get("ocrConfidence", ""), repr(b["text"][:110]))
sys.exit(1 if missing else 0)
