# Phase 0: Design

Status: approved. Later changes are listed in the [Phase 1](phase-1-report.md) and [Phase 2](phase-2-report.md) reports.

Related files: [dependencies and models](dependencies.md), [parser contract](../contracts/parsed-document.schema.json).

Numbers marked *(est.)* are estimates. Nothing has been benchmarked yet.

## 1. Confirmed inputs

| Input | Value |
|---|---|
| Machine | Apple M5 Pro, 15 CPU cores, 16 GPU cores, 24 GB RAM, about 860 GB free disk, macOS 26.7.3 |
| Disk encryption | FileVault is on |
| Other use | Normal work runs alongside the platform |
| Corpus | 10,000 files / 20 GB, growing weekly, under 10% scanned, English |
| Users | One, with a path to several |
| Containers | Colima |
| Already installed | Git only. .NET, Colima, the Docker CLI, uv, llama.cpp, and Qdrant are all missing. |

The original spec assumed 32 GB of RAM. This design is sized for 24 GB.

## 2. Architecture

```mermaid
flowchart LR
  Browser --> Host
  CLI --> DB
  CLI --> Retrieval
  subgraph mac[Native macOS processes, loopback only]
    Host[Host: API + Blazor UI]
    Worker[Worker: jobs, chunking, indexing]
    Retrieval[Shared application services]
    LLM[llama-server: chat, embedding, reranking]
    Qdrant[(Qdrant: dense + sparse vectors)]
    DB[(SQLite: metadata, jobs, chat)]
    Files[(File store)]
  end
  subgraph vm[Colima VM, runs only during ingestion]
    Parser[Python parser, network none]
  end
  Host --> Retrieval
  Worker --> Retrieval
  Retrieval --> LLM
  Retrieval --> Qdrant
  Retrieval --> DB
  Worker --> Files
  Worker <-->|job folder| Parser
```

| Process | Address | Notes |
|---|---|---|
| Host | 127.0.0.1:5210 | API and Blazor in one process. Port 5000 is already used by macOS Control Center. |
| Worker | none | Runs jobs and controls the Colima VM |
| llama-server, one per model | 127.0.0.1:8081 and 8082 | Offline flag, API key. Router mode was dropped in Phase 2 because its inner servers ignore the key. |
| Qdrant | 127.0.0.1:6333 and 6334 | API key on, telemetry off. Its default bind address is 0.0.0.0, so we override it. |
| Parser | none | Reached only through the job folder |

### Ingestion flow
1. Copy the file into the file store while hashing it. If the hash is known, add only a new source record.
2. Create a job: `parse -> chunk -> embed -> index -> activate`. Each completed stage is saved, so a crash resumes at the last stage.
3. Parse in the container, or directly in .NET for plain text, JSON, XML, and source code.
4. Validate the parser output against the contract before using it.
5. Write the new vectors, switch the document to the new generation in SQLite, then delete the old vectors.

### Query flow
1. Rewrite the question using chat history (follow-up questions only).
2. Run dense and sparse search in Qdrant with collection and access filters applied inside the query, then fuse the rankings.
3. Rerank the top 30, remove duplicates, and expand the best chunks to their parent sections.
4. Build a context of at most 4,000 tokens with source labels, and stream the answer.
5. Check that each cited label was retrieved, and that quoted text and numbers appear in the cited source. Flag anything that fails.

## 3. Key decisions

| # | Decision | Why | Cost |
|---|---|---|---|
| D1 | **One llama.cpp server for chat, embedding, and reranking**, instead of Ollama | llama.cpp documents a rerank endpoint; Ollama's API documentation does not. One runtime is simpler than two. | Gives up Ollama's MLX engine. Phase 2 benchmarks it, and we switch chat to it only if it is clearly faster. |
| D2 | **Run Qdrant natively**, not in Colima | The VM can then stop when there is nothing to parse, which frees about 4 GB *(est.)* | We manage a downloaded binary. Tests still use the container image. |
| D3 | **Host the API and UI in one process** | Less memory and one security boundary. `Api` and `Web` remain separate projects. | They cannot be deployed separately without a small change |
| D4 | **Create sparse vectors in our own BM25 encoder in .NET**, with Qdrant applying IDF | Small, testable, and needs no extra model. I could not confirm that self-hosted Qdrant creates them itself. | We maintain tokenizing and stemming rules |
| D5 | **Count tokens through llama-server** | Always matches the model, so no C# tokenizer is needed | A local call per batch |
| D6 | **SQLite is the source of truth**; Qdrant can always be rebuilt | The two stores cannot share a transaction | A reconciliation job compares them at startup |
| D7 | **No Aspire**. `rag start` supervises the processes. | Most components are native processes and one on-demand VM | We write a small supervisor |
| D8 | **RTF uses a small text-only parser** | Docling needs LibreOffice for RTF, which adds a large attack surface | RTF headings are lost. LibreOffice stays in the optional legacy-format plugin. |
| D9 | **Turn off the answering model's thinking mode** | Thinking delays the first visible answer token | Phase 2 tests whether it improves hard questions |

