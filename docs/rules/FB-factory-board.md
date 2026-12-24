# FB: the factory board (CF-2)

Simon opens a **Factory** tab, picks one of the repositories he works in, and sees its open GitHub issues as work: which are ready for an agent,
which are in progress, blocked, waiting for his decision or not ready, and why. Read live from GitHub through `gh`
(ADR-0016). Read only: nothing is started or written.

It works for any GitHub repository Simon's `gh` login can read. It shows a repository's issues, not a GitHub Project board.

**Checkpoint (2 minutes):** open Factory. The repositories of your plans and agents are listed; click one (Switchboard
itself is a good first try). Its open issues appear grouped by status, each with its reason in words and a link to
GitHub. Refresh shows a change made on GitHub. "Other repository…" shows any other one.

## The screen

- FB1 Switchboard has three tabs: Sessions, Plan and **Factory**, in that order. Factory's shortcut is ⌃3 on a Mac and
  Ctrl+Shift+3 on Linux, matched by key position (`Digit3`) like the others and shown on the tab.
- FB27 **Other repository…** opens a field (`owner/name`) with **Show issues**; Enter shows them too. A repository shown
  this way is remembered (FB2) but not added to the list.
- FB28 No repository known: the list says "No repository yet: start a plan or an agent in one, or choose Other
  repository…", and the field is open.
- FB29 When the list of repositories cannot be read, it says "Switchboard could not read its repositories." with
  **Read them again**, and never "No repository yet". A refused name (FB19) that did not come from the field is shown
  in the board's failure line with **Try again**, like any other failure (FB8). A name refused from the field leaves the
  screen as it was (the board shown before, or the choose prompt) and shows its message beside the field only.
- FB32 Starting a read never loses the keyboard place: the control pressed keeps focus while the read runs, marked
  unavailable (`aria-disabled`) rather than `disabled`, and pressing it again starts nothing. **Try again** goes away
  while the read runs, so it hands focus to **Refresh** first. **Read them again** goes away once the list is read, so
  it hands focus to **Other repository…** first (to the field when that is open).
- FB2 The tab first lists the **repositories Switchboard knows**: the repository folder of each plan (`plan.json`
  `repository.path`; archived plans not included) and of each agent session (its repository, else its working folder).
  Each is shown as `owner/name` with what uses it: "1 agent" or "2 agents", then "plan a" or "plans a, b", joined by " · ". Repositories with an agent
  running come first, then the rest; alphabetical within each. Clicking one shows its issues. The one shown last is
  remembered in this browser and shown again when the tab first opens; opening the tab again later keeps the board on
  screen and reads no issues. It reads the list of repositories again (that starts no process, FB26); when that read
  fails, a list of one or more repositories already shown stays; with none shown, it is a failure (FB29).
- FB33 Before sign-in, the tab says only "Sign in to Switchboard to see the factory board.": no list, field, board or
  button, and no read can start. Signing out forgets what was shown: after signing in again the tab starts as it does
  the first time (FB2). A read still running at sign-out changes nothing when it ends, and is not remembered.
- FB34 An answer the page cannot use as a board (no `items` list, no `counts`, a `readAt` that is not a time, an item
  without its number, title, status, reason or link, a parent without its number) is a failure with "GitHub's answer could
  not be read. Try again.", never a broken page. Every field the page shows is checked for the type it is shown as
  (priority and parent title text or none, truncated true or false), not only the ones it needs; the repository must
  pass FB19, each status must be one of the five (FB4), and all five counts must be numbers. The page builds each issue
  link itself from the repository and the number (FB5) and ignores any `url` in the answer.
  An entry of the repository list without its name or uses is left out.
