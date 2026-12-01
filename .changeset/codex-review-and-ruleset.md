---
"switchboard": patch
---
Every pull request now gets one `Codex Review` check that reviews the exact head commit, using trusted scripts and rubrics from `main`. It fails closed on a missing key, an API error, malformed output or an oversized diff. A ruleset workflow makes the five standard checks (`Branch Name`, `PR Title (Conventional Commits)`, `CI Required`, `Security Audit Required`, `Codex Review`) required on `main`, with changes only through pull requests. Action needed: add the `OPENAI_API_KEY` and `REPO_ADMIN_TOKEN` repository secrets.
