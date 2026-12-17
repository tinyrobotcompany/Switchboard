# Rules: every behaviour is written down, then tested

Simon, 2026-12-17: "I want it fast but I always say no shortcuts." Each change states its rules here before any code,
and the pre-commit hook refuses a commit while a rule has no test.

## The way of working

1. **Rules first**, shown to Simon before anything else, in `docs/rules/<CODE>-<topic>.md`. Each rule is one list item
   that starts with its ID: the file's CODE (2 to 4 capital letters, its own) and a number, for example `- AF1 ...`.
   Include the boundary checklist: what is checked before any side effect; input that could become an option, path or
   control character; limits; Mac and Linux; cleanup and failure; two callers at once. For a dialog or form also: focus
   on every way it opens and closes, keys wherever focus is, the background unreachable, no dismissing during an action,
   and data changing underneath while it is open. A value derived from another is computed from that one source.
2. **Then the tests**: every rule gets a test whose name (or a comment beside it) names its ID. A rule that applies to
   many inputs gets one table over all of them. Run them and see each fail for the right reason.
3. **Then a review of the rules and tests** with `/code-review medium` on the uncommitted rules and tests, before any
   production code, asking for missing, ambiguous or contradictory rules and for tests a wrong implementation would pass.
   Every finding becomes a rule and a test first.
4. **Then the code**, until every test passes. Then the usual `/code-review medium` on the whole branch before the push.

## What the hook checks

`scripts/test.sh` runs `node .github/scripts/check-rule-tests.mjs` (rules RT1 to RT17 in `RT-rule-tests.md`). It fails
when a rule's ID appears in no test file, and on a badly named rules file, a malformed or repeated ID, a reused code,
a link, a file over 1 MiB or a file it cannot read. Test files are source files under `__tests__/` or a `*.Tests/`
project, or named `*.test.*`. Codes starting with `Z` are reserved for the check's own tests.
