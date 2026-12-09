---
"switchboard": patch
---
Switchboard now checks for a new release every time you run `switchboard`, then once a day while it keeps running. Before, it checked at most once a day even across restarts, so a release published after the morning's check stayed hidden until the next day. A newer release is also printed in the terminal that ran `switchboard`: "Switchboard X.Y.Z is available (you have A.B.C): brew update && brew upgrade switchboard". The notice tells you about a release; installing it is still that one command.
