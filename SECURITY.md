# Security policy

## Report a problem

**Please don't open a public issue for a security problem.** Use [Report a vulnerability](https://github.com/manasrsingh01/rag/security/advisories/new) instead. Only you and the maintainer can see the report.

Helpful to include:

- what an attacker could do, and what they need to be able to do it
- the steps to reproduce it, with a made-up example file if one is needed
- the commit you tested, and your macOS version

Never attach private documents, keys from `./rag key`, or backups.

This project is maintained by one person in their spare time, so there is no guaranteed response time and no bounty. Please allow time for a fix before you publish details.

## Supported versions

Only the latest commit on `main` gets fixes.

## What counts

LocalRag treats every document as untrusted and is meant to keep everything on your Mac. Reports like these are especially useful:

- document content, questions, or keys leaving the machine or ending up in logs
- a document that escapes the isolated parser, or reads or writes files it shouldn't
- a website or another device reaching LocalRag's pages, API, or services
- getting past the key or the browser sign-in
- a document that makes an answer load something from the internet or run code
- deleted documents that can still be found, apart from in older backups

**Already known, or out of scope:**

- someone who already controls your macOS account, or has your unlocked Mac
- text in a document that only makes an answer wrong
- a vulnerable package version without a way to exploit it here; a normal issue is fine for that

The [security review](docs/security-review.md) lists the protections and the remaining risks.
