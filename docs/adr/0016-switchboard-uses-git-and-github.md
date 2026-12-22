# 0016. Switchboard may use git and GitHub

## Status

Accepted (on merge of the pull request that adds this record). Decided by Simon on 2026-12-22.
Supersedes [0010](0010-plan-reaches-github-only-through-agents.md). Amends rule 8 of
[0004](0004-local-only-security-model.md) (no outbound calls) with a second recorded exception.

## Context

ADR-0010 kept Switchboard away from GitHub: it runs no `git` or `gh` command, and agents do all GitHub
reading and writing. The coding factory needs Switchboard itself to list a repository's issues, see which
are ready, and show their branches and pull requests. Doing that through an agent's board copy is slow and
costs plan usage on every refresh.

## Decision

- **Switchboard may run `git` and `gh`**, using Simon's existing `gh` login. It stores no GitHub token of
  its own.
- **Only the backend runs them**, each as a fixed command with its arguments as a list, never as a shell
  string. Arguments that come from a page, such as an issue number or a repository, are checked against
  a fixed pattern first.
- **Only from one of three triggers:**
  - a request that passed ADR-0004's checks (local address, session token and origin);
  - Switchboard's own timer, for reads only, with no value taken from a page;
  - a step of a factory run that Simon approved (ADR-0017), for the writes that run is recorded to make.
  Every argument that does not come from Switchboard's own code (a page, a plan or board file, agent
  output) is checked against its pattern, whatever the trigger, and may never start with `-`.
- **Only factory code runs them.** The commands live in the factory's own namespaces (`*.Factory`), never
  in `*.Plans`.
- **Local `git` is read-only** (status, log, branch and worktree lists, diffs). Any local write, such as
  reset, checkout, branch or worktree removal, or clean, is a named action recorded in its rule file
  before it is built, and never touches an agent's uncommitted work.
- **Reading comes first.** Reads (issues, labels, pull requests, check results) need no further approval.
  Each write (for example a label or a comment) is a named action that Simon starts or that an approved
  factory run (ADR-0017) performs. The write is recorded in its rule file before it is built.
- **Merging stays with Simon.** Switchboard never merges, force-pushes, deletes a branch on GitHub or
  triggers a workflow run.

## Alternatives considered

- **Keep ADR-0010 (agents only):** safe, but every view of the factory board needs an agent to refresh
  it. Rejected by Simon.
- **Switchboard's own read-only GitHub token:** a second secret to store and rotate (SEC-04). Rejected.

## Consequences

- `PlanIsolationTests` stays as it is: Plan code still starts no process and opens no connection. The
  factory gets its own guard test that it runs only the fixed commands.

- Positive: the factory board shows live issues and pull requests without spending plan usage.
- Negative: a bug that let a web page drive Switchboard would now reach GitHub with Simon's `gh`
  rights. The ADR-0004 checks, fixed commands and argument patterns are the mitigation.
- The Plan PRD non-goals "Switchboard never contacts GitHub itself" and "No Git operations from the
  dashboard" no longer apply.

## Validation

- A table-driven test covers every command Switchboard can run: arguments are passed as a list, and a
  value from a page, a plan or board file, or agent output that is outside its pattern (or starts with
  `-`) is refused before any process starts.
- A request without a valid session token or origin never starts a `git` or `gh` process.

## Review trigger

Any write beyond the named actions, or a need for a token other than Simon's `gh` login.