D1, D2, and D7 choose between options the spec left open. D8 limits a format Docling supports.

## 4. Memory plan (24 GB)

| Component | Memory *(est.)* |
|---|---|
| macOS and your apps | 9-10 GB |
| Answering model (5.7 GB file) plus 16K context | 7 GB |
| Embedding model | 0.9 GB |
| Reranker | 0.9 GB |
| Qdrant | 0.8 GB |
| Host and Worker | 0.6 GB |
| **Total while chatting** | **about 19-20 GB** |
| Colima VM, during ingestion only | 4 GB |
| **Total while chatting and ingesting** | **about 23-24 GB** |

Chatting during ingestion is the tight case. Controls:
- Parse one file at a time.
- Under memory pressure, finish the current file, then pause parsing until it clears.
- Unload the answering model when idle. llama-server has an idle-sleep option; Phase 1 must confirm that it frees the memory.
- Run the first bulk import overnight.

**Vector storage:** 300,000 chunks *(est.)* at 1,024 dimensions need about 1.2 GB on disk. Keeping an 8-bit copy in RAM takes about 0.3 GB.

## 5. Data model (SQLite)

| Table | Purpose and key fields |
|---|---|
| `collections` | Name, settings, owner |
| `principals`, `collection_access` | Who can read what. One row today; supports several users later. |
| `documents` | Content hash (unique), detected type, title, dates, active generation |
| `sources` | Path or upload, modified time, document, collection. Identical files share one document. |
| `tags`, `document_tags` | User-assigned tags |
| `generations` | One processing run of a document: parser, chunker, and embedder versions, and state |
| `sections` | Parent text, heading path, page/slide/sheet |
| `chunks` | Section, order, text, text hash, token count, location |
| `index_versions` | Qdrant collection, embedder, dimensions, active flag |
| `jobs`, `job_events` | Stage, attempts, lease expiry, progress, error |
| `conversations`, `messages` | Chat history |
| `citations` | Message, chunk, label, and check result |
| `feedback` | Rating and note per message |
| `eval_sets`, `eval_questions`, `eval_runs`, `eval_results` | Evaluation data and scores |

Rules:
- **Vector IDs** are derived from the index version, generation, and chunk order, so retries never create duplicates.
- **Qdrant payloads** hold IDs and filter fields only, never document text.
- **Shared files:** a vector lists every collection its document belongs to. Deleting one source removes only that collection; deleting the last source deletes the document.
- **Changing the embedder** builds a new Qdrant collection, then switches the active flag in SQLite.
- **Stale hits** from inactive generations are dropped as a consistency check. This is separate from access control, which is always applied inside the search.
- **Citations** use pages for PDF, slides for PPTX, and sheets for XLSX. DOCX, HTML, EPUB, and Markdown have no fixed pages, so they cite the section heading.

## 6. Parser contract and isolation

The [JSON Schema](../contracts/parsed-document.schema.json) defines the output. Job folder layout:

```
jobs/<job-id>/input.bin       file copy, with no original name or path
jobs/<job-id>/manifest.json   job ID, hash, expected type, limits
jobs/<job-id>/result.json     written as result.tmp, then renamed
```

- .NET writes the manifest last, so its presence means the job is ready. Both sides poll, because Colima does not pass file-change events into the VM by default.
- **Colima mounts the whole home folder as writable by default.** We use a separate Colima profile that mounts only the job folder.
- The container has no network, a non-root user, a read-only filesystem, and no capabilities. Starting limits are 3.5 GB of memory, 4 CPUs, and 10 minutes per file.
- Each file is parsed in a fresh child process, and only one job is in the folder at a time. The container restarts after 200 files or any crash.
- A file that fails three times is quarantined with its error.

## 7. Threat model

**Protecting:** document text, embeddings (treated as sensitive as the text), chat history, and the Mac itself.

**Trust boundaries:** file to parser, parser output to .NET, retrieved text to model, model output to browser, and browser to API.

**Out of scope:** an attacker who already controls your macOS account, and physical access to an unlocked Mac.

