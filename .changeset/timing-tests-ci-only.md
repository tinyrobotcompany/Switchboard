---
"switchboard": patch
---
The pre-commit hook no longer fails because the machine is busy: tests that check a wall-clock limit (start-up time, freshness, keystroke speed) now run only in CI, and the hook says it skipped them. A log follower test that failed at random on a loaded Mac is fixed, and waits for something that does happen now allow 30 seconds instead of 1 to 20. Nothing changes for users of the app.
