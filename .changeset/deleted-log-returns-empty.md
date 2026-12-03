---
"switchboard": patch
---
A session log that is deleted and then recreated as an empty file now clears its old session in the backend, instead of keeping the events of the deleted log. Not yet visible to users, because the log follower is not connected to the web server (issue #35).