- FB26 A folder's GitHub repository is read from the `url` of `[remote "origin"]` in its Git config file (the main
  repository's `.git/config` for a worktree), by reading the file, never by running `git`. Recognised forms:
  `https://github.com/o/n`, `git@github.com:o/n` and `ssh://git@github.com/o/n`, each with or without `.git` or a final
  `/`, owner and name compared without letter case. A folder with no origin, another host, a name outside FB19, a
  config file over 64 KiB or one that cannot be read is not listed. The same repository from several folders is listed
  once. Read by `GET /api/factory/repositories`, which starts no process.
- FB3 Above the list, one line counts each status, for example "3 ready · 2 in progress · 5 blocked · 1 needs your
  decision · 4 not ready", and says when it was read ("Read at 14:05", local 24-hour time).
- FB4 Issues are grouped by status in this order: **Ready**, **In progress**, **Needs your decision**, **Blocked**,
  **Not ready**. An empty group is not shown. Within a group: priority P0, P1, P2, then none; then lowest number first.
- FB5 Each issue shows its number, title, priority (when it has one), its status reason in words (FB11 to FB15) and a
  link "Open #N on GitHub" that opens the issue in a new tab (`rel="noopener noreferrer"`). The priority is a label
  `P0`, `P1` or `P2`, else `Priority: **Pn**` in the body. The link is always built as
  `https://github.com/<repo>/issues/<N>`, never taken from GitHub's answer.
- FB6 Epics (label `epic`) are not work items: they are not counted or grouped. An issue whose body names a parent
  ("Parent issue: … #165") shows the parent's number and title ("Part of #165 Plan: from idea …").

- FB7 **Refresh** reads the board again. While a read runs, the repository buttons, Show issues and Refresh are unavailable (FB32) and the board says
  "Reading issues from GitHub…"; Enter in the field starts nothing either, so only one read runs at a time.
- FB8 States, each in words: no repository chosen yet ("Choose a repository to see its open issues"); reading; no open issues ("tinyrobotcompany/Switchboard has no open issues"); failure (FB21), with **Try again**.
- FB9 Keyboard: every control is reachable by Tab with a visible focus; the
  status groups are headings, the counts line is announced politely when it changes (`aria-live="polite"`).
- FB10 All text from GitHub (titles, labels) is shown as plain text, never as HTML. Issue bodies are read only to
  work out the status; they are never shown or stored.

## Status, worked out from the issue (one source: `statusOf`)

- FB11 **In progress**: an open pull request in the repository closes the issue (GitHub's closing references, counted
  only when the reference is to this repository, owner and name compared without letter case). The reason names it:
  "PR #230 is open" (or "PR #230 is a draft").
- FB12 **Needs your decision**: the issue has the label `type:decision`. Reason: "A decision for you".
- FB13 **Blocked**: the issue's `## Dependencies` section names a number of the same repository (`#N`,
  `owner/name#N`, `PR #N`, or an `/issues/N` or `/pull/N` URL) that is still open. GitHub numbers issues and pull
  requests from one sequence, so whatever the form, the number is checked against both open lists, and named
  "PR #N" when it is an open pull request. Reason: "Blocked by #168, #170, PR #231" (open ones only: issues, then
  pull requests). A dependency in another repository counts as unknown: "Depends on another repository; check it
  on GitHub", and the issue is Blocked.
- FB14 **Not ready**: the issue has no `## Acceptance criteria` section with at least one checklist item
  (`- [ ]` or `- [x]`). Reason: "No acceptance criteria".
- FB15 **Ready**: none of the above. Reason: "Ready for an agent".
- FB16 The first rule that applies wins, in the order FB11, FB12, FB13, FB14, FB15. Section headings match whatever
  their letter case and level (`##` to `####`); a section ends at the next heading, and a `#` line inside a fenced code block (three backticks or `~~~`) is never a heading, neither the start nor the end of a section. A dependency is open when it is in the board's open-issue or open-PR list.
- FB17 When either list is full (200 open issues or 200 open pull requests), the board says "Showing the first 200
  open issues and pull requests". When either list is full, a dependency in neither list counts as unknown, never as
  closed: the issue is Blocked with "Depends on #9, which is not in the first 200 open issues or pull requests; check it on GitHub". An issue never blocks itself.

