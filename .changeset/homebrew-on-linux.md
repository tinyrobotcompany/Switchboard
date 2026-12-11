---
"switchboard": minor
---
Switchboard installs with Homebrew on Linux, as on the Mac: `brew install tinyrobotcompany/tap/switchboard`, then
`switchboard`, which installs tmux with it and each new release when it starts. x64 Linux is fully supported by
Homebrew; on arm64 Linux, a Tier 2 Homebrew platform, Homebrew itself may fail to install tmux. Each release now
installs its recipe with Homebrew on Linux, tests it and starts it before the tap is updated.
