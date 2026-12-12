# Phase 1 results

Date: 2026-12-12. Machine: Apple M5 Pro, 24 GB. All documents were made up: 100 good files (60 PDF, 25 DOCX, 15 Markdown; 660 PDF pages) and 7 hostile ones. **No real documents have been tested.**

## Exit criteria

| Criterion | Result |
|---|---|
| Import resumes after a forced stop | Passed. The worker was killed mid-file and the import completed after a restart. An interrupted file waits up to 2 minutes before it is retried. |
| Each failure is reported | Passed. Six unusable files were rejected with a reason, and the rest of the batch continued. |
| Answers stream, with citations that point to retrieved passages | Passed on 100 questions, with no citation problems flagged |
| No duplicates on re-import | Passed |
| Deletion leaves nothing behind | Passed for SQLite (raw files searched), the file store, and search. Qdrant no longer returns deleted vectors, but may keep their bytes on disk until it compacts its storage. |
| Corrupt file, zip bomb, and hung parse fail safely | Passed. The hang was a real deadlock during development, and the time limit ended it. |
| No network, works offline | Passed by blocking, not by disconnecting the Mac. The container has no network interface. The other services and the command line run in a macOS sandbox that refuses internet connections. |
| Speed and memory measured | See below |

Tests: 34 .NET and 5 Python, all passing.

## Answer quality

| | Correct, citing the right file |
|---|---|
| First full run | 87 of 100 |
| After fixing PDF title detection | 99 of 100 |

- The remaining miss was a refusal, not a wrong answer. Search confused near-identical documents that differ only by a revision number. Hybrid search in Phase 3 targets this.
- Two questions with no answer in the documents were refused, and instructions planted in a document were ignored. These are single checks, not a security evaluation.
- The questions follow four simple patterns, and the title fix was tested on the same documents that exposed the bug. Expect lower scores on real documents. Phase 2 measures this properly.

## Speed

| Measure | Target (p95) | Median | p95 |
|---|---|---|---|
| Retrieval, without reranking | 1 s | 0.40 s | 0.42 s |
| First answer token, models loaded | 4 s | 1.3 s | 2.1 s |
| Complete answer | none | 2.0 s | 2.6 s |

Contexts were short, so longer documents will be slower. The first question after a start or 15 idle minutes also loads the model; one such answer took 3.6 s to its first token.

PDF parsing takes 93% of import time:

| Parser setup, same 61-page PDF | Pages per second |
|---|---|
| Container, 4 cores | 1.7 |
| **Container, 8 cores (current)** | **2.4** |
| Container, 10 cores | 3.0 |
| Outside the container, 10 CPU threads | 6.5 |
| Outside the container, GPU | 9.6-13.7 |
| Text only, no layout or tables | over 2,000 |

Across the whole sample the current setup averaged 1.4 pages per second, because every PDF also has a startup cost. **At that rate, 200,000 pages take about 39 hours.** The native runs split the text into more pieces than the container did (430 against 103), so their quality must be compared before switching.

## Memory

| Component | Peak |
|---|---|
| Models | 7.2 GB |
| Virtual machine, during import only | 3.9 GB |
| Parser, inside that VM | 3.1 GB of its 3.5 GB limit |
| .NET processes | 0.3 GB |
| Qdrant | 0.1 GB |

Swap did not grow during the first import, and free memory stayed at 44% or more. Heavy chatting during an import was not measured. The VM stops after 5 idle minutes.

## Changes from the design

- **Tools come from official downloads, not Homebrew**, so setup needs no password.
- **The service key is a file only your account can read**, not a Keychain entry, because llama-server reads its key from a file. The Keychain token for the API is still planned for Phase 5.
- **A macOS sandbox now blocks internet access** for every native process. This is extra protection. Apple marks the tool it uses as deprecated.
- **Service start and stop is a shell script** rather than .NET code.
- **The VM has 8 cores** instead of 4.
- **OpenTelemetry is postponed** to Phase 5. Timings are stored in the database until then.

## Known limitations

- **Correction, Phase 2:** two internal model servers accepted requests from this Mac without the key. See the [Phase 2 report](phase-2-report.md). Fixed.
- Scanned pages have no OCR until Phase 4. Files without any text are reported as failed, but pages without text inside a readable PDF are recorded only in the database.
- After a parser update, documents must be deleted and imported again.
- Pausing imports when memory runs low is not built yet.
- The command that replaces an unresponsive parser container has not been tested.
- If the VM is started by the build or test scripts, it has internet access until it next stops. The parser container never does.
- Docling sometimes merges a heading into a paragraph or two table headers into one.
- Docker's older image builder still works but is deprecated.
- The project is not in Git yet, and there is no CI.
