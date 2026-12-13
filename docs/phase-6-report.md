# Phase 6 results: hardening and final report

Date: 2026-12-13. This was the last planned phase.

## What was built

| Area | Result |
|---|---|
| Speed | The model usually gets less text, without a loss in measured accuracy. Details below. |
| Backup and restore | `./rag backup` and `./rag restore`, encrypted with a password. A backup is read back and checked before it counts as done. |
| Keys | In the macOS Keychain. Existing key files are moved there and deleted at the next start. |
| Failures | Imports wait, without using up attempts, when a service is down, less than 2 GB of disk space is free, or macOS is very short of memory. Messages name the missing service or model. |
| Monitoring | `./rag report` shows answer times. Step times can go to an OpenTelemetry collector on the same Mac. |
| Security | A [review against OWASP ASVS 5.0](security-review.md). It led to three fixes, including a way to sign out. |
| Setup | One command, `./setup.sh` |
| Automatic tests | Set up to run on GitHub after each push |

## Targets

Measured on a 24 GB M5 Pro with made-up documents.

| Target | Practice library, 127 files | 10,000 text files |
|---|---|---|
| First word within 4 s (p95) | 3.2 s over all 93 questions. Typical: 1.7 s. Slowest: 4.1 s. | 3.4 s. Typical: 3.1 s. |
| Search within 1 s (p95) | 1.07 s, slightly missed | 1.2 s, missed |
| Questions stay quick during an import | First word 1.7 s typically, 4.3 s at most, for 18 questions | Not measured |

The largest request of the practice questions is the one that took longest. It needs four pieces of one long price list.

## 10,000 files

The practice documents are short, and hid a problem. With 10,000 made-up service reports of about 550 words, every question filled the limit of 4,000 tokens, and the first word took **5.8 s**.

| Version | First word, typical | p95 | Right answers |
|---|---|---|---|
| Before | 5.8 s | 6.1 s | 50 of 50 |
| Limit of 2,200 tokens | 3.7 s | 4.7 s | 50 of 50 |
| Limit of 1,800 tokens | 3.4 s | 3.5 s | 50 of 50 |
| Final version | 3.1 s | 3.4 s | 50 of 50 |

The limit can be passed, up to 4,000 tokens, by a passage that covers a word or code in the question that nothing earlier covers. A lower fixed limit was rejected: questions that compare four reports lost evidence in 15 of 15 cases. With this rule they kept it in all 45 tests with two, three, or four reports.

- **Import:** 704 s, or 14 files per second.
- **Tried without effect:** larger batches and other cache settings of the model server.
- **Rejected:** leaving out passages that the reranker scores low. Every stricter setting lost evidence.

## Quality after the changes

| Set | Phase 4 | Now |
|---|---|---|
| Main, 60 questions | 93.3% | 95.0% |
| Held back, 20 questions | 90.0% | 90.0% |
| Complex, 13 questions | 92.3% | 92.3% |
| Spreadsheet calculations, 34 questions | 33 right | 33 right |

One more question is right than before, which can be chance. One question that was already answered wrong now also misses part of its evidence. All of these questions have been used during development, so new ones may do worse.

**A mistake found on the way:** the first version of the new limit passed all three question sets, but made the app refuse a spreadsheet question whose result was right. A short, irrelevant passage had slipped into the prompt. The end-to-end check caught it. The rule is corrected and has a test of its own.

## Checks

| Check | Result |
|---|---|
| Automated tests | 203 .NET and 5 parser tests passed |
| End to end, on the installed app | 34 of 34 passed, twice in a row |
| Network ports | No service answers without its key or from another website's page |
| Known vulnerabilities | None in the .NET packages or in the 112 Python packages |
| Backup of the 10,000 files | 5 s and 30 MB, while the app was running |
| Restore after deleting the whole library | 2.6 s. Every document came back, and 50 of 50 answers were right after the index was rebuilt, which took 13 minutes including two interruptions. |
| Embedding model stopped twice during that rebuild | The import waited, continued by itself, and lost nothing |
| Wrong password, damaged or shortened backup, restore while running | Refused, and the library stayed unchanged |
| Missing model file | `./rag start` names it and says how to get it again |
| Settings and sign-out in Safari's engine | Worked, after fixing a blank page that the automated test had missed |

## Memory

With every model loaded, the services hold about 2 GB of their own, plus about 7 GB for the model files. The answering model is released after 15 minutes without questions. The parser adds up to 4 GB while it reads documents.

## Not tested

- **A completely full disk and very low memory.** The waiting is tested with simulated values only.
- **10,000 large PDFs, or the planned 20 GB.** At about 95 pages per minute, 200,000 pages would take about 35 hours.
- **A restore on another Mac,** and `./setup.sh` from an empty folder. It was run on the existing installation, and its three steps were tested from an empty folder before they were joined.
- **An independent security test.** The review was done by the project itself.

## Differences from the specification

| Item | Status |
|---|---|
| Search within 1 s (p95) | Slightly missed, see above |
| Move to PostgreSQL | Possible, not built. The database is reached through Entity Framework, but backups, secure deletion, and a few queries are written for SQLite. |
| Optional encryption inside the app | Not built. FileVault protects the library, and backups have their own encryption. |
| Evaluation on GitHub | Only the tests that need no models. The models are too large for it. |
