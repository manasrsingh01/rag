# Dependencies and models

Checked on 2026-12-12 against NuGet, PyPI, GitHub, Homebrew, Hugging Face, and the .NET release index.

**Pinning rule:** third-party releases must be at least 7 days old when pinned, unless they fix a security issue. Versions marked † were newer than that on the check date. If they are still too new when Phase 1 starts, use the previous stable release.

"Active" means there was a release within the past 12 months. Only .NET has a published support end date here.

## Installed in Phase 1

Pinned in `scripts/install-tools.sh`, `Directory.Packages.props`, and `parser/uv.lock`. These replace the proposed versions below where they differ.

| Item | Installed | Released | Note |
|---|---|---|---|
| .NET SDK | 11.0.101 | 2026-12-08 | As proposed |
| llama.cpp | build 13023 | 2026-12-05 | Release 1.1.1 has no macOS download, so this is the official build from the next day |
| Qdrant | 1.20.3 | 2026-12-01 | As proposed |
| Colima, with [Lima](https://github.com/lima-vm/lima) (Apache-2.0) | 0.10.3, 2.3.0 | 2026-06-04, 2026-11-06 | Colima needs Lima |
| Docker CLI | 29.10.1 | 2026-11-30 | Docker publishes no checksum, so ours was recorded at first download |
| uv | 0.13.13 | 2026-12-04 | 7-day rule |
| Qdrant.Client | 1.20.0 | 2026-10-22 | 7-day rule |
| docling | 2.156.0 | Before 2026-12-05 | 7-day rule, which also covers all 111 locked Python packages |
| Microsoft.Extensions.Hosting, Options.DataAnnotations, EntityFrameworkCore.Design | 11.0.1 | 2026-12-08 | Added; MIT |

## Added in Phases 3 and 5

| Item | Version | Use |
|---|---|---|
| bge-reranker-v2-m3, Q8 | Listed under Models | Reorders search results. Always running. |
| Microsoft.AspNetCore.OpenApi | 11.0.1 | Describes the REST API |
| Microsoft.AspNetCore.Mvc.Testing | 11.0.1 | Tests only |

Markdig and HtmlSanitizer, proposed for Phase 5, are not used. The app turns a small, fixed subset of Markdown into page elements itself, so no HTML from a model or document reaches the page.

Homebrew is no longer needed. Http.Resilience is not used yet.

## Added in Phase 4

| Item | Version | License | Use |
|---|---|---|---|
| DuckDB.NET.Data.Full, with DuckDB | 1.5.6.1 | MIT | Calculations over spreadsheets |
| RapidOCR | 3.10.0 | Apache-2.0 | Text recognition in scans and images |
| ONNX Runtime (Python) | 1.32.0 | MIT | Runs the OCR models |
| PP-OCRv6 small, detection and recognition, ONNX | Checksums in `parser/Dockerfile` | Apache-2.0, according to the [detection](https://huggingface.co/PaddlePaddle/PP-OCRv6_small_det) and [recognition](https://huggingface.co/PaddlePaddle/PP-OCRv6_small_rec) model cards | OCR. RapidOCR also downloads a small PP-OCR v2.0 model that detects upside-down lines. Its license was not checked separately. |
| openpyxl | 3.1.5 | MIT | Excel files |
| olefile | 0.47 | BSD | Recognizing Outlook messages and old Office files |
| striprtf | 0.0.35 | BSD-3-Clause | RTF files |

TreeSitter.DotNet, proposed for Phase 4, is not used. Source code is split at blank lines and definitions by the project's own code.

**Check on 2026-12-13:** all 125 .NET packages, including indirect ones, have permissive licenses: 101 MIT, 19 Apache-2.0, 4 BSD-3-Clause, and SQLite's own license file. NuGet lists no known vulnerability for any of them.

## Added in Phase 6

| Item | Version | License | Use |
|---|---|---|---|
| OpenTelemetry.Extensions.Hosting, OpenTelemetry.Exporter.OpenTelemetryProtocol | 1.21.0 | Apache-2.0 | Optional step times for a collector on this Mac |
| pip-audit | Newest before 2026-12-05 | Apache-2.0 | Development only: known vulnerabilities in Python packages |
| GitHub Actions: checkout 7.0.1, setup-dotnet 6.1.0, setup-uv 10.4.2 | Pinned by commit | MIT | Tests on GitHub |

**Check on 2026-12-13:** pip-audit found no known vulnerability in the 112 locked Python packages. Their licenses, as the packages state them, all allow commercial use: mostly MIT, BSD, and Apache-2.0, with MPL-2.0 for certifi and part of tqdm. The layout and table models now have checksums in `parser/Dockerfile`.

## Tools proposed in Phase 0

| Tool | Version | Released | License | Status | Source |
|---|---|---|---|---|---|
| .NET SDK | 11.0.101 (runtime 11.0.1) | 2026-12-08 | MIT | Supported to 2028-11-14 | [Support policy](https://dotnet.microsoft.com/platform/support-policy) |
| llama.cpp | 1.1.1 | 2026-12-04 | MIT | Active | [GitHub](https://github.com/ggml-org/llama.cpp/releases/tag/v1.1.1) |
| Qdrant | 1.20.3 | 2026-12-01 | Apache-2.0 | Active | [GitHub](https://github.com/qdrant/qdrant/releases/tag/v1.20.3) |
| Colima | 0.10.3 | 2026-06-04 | MIT | Active | [GitHub](https://github.com/abiosoft/colima/releases/tag/v0.10.3) |
| Docker CLI | 29.10.2 | Date not checked | Apache-2.0 | Current in Homebrew | [Homebrew](https://formulae.brew.sh/formula/docker) |
| uv † | 0.13.14 | 2026-12-10 | Apache-2.0 or MIT | Active | [GitHub](https://github.com/astral-sh/uv/releases/tag/0.13.14) |

## .NET packages

All are stable releases, with no deprecation or vulnerability flag on NuGet.

| Package | Version | Released | License | Phase | Source |
|---|---|---|---|---|---|
| Microsoft.Extensions.AI | 11.1.0 | 2026-12-08 | MIT | 1 | [NuGet](https://www.nuget.org/packages/Microsoft.Extensions.AI/11.1.0) |
| Microsoft.Extensions.AI.OpenAI | 11.1.0 | 2026-12-08 | MIT | 1 | [NuGet](https://www.nuget.org/packages/Microsoft.Extensions.AI.OpenAI/11.1.0) |
| Microsoft.Extensions.Http.Resilience | 11.1.0 | 2026-12-08 | MIT | 1 | [NuGet](https://www.nuget.org/packages/Microsoft.Extensions.Http.Resilience/11.1.0) |
| Microsoft.EntityFrameworkCore.Sqlite | 11.0.1 | 2026-12-08 | MIT | 1 | [NuGet](https://www.nuget.org/packages/Microsoft.EntityFrameworkCore.Sqlite/11.0.1) |
| Qdrant.Client † | 1.20.1 | 2026-12-12 | Apache-2.0 | 1 | [NuGet](https://www.nuget.org/packages/Qdrant.Client/1.20.1) |
| System.CommandLine | 3.0.1 | 2026-12-08 | MIT | 1 | [NuGet](https://www.nuget.org/packages/System.CommandLine/3.0.1) |
| NJsonSchema | 11.6.2 | 2026-11-11 | MIT | 1 | [NuGet](https://www.nuget.org/packages/NJsonSchema/11.6.2) |
| OpenTelemetry.Extensions.Hosting | 1.21.0 | 2026-11-11 | Apache-2.0 | 1 | [NuGet](https://www.nuget.org/packages/OpenTelemetry.Extensions.Hosting/1.21.0) |
| DuckDB.NET.Data.Full | 1.5.6.1 | 2026-10-15 | MIT | 4 | [NuGet](https://www.nuget.org/packages/DuckDB.NET.Data.Full/1.5.6.1) |
| TreeSitter.DotNet | 1.3.0 | 2026-01-22 | MIT | 4 | [NuGet](https://www.nuget.org/packages/TreeSitter.DotNet/1.3.0) |
| Microsoft.AspNetCore.OpenApi | 11.0.1 | 2026-12-08 | MIT | 5 | [NuGet](https://www.nuget.org/packages/Microsoft.AspNetCore.OpenApi/11.0.1) |
| Markdig | 1.6.0 | 2026-11-04 | BSD-2-Clause | 5 | [NuGet](https://www.nuget.org/packages/Markdig/1.6.0) |
| HtmlSanitizer † | 11.0.88 | 2026-12-09 | MIT | 5 | [NuGet](https://www.nuget.org/packages/HtmlSanitizer/11.0.88) |
| xunit.v3 | 4.0.4 | 2026-12-04 | Apache-2.0 | 1 | [NuGet](https://www.nuget.org/packages/xunit.v3/4.0.4) |
| Testcontainers.Qdrant | 4.17.0 | 2026-11-16 | MIT | 1 | [NuGet](https://www.nuget.org/packages/Testcontainers.Qdrant/4.17.0) |
| Microsoft.AspNetCore.Mvc.Testing | 11.0.1 | 2026-12-08 | MIT | 5 | [NuGet](https://www.nuget.org/packages/Microsoft.AspNetCore.Mvc.Testing/11.0.1) |

## Python packages (parser container only)

| Package | Version | Released | License | Phase | Source |
|---|---|---|---|---|---|
| docling † | 2.158.0 | 2026-12-10 | MIT | 1 | [PyPI](https://pypi.org/project/docling/2.158.0/) |
| jsonschema | 4.26.0 | 2026-01-07 | MIT | 1 | [PyPI](https://pypi.org/project/jsonschema/4.26.0/) |
| pydantic | 2.14.4 | 2026-11-19 | MIT | 1 | [PyPI](https://pypi.org/project/pydantic/2.14.4/) |
| rapidocr † | 3.10.1 | 2026-12-08 | Apache-2.0 | 4 | [PyPI](https://pypi.org/project/rapidocr/3.10.1/) |
| striprtf | 0.0.35 | 2026-10-24 | BSD-3-Clause | 4 | [PyPI](https://pypi.org/project/striprtf/0.0.35/) |

Docling [supports](https://github.com/docling-project/docling/blob/main/docs/usage/supported_formats.md) PDF, DOCX, PPTX, XLSX, HTML, Markdown, CSV, EPUB, EML, MSG, and images directly. RTF and legacy Office files need LibreOffice.

## Models

| Role | Model | File | License | Published | Source |
|---|---|---|---|---|---|
| **Answering** | NVIDIA Nemotron-Labs Cascade-3 30B-A3B, LayerFit-Q2_0_L (mostly IQ4_NL) | 16.0 GB | OpenMDW-1.1 | 2026-12-18 | Shared with other programs, not downloaded by LocalRag. [netprojects GGUF](https://huggingface.co/netprojects/Nemotron-Labs-Cascade-3-30B-A3B-GGUF), [original](https://huggingface.co/nvidia/Nemotron-Labs-Cascade-3-30B-A3B) |
| Answering, removed 2026-12-27 | Muse Glimmer 1.5 30B, Q4_K_XL | 15.7 GB | | | Was shared with other programs, not downloaded by LocalRag |
| Answering, removed 2026-12-20 | Qwen3.5-9B, Q4_K_M | 5.68 GB | Apache-2.0 | 2026-02-28 | [unsloth GGUF](https://huggingface.co/unsloth/Qwen3.5-9B-GGUF), [original](https://huggingface.co/Qwen/Qwen3.5-9B) |
| Answering, alternative | Gemma 4 12B QAT, Q4_0 | 6.98 GB | Apache-2.0 | 2026-06-05 | [Google GGUF](https://huggingface.co/google/gemma-4-12B-it-qat-q4_0-gguf) |
| Answering, lighter | Gemma 4 E4B QAT, Q4_0 | 5.15 GB | Apache-2.0 | 2026-05-01 | [Google GGUF](https://huggingface.co/google/gemma-4-E4B-it-qat-q4_0-gguf) |
| **Embedding, Phase 1** | BGE-M3, Q8 | 0.63 GB | MIT | 2025-10-12 | [ggml-org GGUF](https://huggingface.co/ggml-org/bge-m3-Q8_0-GGUF) |
| Embedding, compared and removed | Qwen3-Embedding-0.6B, Q8 | 0.64 GB | Apache-2.0 | 2025-06-05 | [Qwen GGUF](https://huggingface.co/Qwen/Qwen3-Embedding-0.6B-GGUF) |
| Embedding, compared and removed | Qwen3-Embedding-4B, Q4_K_M | 2.50 GB | Apache-2.0 | 2025-06-05 | [Qwen GGUF](https://huggingface.co/Qwen/Qwen3-Embedding-4B-GGUF) |
| **Reranking** | bge-reranker-v2-m3, Q8 | 0.64 GB | Apache-2.0 | 2024-09-29 | [gpustack GGUF](https://huggingface.co/gpustack/bge-reranker-v2-m3-GGUF) |
| Reranking, removed 2026-12-20 | Qwen3-Reranker-0.6B, Q8 | 0.64 GB | Apache-2.0 | 2025-10-03 | [ggml-org GGUF](https://huggingface.co/ggml-org/Qwen3-Reranker-0.6B-Q8_0-GGUF) |

- "Published" is when the GGUF repository was created.
- Phase 1 downloads only the two Phase 1 models, about 6.3 GB. Phase 3 chose Qwen3-Reranker-0.6B; bge-reranker-v2-m3 replaced it on 2026-12-20.
- SHA-256 of the former answering model: `03b74727a860a56338e042c4420bb3f04b2fec5734175f4cb9fa853daf52b7e8`. Checksums for the others are recorded at download, from the same source.
- Qwen's newest open releases that I found, such as Qwen3.8-27B and Qwen4-35B-A3B, are too large for this memory budget.

## Considered and not used

| Item | Reason |
|---|---|
| Ollama 0.40.22, OllamaSharp | Its API documentation shows no rerank endpoint. Phase 2 benchmarks its MLX engine for chat. |
| ONNX Runtime, Microsoft.ML.Tokenizers | Not needed, because llama-server handles embedding, reranking, and token counting |
| Aspire 17.0.1 | Little benefit when most components are native processes |
| JsonSchema.Net 9.7.2 | Its package license is an Open Source Maintenance Fee agreement |
| extract-msg (GPL), EbookLib (AGPL) | Docling already reads these formats |
| Docker.DotNet | Last stable release was in 2023. We call the Docker and Colima command-line tools instead. |

## Still to check

- License of the PP-OCR v2.0 line direction model

Docling's layout models are Apache-2.0 and its table models are CDLA-Permissive-2.0, according to their model cards.
