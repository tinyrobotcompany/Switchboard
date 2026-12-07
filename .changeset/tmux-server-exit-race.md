---
"switchboard": patch
---
The terminal list no longer fails at the moment the last agent ends. tmux shuts its server down then, and a request made at that instant got "server exited unexpectedly", which Switchboard reported as an error instead of an empty list.