## Reading GitHub (ADR-0016)

- FB18 The board is read by `POST /api/factory/board` with `{ "repo": "owner/name" }`, so ADR-0004's session cookie,
  Host **and Origin** checks all apply. A request that fails them never starts a process.
- FB19 The repository must match `^[A-Za-z0-9][A-Za-z0-9-]{0,38}/[A-Za-z0-9_.][A-Za-z0-9_.-]{0,99}$`, may not be `.`
  or `..` as its name, and is checked before any process starts; a value outside it gets 400 "Name the repository as
  owner/name". The field shows that message beside it.
- FB20 Exactly two commands, fixed in the code, each with its arguments as a list:
  `gh issue list --repo <repo> --state open --limit 200 --json number,title,labels,body,url` and
  `gh pr list --repo <repo> --state open --limit 200 --json number,isDraft,closingIssuesReferences,url`.
  Nothing else: no `gh api`, alias or extension. They run in Switchboard's state folder (never a repository), with
  `GH_PROMPT_DISABLED=1`, `GH_NO_UPDATE_NOTIFIER=1`, `GH_PAGER=` and `NO_COLOR=1`, and `gh` found the way tmux is.
- FB21 Failures each get their own message and never an error page or stack trace:
  - `gh` not found: "Switchboard needs the GitHub CLI (gh). Install it, then try again."
  - not logged in: "Log in to GitHub first: run gh auth login in a terminal, then try again."
  - repository not found or no access: "GitHub found no repository owner/name that you can read."
  - no answer within 10 seconds (the process is ended): "GitHub did not answer in time. Try again."
  - more than 1 MiB of output, output that is not the expected JSON, or any other failure: "GitHub's answer could not
    be read. Try again." The page shows that same sentence when the server's answer has no message.
- FB22 `Switchboard__GitHub__Enabled=false` (setting `Switchboard:GitHub:Enabled`) turns the board off: the tab says "Reading GitHub is turned off in Switchboard's
  settings." and no process starts.
- FB23 Before anything is sent to the page, titles go through the same secret mask as every other page
  (`Sessions.SecretMask`: tokens, keys, passwords and the rest it knows), which shows "[hidden]" instead.
- FB24 The two commands run at the same time; one failing fails the read (FB21), and both are ended at the timeout.
  Error output past 64 KiB is read and dropped, so a failure with a lot of it is still that failure, never a timeout.
  Two reads at once (two tabs) each run their own commands; neither waits for the other.
- FB25 The code lives in `*.Factory` namespaces only. `PlanIsolationTests` stays unchanged; a factory guard test shows
  that only the two FB20 commands can be started, and only from the board endpoint and the run start (FR3).
- FB30 The `gh` login can write, so every command is a `list` of `issue` or `pr` that names its repository once with
  `--repo`; none is `gh api` or takes a method, input, field, host or web flag. A guard test checks every command.
- FB31 `gh` gets an allow-list of Switchboard's environment (`PATH`, `HOME`, `USER`, `LOGNAME`, `TMPDIR`, `LANG`,
  `LC_ALL`, and for the Linux keyring and config `XDG_CONFIG_HOME`, `XDG_RUNTIME_DIR`, `DBUS_SESSION_BUS_ADDRESS`) plus
  the fixed values; nothing else from the shell reaches it: no host, token, repository, config
  folder, proxy or debug setting. So it uses Simon's own `gh` login on github.com. `GIT_DIR` points to a folder
  that does not exist and `GIT_CEILING_DIRECTORIES` stops at the state folder's parent, so `git` finds no repository
  even when the state folder sits inside one.

## Out of scope

Starting agents (CF-3, #227), writing to GitHub, check results, running `git`, a timer refresh, more than one
repository on screen at a time, GitHub Project boards, remotes other than `origin`, Git's `insteadOf` and `include`.
