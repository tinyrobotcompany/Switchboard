---
"switchboard": patch
---
Starting an Agent in Chief from the Factory board works as before. A run record that is empty, or is not a regular file, is now treated as unreadable without being opened, so the board and the Start button can no longer hang on it. Internally, single starts and board reads now share one start lock and one start routine, ready for batch starts.
