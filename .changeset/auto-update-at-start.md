---
"switchboard": minor
---
Running `switchboard` now installs new releases by itself: there is no upgrade command to type. Each time you run it, it asks GitHub for the latest release; when a newer one exists it installs it with Homebrew and starts it. Agents keep running. It starts the release you have, with a one-line message, when you're offline, when the upgrade fails, or when it would also replace tmux while agents run. A release published while Switchboard runs is announced on the page and in the terminal: stop Switchboard with Ctrl+C and run `switchboard` to install it. `SWITCHBOARD_NO_AUTO_UPDATE=1` turns automatic installation off.
