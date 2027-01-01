# Dependencies and models

Versions as pinned in the repository on 2027-01-01. The pins themselves are in [install-tools.sh](../scripts/install-tools.sh), [Directory.Packages.props](../Directory.Packages.props), [uv.lock](../parser/uv.lock), and the [parser Dockerfile](../parser/Dockerfile).

**Pinning rule:** third-party releases must be at least 7 days old when pinned, unless they fix a security issue.

## Tools

| Tool | Version | License | Note |
|---|---|---|---|
| [.NET SDK](https://dotnet.microsoft.com/platform/support-policy) | 11.0.101 | MIT | Supported to 2028-11-14 |
| [llama.cpp](https://github.com/ggml-org/llama.cpp) | build 13023 | MIT | Embedding and reranking. The answering model's server uses its own build, not installed by LocalRag. |
| [Qdrant](https://github.com/qdrant/qdrant) | 1.20.3 | Apache-2.0 | |
| [Colima](https://github.com/abiosoft/colima), with [Lima](https://github.com/lima-vm/lima) | 0.10.3, 2.3.0 | MIT, Apache-2.0 | |
| Docker CLI | 29.10.1 | Apache-2.0 | Docker publishes no checksum, so ours was recorded at first download |
| [uv](https://github.com/astral-sh/uv) | 0.13.13 | Apache-2.0 or MIT | |
| Python container image | 3.13-slim, pinned by digest | PSF | Base of the parser |

## .NET packages

| Package | Version | License |
|---|---|---|
| Microsoft.Extensions.AI, .Abstractions, .OpenAI, and .Http.Resilience | 11.1.0 | MIT |
| Microsoft.Extensions.Hosting and .Options.DataAnnotations | 11.0.1 | MIT |
| Microsoft.EntityFrameworkCore.Sqlite and .Design | 11.0.1 | MIT |
| Microsoft.AspNetCore.OpenApi | 11.0.1 | MIT |
| System.CommandLine | 3.0.1 | MIT |
| Qdrant.Client | 1.21.0 | Apache-2.0 |
| DuckDB.NET.Data.Full, with DuckDB 2.0.1 | 2.0.1 | MIT |
| NJsonSchema | 11.6.2 | MIT |
| OpenTelemetry.Extensions.Hosting and .Exporter.OpenTelemetryProtocol | 1.22.0 | Apache-2.0 |
| xunit.v3 (tests) | 4.0.4 | Apache-2.0 |
| Testcontainers.Qdrant (tests) | 4.17.0 | MIT |
| Microsoft.AspNetCore.Mvc.Testing (tests) | 11.0.1 | MIT |
| dotnet-ef (development) | 11.0.1 | MIT |

## Python packages (parser only)

| Package | Version | License | Use |
|---|---|---|---|
| docling | 2.156.0 | MIT | Reads most file types |
| torch, torchvision (processor builds) | 2.15.0, 0.29.2 | BSD-3-Clause | Runs Docling's models |
| rapidocr | 3.10.0 | Apache-2.0 | Text recognition |
| onnxruntime | 1.32.0 | MIT | Runs the OCR models |
| pypdfium2 | 5.15.2 | Apache-2.0 or BSD-3-Clause | PDF pages |
| openpyxl | 3.1.5 | MIT | Excel files |
| olefile | 0.47 | BSD | Outlook messages and old Office files |
| striprtf | 0.0.35 | BSD-3-Clause | RTF files |
| pytest (tests) | 9.2.0 | MIT | |

## Models

| Role | Model | File | License | Source |
|---|---|---|---|---|
| Answering | NVIDIA Nemotron-Labs Cascade-3 30B-A3B, LayerFit-IQ4_NL (4-bit) | 18.0 GB | OpenMDW-1.1 | Shared with other programs, not downloaded by LocalRag. [netprojects GGUF](https://huggingface.co/netprojects/Nemotron-Labs-Cascade-3-30B-A3B-GGUF), [original](https://huggingface.co/nvidia/Nemotron-Labs-Cascade-3-30B-A3B) |
| Embedding | BGE-M3, Q8 | 0.63 GB | MIT | [ggml-org GGUF](https://huggingface.co/ggml-org/bge-m3-Q8_0-GGUF) |
| Reranking | bge-reranker-v2-m3, Q8 | 0.64 GB | Apache-2.0 | [gpustack GGUF](https://huggingface.co/gpustack/bge-reranker-v2-m3-GGUF) |
| Page layout and tables | Docling models | in the parser image | Apache-2.0 (layout), CDLA-Permissive-2.0 (tables), according to their model cards | Checksums in the Dockerfile |
| OCR | PP-OCRv6 small, ONNX | in the parser image | Apache-2.0, according to the [detection](https://huggingface.co/PaddlePaddle/PP-OCRv6_small_det) and [recognition](https://huggingface.co/PaddlePaddle/PP-OCRv6_small_rec) model cards | Checksums in the Dockerfile |

The embedding and reranking models are pinned by commit and checksum. RapidOCR also downloads a small PP-OCR v2.0 model that detects upside-down lines.

Earlier answering models: Qwen3.5-9B until 2026-12-20, then Muse Glimmer 1.5 30B until 2026-12-27. The reranker was Qwen3-Reranker-0.6B until 2026-12-20.

## Checks

Tests and the vulnerability check (`scripts/check-vulnerabilities.sh`) run on GitHub after each push to `main`, on pull requests, and weekly. GitHub Actions are pinned by commit: checkout 7.0.1, setup-dotnet 6.1.0, setup-uv 10.4.2.

Licenses were last reviewed on 2026-12-13: every .NET package, including indirect ones, and every Python package then allowed commercial use (mostly MIT, BSD, and Apache-2.0, with MPL-2.0 for certifi and part of tqdm). Some versions have changed since, and were not reviewed again.

## Considered and not used

| Item | Reason |
|---|---|
| Ollama, OllamaSharp | Its API documentation showed no rerank endpoint |
| Qwen3-Embedding 0.6B and 4B | Not measurably better than BGE-M3, and slower |
| Gemma 4 answering models | Never compared |
| Markdig, HtmlSanitizer | The app turns a small part of Markdown into page elements itself |
| TreeSitter.DotNet | Source code is split by the project's own code |
| Microsoft.ML.Tokenizers | llama-server counts the tokens |
| Aspire | Little benefit when most parts are ordinary Mac programs |
| JsonSchema.Net | Its package license is an Open Source Maintenance Fee agreement |
| extract-msg (GPL), EbookLib (AGPL) | Docling already reads these formats |
| Docker.DotNet | The command-line tools are called instead |

## Still to check

- License of the PP-OCR v2.0 line direction model
