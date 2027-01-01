# Design

How LocalRag is built and why. How it finds text and answers questions is in [RAG strategy](rag-strategy.md). Tool and model versions are in [dependencies](dependencies.md), and test results against OWASP ASVS in the [security review](security-review.md).

## Goals

One user, one Mac (built for Apple Silicon with 24 GB), and about 10,000 files or 20 GB of mostly English documents. No document, question, or answer leaves the Mac.

## Architecture

```mermaid
flowchart LR
  Browser --> Web
  CLI
  subgraph mac[macOS processes, this Mac only]
    Web[API and web app]
    Worker[Worker: import and folder watching]
    Core[Shared application code]
    Chat[Answering model server]
    Models[llama-server: embedding and reranking]
    Qdrant[(Qdrant: search index)]
    DB[(SQLite: documents, jobs, chat)]
    Files[(File store)]
  end
  subgraph vm[Colima VM, stops when idle]
    Parser[Python parser, no network]
  end
  Web --> Core
  CLI --> Core
  Worker --> Core
  Core --> Chat
  Core --> Models
  Core --> Qdrant
  Core --> DB
  Core --> Files
  Worker <-->|job folder| Parser
```

| Process | Address | Notes |
|---|---|---|
| API and web app | 127.0.0.1:5210 | One process. Port 5000 is taken by macOS. |
| Worker | none | Runs imports, watches folders, starts and stops the parser |
| Answering model | 127.0.0.1:8795 | Shared with other programs on the Mac. Needs no key. |
| Embedding and reranking | 127.0.0.1:8082 and 8085 | One llama-server per model, each with a key. They run on the processor, to leave graphics memory to the answering model. |
| Qdrant | 127.0.0.1:6333 and 6334 | Key required, telemetry off |
| Parser | none | Reached only through the job folder |

`./rag start` starts and supervises the processes.

## Key decisions

| Decision | Why | Cost |
|---|---|---|
| llama.cpp instead of Ollama | It documents a rerank endpoint, and one runtime is simpler than two | Gives up Ollama's MLX engine, which was never compared |
| One server per model | llama-server's combined mode started inner servers that accepted requests without the key | More processes |
| Qdrant runs on the Mac, not in the VM | The VM can stop when nothing needs parsing, which frees its memory | A downloaded binary to manage |
| SQLite is the master copy | The index can always be rebuilt from it | The two stores cannot share a transaction, so they are reconciled at start |
| Own BM25 encoder in .NET | Small, testable, and needs no model | Word splitting and stemming rules to maintain |
| API and web app in one process | Less memory and one security boundary | They cannot be deployed separately |
| No Aspire, LangChain, or similar | The steps are short, and most parts are ordinary Mac programs | A small supervisor of our own |
| RTF has its own text-only reader | Docling needs LibreOffice for RTF, a large program to expose to untrusted files | RTF headings are lost |

## Import

1. The file is copied into the file store under its checksum. A known file only gets a new source record.
2. A job runs `parse → chunk → index → activate`. Each finished stage is saved, so work resumes where it stopped.
3. Plain text, JSON, XML, and source code are read in .NET. Everything else goes to the parser.
4. Parser results are checked against the [schema](../contracts/parsed-document.schema.json) before use.
5. Activation switches the document to the new version, then deletes the old vectors.

A job that fails for a temporary reason is tried 3 times, then quarantined. Imports wait, without using up attempts, when a service is down or disk space or memory is short.

## Data

SQLite holds:

| Tables | Contents |
|---|---|
| `Collections`, `Documents`, `Sources`, `SourceTags`, `IgnoredFiles` | Files, where they came from, and their tags |
| `Generations`, `Sections`, `Chunks`, `IndexVersions` | Processed text and the index built from it |
| `Jobs`, `JobEvents` | Import progress and errors |
| `Conversations`, `Messages`, `MessageSources` | Chat history, feedback, and the passages behind each answer |

