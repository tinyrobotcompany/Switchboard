---
"switchboard": minor
---
Each release now attaches Debian packages for Ubuntu 24.04+ and Debian 13+ (`switchboard_<version>_amd64.deb`,
`_arm64.deb`). `sudo apt install ./switchboard_<version>_amd64.deb` installs Switchboard under `/usr/lib/switchboard`,
with tmux 3.4 or later, and puts `switchboard` on the path. Every package is installed, started and removed in clean
Ubuntu and Debian containers, on amd64 and arm64, before it is published. A signed apt repository follows (ADR-0009).
