# Phase 5 results: the app

Date: 2026-12-12. Built before Phase 4, as requested. Open it with `./rag open`.

## What it does

| Area | Built |
|---|---|
| Ask | Streamed answers, follow-up questions, Stop, conversation history, and feedback with a note |
| Sources | Numbered citations that open the exact passage, with a link to the file, at the right page for PDFs |
| Accuracy check | After each answer, the local model looks for every statement in the cited passages and shows the share it found |
| Lists | A pasted list of questions is answered one by one |
| Documents | Collections, drag and drop, import progress, reasons for failures, retry, search, and removal |
| File location | Each collection shows its folder. Added files are saved there under a safe name, and existing files are never overwritten. |
| Details | Passages given to the model, scores, the full prompt, and timings |
| Settings | Service status, the models in use, and index rebuild |
| REST API | Everything above, described at `/openapi/v1.json`. It needs the key in `secrets/api.key`. |

## Security

- It listens only on 127.0.0.1. There is no setting to open it to the network.
- Every page and API call needs a sign-in. `./rag open` uses a one-time code, so no password is typed.
- Requests with a foreign Host, or from other websites, are refused.
- The page cannot load anything from the internet, and text from documents or the model is never treated as HTML.
- Logs contain error codes, not questions or document text.

## Checks

| Check | Result |
|---|---|
| Automated tests | 129 .NET and 5 parser tests passed |
| `scripts/check-ports.sh`, now including the app | Passed. Calls without the key got 401 and calls from another website were refused. A wrong Host got 421. |
| Real app in Safari's engine, light and dark, wide and narrow | No page errors in the final version. Asking, follow-up, sources, Stop, feedback, adding, failing, removing, checking the folder, and deleting all worked. |

The visual check found and fixed several problems, including a blank page, a hidden tab selection, and a narrow layout that was too wide. Writing this report also uncovered that a fresh setup did not download the reranker that LocalRag now needs. The setup script is corrected, but **I have not run a complete fresh setup**.

**Not tested:** Chrome, Firefox, screen readers, the Show in Finder button, dragging real files with a mouse (files were added by script), and very large uploads.

## Added after the first release

- **Lists of questions.** One search cannot cover ten topics, so a pasted list was refused. Ten practice questions pasted together are now all answered correctly, in about 35 seconds.
- **Changing the subject in a conversation.** The step that completes follow-up questions had added unrelated or invented details to 14 of 22 new questions. It now decides first whether a question is already complete. In a repeat with 27 new questions, 6 were reworded, none with invented details. The practice sets did not get worse, and one more follow-up is answered correctly.
- **Accuracy check.** It noticed 20 of 20 answers with a changed number. On 25 practice answers it flagged both wrong ones, and also 2 of the 23 that are right by my reading. A warning means "look at the source", not "this is wrong". It takes about 2 to 6 seconds and runs after the answer, so it does not delay it.

The final check in the Phase 3 report was run before the follow-up change.

## Known limitations

- **Removing a document keeps the file in its folder.** "Check folder" would import it again. Move or delete the file too.
- **Files are stored twice:** in the visible folder and as a private copy in the library. Removing a document deletes the private copy.
- **Deleting a document erases answers that were given its text.** Your questions and the conversation titles stay until you delete the conversation.
- In a narrow window, the conversation history is hidden.
- Another program running a web server on this Mac could receive the sign-in cookie if you visit it in the same browser, because browsers share cookies between ports.

## Differences from the specification

| Item | Status |
|---|---|
| Keys in the macOS Keychain | Files that only your account can read. Planned for Phase 6. |
| Filters for file type, date, and tag | Not built. Planned with Phase 4. Collections can be filtered. |
| Backup, restore, and OpenTelemetry | Phase 6 |
| First word within 4 s (p95) | Missed: 5.6 to 6.0 s in the [Phase 3 final check](phase-3-report.md) |
