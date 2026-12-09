---
"switchboard": patch
---
An outdated tmux no longer stops Switchboard from updating. Running `switchboard` now installs the new release even while agents run and tmux has an update: Homebrew upgrades tmux too, and your agents keep running. Should a future tmux ever fail to reach your running agents, `switchboard` says so and how to recover. If you are on 0.26.0 or 0.27.x and see "Not updating: it would also upgrade tmux", run `brew upgrade tmux` once, then `switchboard`.
