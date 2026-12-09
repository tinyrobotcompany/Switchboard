---
"switchboard": patch
---
Fix the Homebrew recipe so `brew install tinyrobotcompany/tap/switchboard` gives a working `switchboard` command. The recipe made `switchboard` a folder holding the start command, so the release's own Homebrew check stopped v0.23.0 before its packages or recipe were published. This release is the first one installable with Homebrew.
