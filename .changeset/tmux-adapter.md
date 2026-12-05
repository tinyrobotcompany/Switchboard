---
"switchboard": patch
---
Add the tmux adapter that will run agents started from Switchboard on its own `tmux -L switchboard` server: start, list (also after a Switchboard restart) and stop, with finished agents kept open until stopped. Not yet reachable from the web page. Running the tests now needs tmux.
