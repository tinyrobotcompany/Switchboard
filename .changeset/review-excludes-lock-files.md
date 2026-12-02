---
"switchboard": patch
---
The Codex review no longer sends generated lock files (`package-lock.json`, `packages.lock.json`, `yarn.lock`, `pnpm-lock.yaml`, `npm-shrinkwrap.json`) to the model, so a large lock file no longer blocks the review of the code around it. The posted review lists every skipped lock file with the SHA-256 of its diff. The 120,000-character limit still applies to everything else; dependency risk stays covered by the security audit and Dependabot.