| OWASP LLM 2026 | Threat here | Controls |
|---|---|---|
| LLM01 Prompt Injection | A document contains instructions for the model | Retrieved text is labeled as data. The model has no tools with side effects, so a successful injection can distort an answer but not act. |
| LLM02 Sensitive Information Disclosure | Text leaks through logs, backups, or telemetry | No content in logs, telemetry off, loopback only, tested hard deletion |
| LLM03 Excessive Agency | The model triggers actions | No write tools. Spreadsheet queries are read-only with external access disabled. |
| LLM04 Supply Chain | A malicious package or model | Lock files, checksums, GGUF or safetensors only, vulnerability scans, and a 7-day wait on new third-party releases |
| LLM05 Data and Model Poisoning | Planted documents skew answers | Visible sources, conflicts shown with dates, deletion by collection |
| LLM06 Unbounded Consumption | Huge files or prompts exhaust the Mac | Limits on size, expansion ratio, time, tokens, and queue length |
| LLM07 Misinformation | Confident but unsupported answers | Citation checks, calibrated refusal, evaluation |
| LLM08 Hidden Context Exposure | The system prompt or hidden context leaks | No secrets in prompts. The debug view is available only to the owner. |
| LLM09 Vector and Embedding Weaknesses | Search crosses access boundaries | Filters inside the search, Qdrant API key, no text in payloads |
| LLM10 Improper Output Handling | An answer runs script or loads a remote image | Raw HTML disabled, sanitizer, strict content security policy, no external resources |

Application controls follow OWASP ASVS 5.0, with Level 2 as the target. The result is in the [security review](security-review.md):
- Loopback binding only, with Host and Origin checks, CSRF protection, and no CORS.
- A random access token is created at setup and stored in the macOS Keychain. This stops other accounts on the Mac from using the API.
- File handling defends against path traversal, symlink escape, zip bombs, and XML external entities.

**Backups:** application data lives in `~/Library/Application Support/LocalRag`. Time Machine can copy it to another disk, so setup will ask whether to exclude it. Deleted documents remain in older backups until those expire.

## 8. Repository layout

```
local-rag/
  contracts/          JSON Schema and shared sample files
  docs/               design, decisions, operations
  src/
    Domain/           entities and rules
    Application/      ingestion, retrieval, generation, interfaces
    Infrastructure/   SQLite, Qdrant, llama-server, file store, Colima
    Api/              endpoints and the host process
    Web/              Blazor components, hosted by Api
    Worker/
    Cli/
  parser/             Python project and Dockerfile
  tests/              unit, integration, contract, end-to-end
  eval/               questions and baseline results
  models/manifest.json  model sources and checksums (model files are not committed)
```

## 9. Risks

| Risk | Why it matters | Response |
|---|---|---|
| **The first import may take days** | 10,000 files at 20 pages each is 200,000 pages. At 1 page per second that is about 55 hours. Both figures are guesses. | Time 100 of your files in Phase 1. If too slow, test a lighter path for simple digital PDFs, then native GPU parsing. |
| **First token within 4 s may be missed** | A 4,000-token prompt must be processed at over 1,300 tokens/s to leave 1 s for retrieval | Measure in Phase 1. Reduce the context or use a smaller model. |
| **Retrieval within 1 s may be missed** | Reranking 30 chunks means processing about 15,000 tokens | Measure in Phase 3. Rerank fewer or shorter passages. |
| Memory pressure while chatting and ingesting | The estimate reaches the 24 GB limit | Controls in section 4 |
| Smaller models follow citation rules less reliably | Directly affects trust in answers | Citation checks, and a model comparison in Phase 2 |
| Third-party conversion of the default answering model | Qwen publishes the original, but I found no official GGUF of it | Pin the checksum, or choose Google's official Gemma 4 GGUF |
| .NET 11 is one month old | Early compatibility issues | Every proposed package declares a target that .NET 11 can use, but none has been tested here. Fall back to .NET 10 if one fails. |

## 10. Phase 1 scope and exit criteria

Scope: PDF, DOCX, and Markdown; isolated parser; dense search; cited answers; CLI only.

Phase 1 is complete when:
- `rag ingest <folder>` processes a 100-file sample, resumes after a forced stop, and reports each failure.
- `rag ask "<question>"` streams an answer whose citations all point to retrieved passages.
- Re-importing creates no duplicates, and deletion leaves nothing in SQLite, Qdrant, or the file store.
- A corrupt file, a zip bomb, and a hung parse each fail safely without stopping the batch.
- The parser container is shown to have no network, and the platform works with the Mac offline.
- Parsing speed, first-token time, and peak memory are measured and reported.