- Identical files share one document. Deleting the last source deletes the document.
- Vector IDs come from the generation and position, so a retry creates no duplicates.
- Qdrant holds IDs and filter fields, never document text. Keyword weights can still reveal words, so treat the index as sensitive.
- A rebuilt index replaces the old one only when it is complete.

## Parser isolation

A harmful document could take over the parser, so it is contained:

- It runs in a container in its own virtual machine, which sees only the job folder.
- No network, a non-root user, a read-only file system, no capabilities, and 3.5 GB of memory.
- Each file is parsed in a fresh child process, one at a time. The container restarts after 200 files.
- Limits: 500 MB per file, 5,000 pages, and one hour. Archives that expand too much are refused.
- Its output is treated as untrusted.

Job folder: `jobs/<id>/input.bin` and `manifest.json`, without the original name or path. The parser writes `result.json`.

## Threat model

**Protected:** document text, embeddings, chat history, and the Mac itself.

**Out of scope:** someone who already controls your macOS account, and physical access to an unlocked Mac.

| OWASP LLM risk | Controls |
|---|---|
| Prompt injection | Document text is marked as untrusted data. The model has no tools that change anything, so an injection can distort an answer but not act. |
| Sensitive information disclosure | No content in logs or telemetry, services listen only on this Mac, and deletion covers files, index, and answers |
| Excessive agency | Spreadsheet queries are a single read-only `SELECT`, without file or network access |
| Supply chain | Lock files, checksums, model formats that hold only data, vulnerability checks, and a 7-day wait on new releases |
| Data poisoning | Sources are shown with every answer |
| Unbounded consumption | Limits on size, expansion, pages, time, and tokens |
| Misinformation | Refusal when evidence is missing, and checks of every answer |
| Hidden context exposure | No secrets in prompts |
| Vector and embedding weaknesses | Collection filters inside the search, a Qdrant key, and no text in Qdrant |
| Improper output handling | Model and document text never become HTML. Strict content security policy and no external resources. |

Further controls:

- A macOS sandbox blocks all traffic that would leave the Mac. The virtual machine's ports are kept on this Mac, which Colima does not do by default.
- Requests with a foreign host name or from other websites are refused.
- Programs use a key kept in the Keychain. A browser signs in with a code that works once.

## Measurements

Accuracy and answer times are in the [README](../README.md#how-well-it-works), with the model they were measured with. Other results, from made-up documents on a 24 GB M5 Pro, measured on 2026-12-13:

| What | Result |
|---|---|
| Search, 95% within (target 1 s) | 1.07 s with 127 files, 1.2 s with 10,000. Both miss the target. |
| Parser peak memory | 2.9 GB for digital PDFs, 2.5 GB for a 300-page scan |
| Backup of 10,000 text files | 5 s, 30 MB |
| Index rebuild after restoring them | 13 minutes, including two interruptions |

The reranker and answering model have changed since, so search and answer times may differ now.

## Known limitations

The main ones are in the [README](../README.md#limitations). Also:

- Hidden sheets and RTF headings are not read.
- Emptying a followed folder, or disconnecting its disk, removes nothing from the library. This protects against accidents.
- Removing a document keeps the file in its folder. **Check folder** does not import it again.
- Deleting a document erases answers that used it. Questions and conversation titles stay until you delete the conversation.
- Qdrant may keep the bytes of deleted vectors on disk until it compacts its storage.
- Another program with a web server on this Mac could receive the sign-in cookie if you visit it in the same browser, because browsers share cookies between ports.

## Not tested or not built

- **Not tested:** real documents, 10,000 large PDFs, a full disk, very low memory, a restore on another Mac, Chrome, Firefox, screen readers, and an independent security review.
- **Not built:** old Office files, audio, moving to PostgreSQL, encryption inside the app (FileVault protects the library), and model-based evaluation on GitHub.
