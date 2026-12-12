# Phase 2 results

Date: 2026-12-12. **All measurements use made-up documents.** The main set has 60 questions over 24 varied documents, with 100 similar-looking documents mixed in. A held-back set of 20 was written before any change was tried. Scores on real documents will differ.

## Decisions

| Question | Answer |
|---|---|
| Change the embedding model? | **No, keep BGE-M3.** Neither candidate was measurably better, and both were slower. |
| Let the answering model think first? | **No.** The first word took about 28 seconds instead of 1, with no clear gain on 20 questions. |
| Loosen the instructions so it refuses less? | **No.** It helped on the main set but not on the held-back set, and refusals became vague. |
| Raise the refusal limit? | **No.** Scores for answerable (0.44-0.76) and unanswerable (0.43-0.64) questions overlap, so no limit separates them. The model's own judgment refused all 18 unanswerable questions. |

## Baseline

| | Main set (60) | Held-back set (20) |
|---|---|---|
| Correct | 88.3% | 75.0% as graded; 80% after correcting one grading mistake |
| Evidence in the top 5 results | 99.0% | 78.6% |
| nDCG@10 | 0.920 | 0.769 |
| Wrongly refused | 4 of 48 | 2 of 14 |
| Wrong answers | 3 of 48 | 3 of 14 as graded; 2 after the correction |
| Unanswerable questions refused | 12 of 12 | 6 of 6 |
| Citation precision | 97.3% | 83.3% |
| First token, median and p95 | 1.2 s, 2.1 s | 1.0 s, 2.3 s |

On the held-back set, four of the five graded misses lacked the needed passage in the model's context. That is a search problem, which hybrid search and reranking in Phase 3 target. On the main set the passages were usually found, and most misses were cautious refusals or faulty reasoning about yes/no and comparison questions.

## Embedding models

48 questions, 1,400+ passages, exact search.

| Model | Recall@5 | nDCG@10 | Difference from BGE-M3 (95% range) | Passages per second |
|---|---|---|---|---|
| **BGE-M3** | 99.0% | 0.920 | | 40 |
| Qwen3-Embedding-0.6B | 97.9% | 0.890 | -0.030 (-0.074 to +0.011) | 36 |
| Qwen3-Embedding-4B | 97.9% | 0.912 | -0.008 (-0.054 to +0.037) | 5 |

The ranges include zero, so this does not prove BGE-M3 is better. It shows no reason to switch. Swap use rose by about 0.5 GB while the 4B model was tested beside the others. Repeat this on real documents.

## How far to trust the grading

- **Exact fact check:** reliable for numbers and names. It wrongly passed two answers to yes/no and comparison questions, so those are now graded by the judge.
- **Local judge:** the same model that writes the answers. It agreed with the fact check on 40 of 44 answers and failed one correct held-back answer.
- **Support check:** the first version flagged correct answers and was replaced. The new one noticed 20 of 20 answers with a changed number. Subtler errors were not tested.
- **Small sets:** one question moves the held-back score by 5 points.

## Security fix

llama-server's combined mode started inner servers that accepted requests without the key. Other programs or accounts on this Mac could have used the models, but not read documents through them. Web pages were refused, and nothing was reachable from other computers. Each model now has its own server that requires the key, and `scripts/check-ports.sh` verifies this. The Phase 1 report did not mention this gap.

## Changes from the design

- Question sets and results are private files in the library's `eval` folder, not database tables.
- Follow-up questions are rewritten into standalone ones. This works in evaluation; chat in Phase 5 will use it.
- There is no CI yet, because the project is not in Git. `./rag eval run --baseline` fails when scores drop by more than 2 points.

## Not done

- Comparing Gemma 4 answering models and Ollama's MLX engine. Both need large downloads and are better judged on real documents.
- Questions from your own documents, which need you.
