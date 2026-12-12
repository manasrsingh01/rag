"""Watches the job folder and parses one file at a time, each in its own short-lived process."""
from __future__ import annotations

import hashlib
import json
import os
import re
import resource
import shutil
import signal
import sys
import tempfile
import time
from pathlib import Path

JOBS = Path(os.environ.get("JOBS_DIR", "/jobs"))
MAX_FILES = int(os.environ.get("MAX_FILES", "200"))
JOB_ID = re.compile(r"^[0-9a-f]{8}(-[0-9a-f]{4}){3}-[0-9a-f]{12}$")
MAX_RESULT_BYTES = 500_000_000


def write_result(folder: Path, result: dict) -> None:
    temporary = folder / "result.tmp"
    with temporary.open("w", encoding="utf-8") as stream:
        json.dump(result, stream, ensure_ascii=False)
        stream.flush()
        os.fsync(stream.fileno())
    temporary.rename(folder / "result.json")


def failure(manifest: dict, code: str, message: str) -> dict:
    return {"schemaVersion": "1.0", "parserVersion": "ragparser-1", "jobId": manifest["jobId"],
            "sourceSha256": manifest["sourceSha256"], "status": "failed",
            "metadata": {"detectedMediaType": manifest["expectedMediaType"]},
            "blocks": [], "warnings": [], "errors": [{"code": code, "message": message}]}


def parse(folder: Path, manifest: dict) -> None:
    """Runs in the child process."""
    from .convert import FORMATS, convert
    from .detect import RejectedFile, verify

    resource.setrlimit(resource.RLIMIT_CORE, (0, 0))
    resource.setrlimit(resource.RLIMIT_FSIZE, (MAX_RESULT_BYTES, MAX_RESULT_BYTES))
    Path("/proc/self/oom_score_adj").write_text("1000")  # if memory runs out, this process goes first
    source = folder / "input.bin"
    try:
        with source.open("rb") as stream:
            if hashlib.file_digest(stream, "sha256").hexdigest() != manifest["sourceSha256"]:
                raise RejectedFile("hash_mismatch", "The file changed while it was being copied.")
        media_type = verify(source, manifest["expectedMediaType"])
        with tempfile.TemporaryDirectory() as scratch:
            named = Path(scratch) / FORMATS[media_type][1]  # Docling needs an extension
            shutil.copyfile(source, named)
            body = convert(named, media_type, manifest["maxPages"], manifest["timeoutSeconds"])
        write_result(folder, {"schemaVersion": "1.0", "jobId": manifest["jobId"],
                              "sourceSha256": manifest["sourceSha256"], **body})
    except RejectedFile as rejected:
        write_result(folder, failure(manifest, rejected.code, rejected.message))
    except MemoryError:
        write_result(folder, failure(manifest, "out_of_memory", "The document needs too much memory."))
    except Exception as error:  # only the type is reported: messages can contain document text
        write_result(folder, failure(manifest, "parser_error", f"Unexpected {type(error).__name__}."))


def run_job(folder: Path, manifest: dict) -> None:
    child = os.fork()
    if child == 0:
        os.setsid()
        try:
            parse(folder, manifest)
        finally:
            os._exit(0)
    deadline = time.monotonic() + manifest["timeoutSeconds"]
    timed_out = False
    while os.waitpid(child, os.WNOHANG)[0] == 0:
        if time.monotonic() > deadline:
            timed_out = True
            os.killpg(child, signal.SIGKILL)
            os.waitpid(child, 0)
            break
        time.sleep(0.05)
    if not (folder / "result.json").exists():
        code = "timeout" if timed_out else "parser_crashed"
        write_result(folder, failure(manifest, code, "Parsing did not finish."))


def next_job() -> tuple[Path, dict] | None:
    for folder in sorted(JOBS.iterdir()):
        if folder.is_symlink() or not JOB_ID.match(folder.name) or (folder / "result.json").exists():
            continue
        try:
            manifest = json.loads((folder / "manifest.json").read_text("utf-8"))
        except (OSError, ValueError):
            continue  # not ready yet, or already removed
        if manifest.get("jobId") == folder.name:
            return folder, manifest
    return None


def main() -> None:
    from .convert import preload

    signal.signal(signal.SIGTERM, lambda *_: sys.exit(0))
    preload()
    threads = len(os.listdir("/proc/self/task"))
    if threads != 1:
        sys.exit(f"refusing to start: {threads} threads before fork would risk deadlocks")
    (JOBS / "parser.ready").write_text(str(time.time()))
    print("parser ready", flush=True)
    done = 0
    while done < MAX_FILES:
        job = next_job()
        if job is None:
            time.sleep(0.1)
            continue
        run_job(*job)
        done += 1
    print("restarting after the file limit", flush=True)  # Docker's restart policy starts a clean container


if __name__ == "__main__":
    main()
