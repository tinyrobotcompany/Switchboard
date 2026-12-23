# 0016. Switchboard may read GitHub through `gh`

## Status

Accepted (on merge of the pull request that adds this record). Decided by Simon on 2026-12-22. This record
allows only one thing: reading GitHub through fixed, read-only `gh` commands. `git` commands and GitHub
writes stay disallowed until each is decided in its own record.
Partly supersedes [0010](0010-plan-reaches-github-only-through-agents.md): its rule that Switchboard never
contacts GitHub. ADR-0010's board copy and its checks still stand. Amends rule 8 of
[0004](0004-local-only-security-model.md) (no outbound calls) with a second recorded exception.

## Context

ADR-0010 kept Switchboard away from GitHub. The coding factory's board must list a repository's issues,
see which are ready, and show their pull requests and checks. Getting that through an agent's board copy
is slow and costs plan usage on every refresh.

## Decision

- **Reads only.** Switchboard's backend may run fixed `gh` commands that read issues, labels, pull requests
  and check results, with Simon's existing `gh` login. It stores no GitHub token of its own. It runs no
  `gh` command that writes, and no `git` command. Each write or `git` command is decided in its own record
  when a factory step needs it.
- **Fixed commands.** Each command is fixed in the code, with its arguments passed as a list, never as a
  shell string. Every argument that does not come from Switchboard's own code (a page, a plan or board
  file, agent output) is checked against its pattern and may never start with `-`. Every command names its
  repository with `--repo owner/name` and runs from Switchboard's state folder, outside any repository, so
  `gh` never runs `git` in a checkout or reads its config. The repository is exactly `owner/name` (never
  `HOST/owner/name`).
- **Fixed environment.** `gh` gets no host, token or repository from the shell (`GH_HOST`, `GH_TOKEN`,
  `GITHUB_TOKEN`, `GH_ENTERPRISE_TOKEN`, `GITHUB_ENTERPRISE_TOKEN` and `GH_REPO` are removed), prompts and the
  update notifier are off, and `GIT_DIR` and `GIT_CEILING_DIRECTORIES` keep `git` from finding any repository.
- **Started only by a checked request**: a POST that passed ADR-0004's checks (local address, session
  cookie, Host, and Origin, which rule 4 requires on every state-changing request), for example opening or
  refreshing the factory board. A GET never starts `gh`, and no timer does.
- **What comes back is untrusted.** Issue and PR text is written by other people. The answer is parsed
  against a schema, limited to 1 MB, masked for secrets and shown only through the safe Markdown view, as
  the board copy is (ADR-0010).
- **Limits.** A 10-second timeout per command. `Switchboard__GitHub=false` turns it off. When `gh` is
  missing, logged out, slow or refused, the board says so and offers to try again; Switchboard never
  prompts for a login.
- **Merging stays with Simon.**

## Alternatives considered

- **Keep ADR-0010 (agents only):** safe, but every view of the factory board needs an agent to refresh
  it. Rejected by Simon.
- **Switchboard's own read-only GitHub token:** a second secret to store and rotate (SEC-04). Rejected.

## Consequences

- Positive: the factory board shows live issues and pull requests without spending plan usage.
- Negative: Simon's `gh` login can write (`repo`, `workflow`, `admin:org`, ADR-0010), so "read-only" is a
  property of the fixed command list, not of the token. A bug in that list or its argument checks would act
  with full rights. The mitigation: the ADR-0004 checks, the fixed read commands, the argument patterns, and
  a guard test that the list never holds `gh api` or any command that takes a method or path.
- `PlanIsolationTests` stays as it is: Plan code still starts no process and opens no connection. The
  commands live in the factory's own namespaces (`*.Factory`), with their own guard test.

## Validation

- A table-driven test covers every command: arguments are passed as a list, it only reads, and a value
  outside its pattern (or starting with `-`) is refused before any process starts; each names `--repo` and
  runs from the state folder with the fixed environment.
- A request without a valid session cookie or Origin, or any GET, never starts a `gh` process.
- An oversized, malformed or HTML-bearing answer is refused or shown as text; a timeout or a missing
  `gh` shows a message, not an error page.

## Review trigger

The first factory step that needs a GitHub write or a `git` command.
