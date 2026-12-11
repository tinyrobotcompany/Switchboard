---
"switchboard": minor
---
Switchboard now runs on Linux. Each release attaches a ready-to-run package for x64 and arm64
(`switchboard-<version>-linux-x64.tar.gz`, `-linux-arm64`), with its own .NET and web page: unpack it, install tmux
3.4 or later and run `bin/switchboard`. On Linux it opens Google Chrome (`google-chrome-stable` or `google-chrome`), or
else the default browser with a warning, and its tmux hint names apt. Homebrew and an apt repository follow (ADR-0009).
The server no longer needs the system's ICU library on any platform; Mac users see no change.
