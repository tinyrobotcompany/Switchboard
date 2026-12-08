---
"switchboard": minor
---
Switchboard can now be built as a ready-to-run package for each Mac chip (`sh scripts/package.sh`): the server with .NET built in, the web page, and a `switchboard` command that starts it and opens your default browser, with `switchboard --version`. It needs only tmux, and says so if tmux is missing. This is the first step of installing with Homebrew; releases will attach these packages next.
