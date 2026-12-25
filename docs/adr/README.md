# Architecture decision records

Each record follows the template in the `architecture-decision-records` skill. A record is accepted
when Simon merges the pull request that adds it. Later changes supersede a record; they never rewrite it.

| ADR | Decision | Status |
|---|---|---|
| [0001](0001-local-node-application-stack.md) | Local Node.js 26 application with no framework, plain browser code, `ws` and xterm.js | Superseded by 0006 |
| [0002](0002-agent-control-through-a-switchboard-owned-tmux-server.md) | Agent control through a Switchboard-owned tmux server | Accepted |
| [0003](0003-observe-agents-through-session-logs-and-hooks.md) | Observe agents through session logs and hooks | Accepted |
| [0004](0004-local-only-security-model.md) | Local-only security model | Accepted; rule 8 amended by 0016 |
| [0005](0005-approvals-stay-in-the-real-terminal.md) | Approvals stay in the real terminal | Accepted |
| [0006](0006-dotnet-backend-and-nextjs-ui.md) | .NET 10 backend and a Next.js UI served as a static export | Accepted |
| [0007](0007-mac-packages-built-and-checked-on-linux.md) | Mac packages built and checked on Linux, with no Mac in the release pipeline | Accepted |
| [0008](0008-agent-state-read-from-its-screen.md) | What an agent is doing right now is read from its screen | Accepted |
| [0009](0009-linux-through-homebrew-and-an-apt-repository.md) | Linux through Homebrew and a signed apt repository | Accepted |
| [0010](0010-plan-reaches-github-only-through-agents.md) | Plan reaches GitHub only through agents (its "Switchboard never contacts GitHub" is replaced by 0016's read-only `gh` reads) | Accepted; partly superseded by 0016 |
| [0011](0011-plan-state-file.md) | A plan state file joins the planner and the Plan tab | Accepted; partly superseded by 0013 |
| [0012](0012-plan-workflow-definition.md) | One workflow definition, in custom-skills, as JSON | Accepted; partly superseded by 0014 |
| [0013](0013-plan-replies-are-separate-files.md) | Simon's replies are separate files, each created once | Accepted |
| [0014](0014-one-workflow-copy-per-version.md) | One copy of each workflow version, beside the plans | Accepted |
| [0015](0015-background-shells-and-individual-stop.md) | Background shells are tracked independently, with individual stop controls | Accepted |
| [0016](0016-switchboard-uses-git-and-github.md) | Switchboard may read GitHub through fixed `gh` commands | Accepted |
| [0017](0017-factory-agent-in-chief.md) | The factory starts an Agent in Chief when Simon approves an issue; Simon still approves every launch | Accepted; points 1 and 4 amended by 0018 |
| [0018](0018-batch-approval-at-a6.md) | Simon may approve a batch of ready issues at A6, which the factory starts in his order as slots free | Accepted |
