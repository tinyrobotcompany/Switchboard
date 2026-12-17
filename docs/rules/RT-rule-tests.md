# RT: every rule has a test (Simon, 2026-12-17)

Simon: "I want it fast but I always say no shortcuts. I want both in place": a review of the rules and tests before any
code, and a hook that refuses a commit when a rule has no test.

## Rules

- RT1 Every rule declared in `docs/rules/*.md` appears as a whole word in at least one test file; otherwise the check
  fails and names the rules file, the line and the ID.
- RT2 A test file is a source file (`.cs`, `.ts`, `.tsx`, `.js`, `.mjs`, `.sh`) under a `__tests__/` folder or a
  `*.Tests/` folder, or named `*.test.<one of those>`. A mention anywhere else (rules files, docs, production code, build
  output, binaries) never counts, and such files are never read.
- RT3 A whole word only: an ID is not found inside a longer word (`<ID>0`, `x<ID>`, `<ID>a`, `<ID>_`).
- RT4 A rules file is named `<CODE>-<topic>.md` with CODE 2 to 4 capital letters, directly in `docs/rules/`. Every
  other file under `docs/rules/`, at any depth and whatever its extension or case (`.MD`, `.txt`, a subfolder), fails
  with "the name is not <CODE>-<topic>.md", except `docs/rules/README.md`, which declares no rules.
- RT5 Every whole word in a rules file made of the file's CODE and digits (`RT7`) is a rule, wherever it stands: a list
  item, backticks, a heading, a table, a quote or a code fence. No Markdown shape can hide a rule (design after review
  round 2, Simon 2026-12-17). A rule's number has 1 to 3 digits; more fails. A line starting `- <letters><digits> ` whose
  letters are not the file's CODE fails, as a mistyped rule.
- RT6 An ID starts at most one `- <ID> ` line in its file (mentions elsewhere are fine), and a CODE belongs to one file
  only.
- RT7 `node .github/scripts/check-rule-tests.mjs` checks the current folder, exits 1 on any problem and 0 otherwise.
  `scripts/test.sh` runs it as its own line, unconditionally, under `set -e`, so the pre-commit hook (staged snapshot)
  and CI both fail on it. No rules files at all is a pass.
- RT8 The failure lists every problem at once, never only the first.
- RT9 The way of working is written down in `docs/rules/README.md`: rules first, shown to Simon; then the tests; then a
  review of the rules and tests (`/code-review medium`) before any production code; then the code.
- RT16 The scan skips, at any depth outside `docs/rules/`, `.git`, `.artifacts`, `.worktrees`, `node_modules`, `bin`,
  `obj`, `.next`, `out` and `TestResults`: no snapshot, fixture, package or build output is ever read. Inside
  `docs/rules/` nothing is skipped: every entry there is a rules file, README.md, or a problem (a folder of any name,
  a link, or something that is not a file).
- RT18 Never silently pass: a rules file in which no word is a rule fails with "declares no rules"; the untested message
  names the first line where the ID appears.
- RT19 The command line always runs the check: it is a thin file that imports the check and runs it, with no condition
  that could make it exit 0 without checking (a link, another letter case or another path to it).
- RT17 Codes starting with `Z` are reserved for the check's own test fixtures: a rules file with such a code fails, so
  fixture text can never count as a test of a real rule.

## Boundaries (checklist a–f)

- RT10 (a) It only reads files inside the folder it checks; it never writes anything there or anywhere else.
- RT11 (b) Names with spaces, dots or a leading dash are read as names. A link, to a file or to a folder, is never
  followed: a linked rules file or test file fails with "is a link"; a linked folder is not entered and fails the same
  way, so a link loop or a link outside the repository is never read.
- RT12 (c) A rules file or test file over 1 MiB fails with its name instead of being read.
- RT13 (d) IDs are case-sensitive; paths are built with `path.join`, the same on Mac and Linux.
- RT14 (e) A file or folder that cannot be read fails with its name; the check never passes on an error.
- RT15 (f) It keeps no state: two runs at once give the same answer and write nothing.
