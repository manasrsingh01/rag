# LocalRag

Ask questions about your own documents and get answers with sources. Everything runs on your own Mac, and no document, question, or answer leaves it.

![LocalRag answers a question about a spreadsheet. Next to the answer, the source panel shows the calculated table and the query behind it.](docs/images/screenshot.png)

*A question about a sample spreadsheet, with the calculation behind the answer.*

**Status:** all planned work is finished. See [limitations](#limitations).

![Architecture: the browser and terminal connect to a .NET application, which uses local language models, local storage, and an isolated document parser.](docs/images/architecture.svg)

**File types:** PDF, including scans; Word, PowerPoint, and Excel (DOCX, PPTX, XLSX); CSV; email (EML, MSG); images with text (PNG, JPEG, TIFF, WebP, BMP); HTML, EPUB, RTF, Markdown, plain text and logs, JSON, XML, and source code. Old Office files (DOC, XLS, PPT) must be saved in the new format first. Attachments of emails are not read.

## Set up

You need:

- A Mac with Apple Silicon. LocalRag was built and measured on one with 24 GB of memory. Less is untested.
- About 25 GB of free disk space during the setup
- The answering model (Cascade-3, 18 GB) and a llama.cpp server for it, on port 8795. **The setup does not install these.** `./rag start` runs `~/.local/bin/cascade-server`, or the script named in `CHAT_SERVER`, and stops if there is none.
- Internet access for the setup only

```bash
git clone https://github.com/manasrsingh01/rag.git && cd rag
./setup.sh      # downloads about 3 GB of tools and small models, builds, and starts
./rag open
```

It took about 8 minutes on that Mac. No password is needed, and nothing is installed system-wide. You can run it again after an update or a failure. Other Macs are untested, so please open an issue if a step fails.

## How well it works

Measured on a 24 GB Mac (M5 Pro) with **made-up documents**. Your results will differ.

**These figures are from 2026-12-13,** when a smaller model (Qwen3.5-9B) wrote the answers. The answering model has changed since, and answers are now also reviewed and sometimes rewritten. The table has not been measured again.

| What | Result |
|---|---|
| Practice questions answered correctly | 90% to 95% on three sets, 93 questions in total |
| Questions that the documents cannot answer | All 20 refused instead of guessed |
| Spreadsheet questions compared with exact results | 33 of 34 right |
| Time to the first word | 1.7 seconds typically, 95% within 3.2 seconds. The slowest of the 93 took 4.1 seconds. |
| With 10,000 text files | 50 of 50 lookups right. First word in 3.1 seconds typically, 95% within 3.4 seconds. |
| Importing those 10,000 short text files | 12 minutes |
| Reading digital PDFs | About 95 pages per minute |
| Reading scans | About 44 pages per minute |

The practice questions were also used during development, so new questions may do worse. More measurements are in the [design](docs/design.md#measurements).

## Use the app

```bash
./rag open
```

This starts LocalRag if needed and opens it in your browser, signed in. The address works only on this Mac.

- **Ask:** type a question and press Return. Click a number in the answer to see the passage it came from.
- **Ask several questions at once:** paste a list, one question per line. Each is answered in turn.
- **Review:** each answer is checked against its sources. If a problem is found, it is rewritten once, so the text on screen can change.
- **Check accuracy:** each answer shows how many of its statements its sources back up. Click it to see every statement. It cannot tell whether your documents are right or whether something is missing.
- **Add documents:** drop files or folders anywhere in the window.
- **Find your files:** Documents shows the folder of each collection. Files you add are saved there. New collections use `~/LocalRag/<name>`, and the pencil button changes the folder.
- **Follow a folder:** with **Follow this folder automatically** on, files that you put in, change, rename, or delete there are picked up within seconds. A deleted file leaves the library after about a minute, and answers that used it are erased. This is on for collections you create in the app. Otherwise, click **Check folder**.
- **Search only some documents:** click **All documents** below the question box to choose file types, tags, or dates. Set tags in Documents.
- **Ask about numbers in a spreadsheet:** totals, averages, and counts are calculated from every row. Open the source **Calculation** to see the result and the query.
- **Remove a document:** LocalRag forgets it and erases answers that used it. The file stays in its folder and is not imported again unless you add it yourself.

## Use the command line

```bash
./rag ingest ~/Documents/manuals
./rag ask "What torque do the base bolts need?"
./rag ask --debug "..."              # also shows the passages found, scores, and timings
./rag ingest ~/Work -c work          # separate collections are searched separately
./rag ask --type pdf --tag finance --from 2026-01-01 "..."   # searches only some documents
./rag tag ~/Documents/manuals safety pumps                   # sets tags; without tags, removes them
./rag watch on -c work               # follows the collection's folder
./rag delete ~/Documents/manuals     # removes the library's copy, never your originals
./rag report                         # failures and processing times
./rag reindex                        # rebuilds the search index without reading the files again
./rag reread                         # reads the stored files again, after the parser was improved
./rag backup                         # saves the library in one encrypted file
./rag restore <file>                 # brings a backup back
./rag key                            # shows the key that programs need for the API
./rag status                         # shows which services are running
./rag stop                           # stops everything and frees the memory
```

An import continues in the background if you close the Terminal window. "Check this answer" below an answer means an automatic check found a missing citation, or a number or quote that is not in the cited source.

## Back up and restore

```bash
./rag backup                          # asks for a password, saves to ~/LocalRag backups
./rag backup /Volumes/Disk/           # or to another disk
./rag backup --check <file>           # tests an existing backup
./rag restore <file>
```

A backup holds the documents, conversations, settings of each collection, and your question sets. It is encrypted, and it is read back and checked before the command says it is done. The app can stay open.

- **Keep the password safe.** Without it, nobody can open the backup, and it cannot be reset.
- **Keep a copy on another disk.** A backup on the same Mac is lost with it.
- **Deleted documents stay in older backups.** Delete those files too if a document must be gone everywhere.
- **Restoring replaces the library.** The old one is kept in a folder next to it, which the command names. Nothing changes if the backup is damaged or the password is wrong.
- **Your own folders are not changed.** If files are missing from a followed folder, following is switched off for it, because it would remove the restored documents again.
- After restoring, the search index is rebuilt in the background. Until then, answers can miss documents.

## If something goes wrong

| What you see | What to do |
|---|---|
| A service is not running | `./rag start` starts only what is missing. Settings in the app shows each service. |
| A model is missing | `./scripts/install-tools.sh` downloads only what is missing. Cascade-3 is not included: LocalRag uses the copy that is already on this Mac. |
| Documents wait for disk space or memory | Imports pause below 2 GB of free disk space or when macOS is very short of memory. They continue by themselves. |
| The Keychain cannot be used | Unlock it in Keychain Access. On a Mac without one, start with `Rag__KeyStore=file`. |
| Anything else | `./rag report` lists failures with reasons. Logs are in the library's `logs` folder and contain no document text. |

**Timings for other tools:** set `Rag__OtlpEndpoint=http://127.0.0.1:4318` before `./rag start` to send step times and failure counts to an OpenTelemetry collector on this Mac. Other addresses are refused.

## Measure quality on your own documents

```bash
./rag eval draft -n 60        # the local model drafts questions from your library
./rag eval review             # approve, correct, or delete each one
./rag eval run --judge        # scores search and answers; without --judge, some answers are not graded
./rag eval search             # compares search methods and passage sizes
./rag eval embedders          # compares embedding models listed in the settings
./rag eval check-judge        # tests whether the local judge notices wrong numbers
```

Aim for at least 50 approved questions. Drafts can be vague or wrong, so check each one. The screen shows only totals and question numbers, which are safe to share. Questions and answers stay in the library's `eval` folder.

## Tools and why they were chosen

Everything runs on your Mac and is free to use. Versions are fixed, and downloads are verified with a checksum or a lock file. "Measured" means it was compared on this project's made-up test documents. Licenses and sources are in [dependencies](docs/dependencies.md).

How a document becomes an answer:

![Flow: a document is read, split, and indexed into your library. A question is answered by searching, reranking, calculating if needed, writing the answer, and checking it.](docs/images/flow.svg)

1. **Read:** the parser turns a file into text with headings, tables, and page numbers.
2. **Split and index:** .NET cuts the text into passages of about 500 tokens. The embedding model turns each into numbers that represent its meaning.
3. **Search:** Qdrant finds passages by meaning and by exact words. The reranker puts the best ones first.
4. **Answer:** the language model writes an answer from those passages only. Questions about spreadsheets also get a calculation from DuckDB.
5. **Check:** .NET compares citations and numbers with the sources, and the language model checks each statement.

The details and settings of each step are in [RAG strategy](docs/rag-strategy.md).

### AI models

| Model | Used for | Why this one |
|---|---|---|
| **NVIDIA Nemotron-Labs Cascade-3 30B-A3B** (4-bit, 18 GB) | Writing answers, completing follow-up questions, writing spreadsheet queries, checking statements | Already on this Mac for other programs, and only one model of its size fits in 24 GB. LocalRag uses the same server on port 8795, started by `~/.local/bin/cascade-server` (or `CHAT_SERVER`). The server keeps the model name `glimmer`, so the setting `ChatModel` did not change. It always thinks first, and it takes one request at a time; only about 3B of its 30B parameters work on each word, so it writes about 3 times faster than Glimmer did. It asks for no key, so other programs on this Mac can use the model, but not read your questions. It replaced Muse Glimmer 1.5 30B on 2026-12-27, which had replaced Qwen3.5-9B on 2026-12-20. |
| **BGE-M3** (Q8, 0.6 GB) | Finding passages by meaning | Measured against two Qwen3 embedding models: neither was better, and both were slower. |
| **bge-reranker-v2-m3** (Q8, 0.6 GB) | Reordering the passages found, and leaving out irrelevant ones | Replaced Qwen3-Reranker-0.6B on 2026-12-20, when the Qwen models were removed. Measured before that: better on simple lookups, but the model got all the evidence it needed less often. |
| **Docling layout and table models** | Finding headings, columns, and tables on a PDF page | Come with Docling and run without a network. |
| **PP-OCRv6** (small, ONNX) | Reading text in scans and images | Small enough for the processor. The ONNX files hold only data, while the alternative format can run code when loaded. |

### Services and storage

| Tool | Used for | Why this one |
|---|---|---|
| **llama.cpp** (build 13023) | Runs BGE-M3 and the reranker on the processor, which leaves graphics memory to the answering model | The answering model runs on its own, newer build. One program for answering, embedding, and reranking. Ollama's documentation showed no way to rerank. |
| **Qdrant** 1.20.3 | Search index | Searches by meaning and by words in one request, and applies collection, type, tag, and date limits inside the search. Runs directly on the Mac, so it needs no virtual machine. |
| **SQLite** | Documents, passages, conversations, and the import queue | One file and no server. It is the master copy: the search index can always be rebuilt from it. |
| **DuckDB** 2.0.1 | Totals, averages, and counts over spreadsheets | Language models add up unreliably and see only some rows. DuckDB calculates from every row, in memory, with no access to files or the network. |

### Application (.NET 11)

| Tool | Used for | Why this one |
|---|---|---|
| **.NET 11 and C#** | Everything except reading files and OCR | A requirement of this project. Supported until November 2028. |
| **ASP.NET Core and Blazor** | API and web interface | Both run in one process, and the interface is written in C# with very little JavaScript. |
| **Entity Framework Core** | Access to SQLite | Keeps database changes versioned, so an update converts an existing library. |
| **Microsoft.Extensions.AI** with the OpenAI client | Calls to the local models | A common interface, so a model or its server can be replaced in the settings. It only contacts local services. |
| **Qdrant.Client** | Calls to Qdrant | The official client. |
| **NJsonSchema** | Checking parser results | A harmful document could take over the parser, so its output is validated before use. |
| **OpenTelemetry** | Optional step times for a collector on this Mac | The usual standard, so any monitoring tool can read them. Off unless you set an address. |
| **DuckDB.NET** | Calls to DuckDB | Includes DuckDB itself, so there is nothing more to install. |
| **System.CommandLine** | The `./rag` commands | Microsoft's own library for options and help texts. |
| **Microsoft.AspNetCore.OpenApi** | Description of the API | Lets other programs on the Mac discover and use it. |

Word search (BM25), splitting into passages, citation checks, and reading plain text, JSON, XML, and source code are the project's own code. Each is small and easy to test, and needs no further dependency.

### Document parser (Python, isolated)

| Tool | Used for | Why this one |
|---|---|---|
| **Docling** 2.156 | PDF, Word, PowerPoint, HTML, EPUB, email, Markdown, images | Keeps headings, tables, reading order, and page numbers, which citations need. One library covers most formats. |
| **RapidOCR** with **ONNX Runtime** | Running the OCR model | Works offline on the processor. It runs only on pages that have no text of their own. |
| **PDFium** (pypdfium2) | Checking which PDF pages are scans, and whether text was missed | Fast, and already part of Docling. |
| **openpyxl** | Excel files | Gives the exact cell values that calculations need. It never runs formulas or macros. |
| **striprtf** | RTF files | Docling would need LibreOffice, a much larger program to expose to untrusted files. RTF headings are lost. |
| **olefile** | Recognizing Outlook messages, old Office files, and password protection | Looks inside the file instead of trusting its name. |
| **PyTorch** (processor version) | Runs Docling's models | Required by Docling. The processor version keeps the image smaller. |

### Isolation, setup, and tests

| Tool | Used for | Why this one |
|---|---|---|
| **Colima**, **Lima**, and the **Docker CLI** | The virtual machine and container that the parser runs in | Documents can carry attacks. The parser has no network, a read-only disk, and a memory limit. Colima needs no paid license or password, and stops when idle to free about 4 GB. |
| **macOS sandbox** (`sandbox-exec`) | Blocking network traffic of every service | Already part of macOS. Even a faulty component cannot send data to another computer. |
| **macOS Keychain** | The keys between the services | Already part of macOS, and encrypted on disk. |
| **uv** | Pinning Python and its packages | Installs exactly the versions in the lock file. |
| **xUnit** and **ASP.NET Core's test host** | Automated .NET tests | They run the real application without a browser. |
| **Testcontainers** | Tests of the search index | Uses a real, temporary Qdrant instead of an imitation. |
| **pytest** | Parser tests | The usual choice for Python. |
| **pip-audit** | Finding known vulnerabilities in the parser's packages | From the Python Packaging Authority. `dotnet` has the same check built in. |

### Not used, and why

| Tool | Why not |
|---|---|
| **Ollama** | No documented way to rerank, so a second model server would be needed. |
| **LangChain, Semantic Kernel, and similar** | Ruled out by the project's requirements, not tested. The steps here are short, and plain code is easier to check. |
| **Aspire** | Little benefit, because most parts are ordinary Mac programs. `./rag start` manages them. |
| **LibreOffice** | Would allow old Office formats, but adds a large program that opens untrusted files. |
| **Markdig and HtmlSanitizer** | Answers are turned into page elements directly, so HTML from a model or document never reaches the page. |

## Where things are

| Location | Contents |
|---|---|
| `~/LocalRag` | Files you add in the app, one folder per collection |
| `~/Library/Application Support/LocalRag` | Your library with its own copy of every document, conversations, models, tools, and logs |
| `~/LocalRag backups` | Encrypted backups, unless you choose another place |
| macOS Keychain | Three keys named "LocalRag … key" |
| `~/.localrag` | The parser's virtual machine |

To remove everything, run `./rag stop`, then delete `~/Library/Application Support/LocalRag`, `~/.localrag`, and the three keys in Keychain Access. Delete `~/LocalRag` and the backups only if you no longer need them.

**Time Machine** may copy the library, including documents you delete later. The setup asks whether to leave it out. To change that: `tmutil addexclusion` or `tmutil removeexclusion`, followed by `~/Library/"Application Support"/LocalRag`.

## Limitations

- Answers can be wrong. Open the sources before you rely on one, especially for calculated percentages.
- Questions that ask for every item in a long list can get incomplete answers.
- Old Office files, audio, HEIC photos, and attachments of emails are not read.
- It is made for one person on one Mac. It cannot be opened to a network.
- The test with 10,000 files used short, similar text files. Large PDFs were not tested at that scale, and reading 10,000 of them can take days.
- Other programs that run under your account could read the library and its keys. Keep FileVault on, because the library relies on it.

## Develop

Run these after the setup. The ports, end-to-end, and calculation checks need LocalRag to be running.

| Command | Checks |
|---|---|
| `./scripts/test.sh` | All automated tests |
| `./scripts/check-vulnerabilities.sh` | Every package against public lists of known vulnerabilities. Needs the internet. |
| `./scripts/check-ports.sh` | Services refuse requests without the key, and nothing is open to other computers |
| `./scripts/check-parser.sh` | Parser results are the same as the saved ones |
| `./scripts/check-end-to-end.sh` | The running app with its real models, including hidden instructions, deletion, and network access. First create the sample files (below). |
| `python3 tests/check-calculations.py` | Answers about made-up spreadsheets, compared with exact results |
| `python3 tests/check-injection.py` | Whether documents can give the model orders. Run it after changing the instructions or the answering model. |
| `python3 tests/check-dates.py` | Whether the current version wins when documents contradict each other, and whether unrelated documents stay out |

`./scripts/test.sh` needs no models. The same tests and the vulnerability check are set up to run on GitHub after each push.

To create the sample files:

```bash
source scripts/env.sh
uv run --no-project --python 3.13 --with reportlab --with python-pptx --with openpyxl --with pillow tests/samples/generate_formats.py tests/samples/out
```

Background: [design](docs/design.md), [RAG strategy](docs/rag-strategy.md), the [security review](docs/security-review.md), and [dependencies](docs/dependencies.md).

## License

[MIT](LICENSE). The tools and models that the setup downloads have their own licenses, listed in [dependencies](docs/dependencies.md).
