---
"switchboard": patch
---
Dependabot pull requests that only bump pinned GitHub Actions now pass the changeset check: every workflow step that uses an action starts with `- uses:`, and the workflow check enforces it. CI and security audit runs on `main` are no longer cancelled when the next commit lands, so every `main` commit gets a complete audit before it is released.
