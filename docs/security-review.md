# Security review

A self-review against [OWASP ASVS 5.0](https://owasp.org/www-project-application-security-verification-standard/), chapter by chapter. It is not a certification or an independent test, and not every single requirement was recorded. The threats it responds to are in the [threat model](design.md#threat-model).

**Out of scope:** someone who already controls your macOS account, and physical access to an unlocked Mac.

| ASVS chapter | Result | What is in place, or missing |
|---|---|---|
| V1 Encoding and sanitization | Met | Answers become page elements, never HTML. Database queries use parameters. Terminal output is stripped of control characters. |
| V2 Validation and business logic | Met | Limits on the length of questions, file size, pages, and expansion ratio. Parser results are checked against a schema. |
| V3 Web frontend | Met | Strict content security policy, no external resources, no framing. Requests from other websites are refused by Host, Origin, and Sec-Fetch-Site. |
| V4 API | Met | Every call to LocalRag needs a key or a session. No cross-origin access. |
| V5 File handling | Met | Files are stored under their checksum. Links, path tricks, hidden names, and archives that expand too much are refused. Only PDFs open in the browser. |
| V6 Authentication | Met, adapted | There are no passwords. A random 256-bit key is kept in the Keychain, and a code that works once, for one minute, signs a browser in. |
| V7 Sessions | Met, one limit | The session ends after 7 days without use, or with **Sign out of every browser**. A page that is already open in another tab keeps working until it is reloaded. |
| V8 Authorization | Met for one person | Collections are filters inside the search, not access rights. More users would need accounts first. |
| V9 and V10 Tokens, OAuth | Not applicable | Not used |
| V11 Cryptography | Met | AES-256-GCM for backups and cookie keys. Backup passwords go through PBKDF2 with 600,000 rounds. |
| V12 Secure communication | **Not met, on purpose** | Plain HTTP, but only inside this Mac. There is no setting to open LocalRag to a network. |
| V13 Configuration | Met | Keys are in the Keychain and not in settings or command lines. Services run in a sandbox without internet access. |
| V14 Data protection | Met, one limit | Nothing is cached by the browser. Deletion covers files, index, and answers. **Backups made before a deletion still contain the document.** |
| V15 Architecture and dependencies | Met | Locked versions with checksums. The parser is isolated in a virtual machine without network. `scripts/check-vulnerabilities.sh` checks every package. |
| V16 Logging and errors | Met | Logs hold error codes, never questions, names, or text. Refused requests are counted. |
| V17 WebRTC | Not applicable | Not used |

## Found and fixed in this review

- A browser could not be signed out, so its session stayed valid for up to 7 days.
- Wrong keys and requests from other websites were refused but not logged.
- The layout and table models of the parser had no checksum.

## Remaining risks

- **Prompt injection can still distort an answer.** The model has no tools that change anything, so it cannot do more than that. Check the sources.
- **The answering model's server asks for no key.** Other programs on this Mac can use the model, but cannot read your questions through it.
- **Keys are readable by other programs that run under your account.** The Keychain protects them on disk, not from such programs.
- **The library is protected by FileVault,** not by its own encryption. Keep FileVault on.
- **The document parser uses large libraries written in C and C++.** The isolation limits what a harmful file could do, but a flaw in the virtual machine itself could break it.
