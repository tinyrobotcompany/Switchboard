---
"switchboard": patch
---
Test reliability only, no change for users. A session-log follower test could fail at random when the follower saw a log file in the moment between it being written and being dated in the past; the file now appears already dated. When backend tests fail, `scripts/test.sh` now reports "Backend tests or the coverage gate failed" instead of a shell error about a missing status file.
