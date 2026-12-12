# Phase 3 results

Date: 2026-12-12. **All measurements use made-up documents** (127 files, with 100 similar-looking ones mixed in). Scores on real documents will differ.

## Result

Search now combines meaning and exact words, then a small model reorders the results. On questions that were not used for tuning, search improved clearly on one set and slightly on the other. The share of correct answers stayed about the same. **The first word now takes about twice as long and misses the 4-second target.**

| Final check, run once | 35 mixed questions: before | After | 14 complex questions: before | After |
|---|---|---|---|---|
| Correct, as graded | 33 | 33 | 11 | 12 |
| nDCG@10 | 0.867 | 0.988 | 0.862 | 0.894 |
| All evidence given to the model | 93.1% | 100% | 75.0% | 83.3% |
| Wrongly refused | 1 of 29 | 0 of 29 | 1 of 12 | 1 of 12 |
| Unanswerable questions refused | 6 of 6 | 6 of 6 | 2 of 2 | 2 of 2 |
| Citation precision | 98.2% | 98.9% | 92.4% | 93.2% |
| First token, median | 0.97 s | 1.88 s | 1.26 s | 2.14 s |
| First token, p95 (target: under 4 s) | 2.97 s | **5.56 s** | 3.99 s | **5.99 s** |
| Search with reranking, median and p95 (target: p95 under 1 s) | | 0.41 s, 0.70 s | | 0.57 s, 0.87 s |

"Before" is the Phase 2 version. The app was open during the "after" run, so its times may be too high. One complex search took 2.9 s.

**What was still wrong**

- Two of the 35 were graded wrong. One (t10) is correct in my reading: the grader failed the right answer, as it also did before. The other (t25) said lost laptop files "may not be recoverable" where the document is definite.
- Two of the 14 complex questions failed, before and after. Both ask for every production line that meets a condition, then for more facts about each. The search did not find all the passages.

## Decisions

| Question | Answer |
|---|---|
| Add keyword search? | **Yes, together with reranking.** On its own it made the main set worse (nDCG 0.920 to 0.854). |
| Which reranker? | **Qwen3-Reranker-0.6B.** BGE was better on simple lookups (0.989 against 0.909), but more questions lost evidence with it. |
| Change the passage size? | **No, keep 500 tokens.** 250, 350, 500, and 800 made no real difference. |
| How many passages for the model? | **Up to 12.** With 8, 7 of 93 tuning questions failed; with 12, 4 failed. |
| Split complex questions into parts? | **Built, measured, and removed.** It was no better, took about 3 times longer to the first word, and got the hardest question wrong. |
| Loosen the instructions? | **No.** The model began to answer without evidence. |

Tuning results at 500 tokens, from embeddings only to the chosen method:

| Set | nDCG@10 | All evidence given to the model |
|---|---|---|
| Main, 48 questions | 0.920 to 0.952 | 97.9% to 100% |
| Held back in Phase 2, 14 questions | 0.769 to 0.938 | 71.4% to 100% |
| Simple lookups, 100 questions | 0.893 to 0.909 | 100% with the chosen method |

## Also built

- `./rag reindex` rebuilds the index from saved text and switches over only when it is complete. 127 documents took 45 seconds, and no files were read again.
- `./rag eval search` repeats these comparisons on your own questions.

## Known limitations

- **The counts of failed tuning questions above are too low.** Those runs did not grade yes/no and comparison questions. A later graded run found one more real mistake: asked which of two supply agreements renews by itself, the model named the wrong one. The final check did grade these questions.
- **Questions about "every" or "all" items can be refused or incomplete,** because the model sees at most 12 passages.
- **A refusal is sometimes followed by the model's reasoning.** This happened once in the final check.
- The reranker uses about 1.1 GB of memory all the time.
- The sets are small: one question moves the complex score by 7 points. The same model writes and grades answers, so its grades are less certain than the exact fact checks.
- These final sets have now been seen. A later change needs new questions for a fair check.

## Faster first word

Giving the model fewer passages should shorten the wait but, in tuning, caused more wrong answers. I kept 12 because you asked for results first. Phase 6 covers performance.
