# Phase 4 results

Date: 2026-12-13. **All measurements use made-up documents** on a 24 GB Mac with an M5 Pro. Scores and speeds on real documents will differ.

## Result

LocalRag now reads every file type in the specification except old Office files and audio. It recognizes text in scans, follows folders, calculates from spreadsheets, and can limit a search by file type, tag, or date.

On the practice questions, answers are as good as before this phase. In a new test with exact results, 33 of 34 spreadsheet questions were answered correctly. **The first word still misses the 4-second target on complex questions** (5.2 s at p95), and meets it on the other two sets.

## What was built

| Area | Built |
|---|---|
| File types | PDF, including scans, DOCX, PPTX, XLSX, CSV, HTML, EPUB, RTF, Markdown, text, EML, MSG, JSON, XML, source code, and images |
| Detection | By content, not by name. A file that is not what it claims to be is refused. |
| Text recognition | Only on pages without text of their own. Uncertain results are marked in Documents. |
| Followed folders | New, changed, renamed, and deleted files are picked up. A file that only moved is not read again. |
| Filters | File type, tag, and date, in the app, the command line, and the API. They apply inside the search, not afterwards. |
| Spreadsheets | Totals, averages, and counts come from a database query over every row. The source shows the result and the query. |
| Reading again | `./rag reread` reads stored files again after the parser was improved |

## Calculations

The first version passed 5 of 6 checks. A stricter test with 10 questions then got only **6 right**. Sometimes the model ignored a correct result because nothing said which rows it covered. In an earlier trial it had also added up a partial list itself, and got a wrong total. Now each result says in words what it shows, and partial lists of the same table are left out.

| Set | Right |
|---|---|
| Questions used while improving, first table | 10 of 10 |
| Questions used while improving, second table | 11 of 12 |
| New questions on a third table, run once | **12 of 12** |

The wrong answer gave the share of history books as 20.9% instead of 20.7%, because the query weighted books by their loans. **Nothing warned about this mistake.** For important figures, open the source and read the query. Answers took about 4 to 4.5 seconds (median).

`python3 tests/check-calculations.py` repeats this test.

## Reading speed and memory

| Files | Speed | Peak memory of the parser (limit 3.5 GB) |
|---|---|---|
| Digital PDFs: 20 files, 290 pages | 95 pages per minute. The longest file, with 151 pages, reached 142. | 2.9 GB |
| Scanned PDF: one file, 300 pages | 44 pages per minute | 2.5 GB |

Memory includes cached files. Small files are slower per page, because each takes about 3 seconds to start.

## Practice questions

All documents were read again with the new parser before this run.

| | Main, 60 questions | Held back in Phase 2, 20 questions | Complex, 13 questions |
|---|---|---|---|
| Correct, as graded | 93.3% | 90.0% | 92.3% |
| All evidence given to the model | 100% | 100% | 90.9% |
| Unanswerable questions refused | 12 of 12 | 6 of 6 | 2 of 2 |
| Wrongly refused | 2 of 48 | 0 of 14 | 0 of 11 |
| Citation precision | 95.7% | 88.1% | 98.5% |
| First word, median | 1.95 s | 1.55 s | 2.36 s |
| First word, p95 (target: under 4 s) | 3.26 s | 3.10 s | **5.25 s** |

Of the 93 answers, 91 are word for word the same as before the documents were read again. The other two are reworded and still right.

**What is still wrong:** seven answers were graded wrong. In my reading, one of them (fac07) is right. Two were refused although the evidence was there (tab03, mul06). The others include a "yes" followed by the opposite explanation (fac18), an answer that corrects itself halfway (mul04), and the wrong one of two contracts (mul01).

These sets were used during development, so they show that nothing got worse, not how well new questions work.

Passages that the reranker considers irrelevant are now left out. Four limits were compared, and the one chosen lost no evidence on any set.

## Checks

| Check | Result |
|---|---|
| Automated tests | 178 .NET and 5 parser tests passed |
| `scripts/check-end-to-end.sh`, with the real models and parser | All 34 checks passed: every file type, calculations, instructions hidden in a document, filters, followed folders, complete deletion, and network access |
| `scripts/check-parser.sh`, 15 files compared with saved results | Passed. They include a scan, two columns, a merged table, and slides. |
| Hostile files: archive bombs, XML attacks, oversized and disguised files | All refused |
| 18 forbidden database queries, and one that never ends | All refused or stopped |
| `scripts/check-ports.sh` | Passed |
| New screens, light and dark, wide and narrow | Checked by eye. Four display problems were found and fixed. |

**Found and fixed: an open port.** Colima, which runs the parser's virtual machine, forwards its ports to the whole network by default. When a build or test script started the machine, its DNS service on port 53 could be reached from other computers. It gave no access to documents. When LocalRag starts the machine, the macOS sandbox blocks this. Now all ports stay on this Mac, and the port check covers the virtual machine.

## Known limitations

- **Old Office files (DOC, XLS, PPT) and audio are not supported.** Both were optional in the specification.
- Attachments of emails, hidden sheets, and HEIC photos are not read.
- Headings in RTF files are lost.
- Emptying a followed folder, or disconnecting its disk, removes nothing from the library. This protects against accidents. Remove such documents in the app.
- Questions about spreadsheets take longer, because the model first writes a query.
- Documents read before this phase keep their old text until you run `./rag reread`.
- Only one Mac has been tested. There, a complete setup from an empty folder worked: the download and the build took under 4 minutes each on a fast connection, and all 34 end-to-end checks passed. It used 17 GB.

## Differences from the specification

| Item | Status |
|---|---|
| Plugins for old Office files and audio | Not built |
| Database queries in a separate sandbox | They run inside the app's process, in memory, with file and network access switched off and settings locked. The app itself runs in the macOS sandbox. |
| Keys in the macOS Keychain, backup and restore | Phase 6 |
