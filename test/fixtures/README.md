# Session fixtures

Real output from Claude Code, Codex and tmux, captured on 2026-12-01 for the SWB-030 spike (#27) and
sanitised. Parsers are tested against these files, never against live agents (PRD §6, ADR-0003).
`.github/scripts/fixtures-privacy.test.mjs` checks every file here on every commit.

## Provenance

The sessions were **purpose-made**: harmless prompts in a scratch Git project (`alpha.txt`,
`beta.txt`, branch `feature/demo-branch`). Nothing here comes from real project work.

| Fixture | Produced by | Version |
|---|---|---|
| `claude/projects/-Users-example-demo-project/<session>.jsonl` | `claude -p … --model haiku --setting-sources project` with one sub-agent call and a denied tool | Claude Code 2.1.333 |
| `claude/projects/…/<session>/subagents/agent-*.jsonl` and `.meta.json` | The same run's general-purpose sub-agent | Claude Code 2.1.333 |
| `claude/hooks/headless-2.1.333.jsonl` | The same run, with hooks passed only through `--settings` JSON (no settings file changed). Each hook ran `cat >> hooks.jsonl` | Claude Code 2.1.333 |
| `codex/sessions/2026/12/01/rollout-*.jsonl` | `codex exec -s read-only` listing the files | codex-cli 0.172.0 |
| `tmux/control-mode-3.8.txt` | `tmux -L swb-spike -C attach` on a throwaway server running `sh`. Input sent with `send-keys -H`, then `refresh-client -C 100x30` and `capture-pane -p -e` | tmux 3.8 |

The directory layout mirrors `~/.claude/projects` and `~/.codex/sessions`, so file discovery can be
tested against the same tree.

## Sanitising

`.github/scripts/sanitise-fixtures.mjs` made each JSON Lines file from the original:

```sh
node .github/scripts/sanitise-fixtures.mjs --home "$HOME" \
  --map "<scratch project>=/Users/example/demo-project" \
  --map "<capture folder>=/Users/example/capture" \
  --map "<claude project folder>=/Users/example/.claude/projects/-Users-example-demo-project" \
  --max 600 \
  --shallow attachment,api-request-shape,api-request,api-request-blob,data-flow-records,response_item/additional_tools,world_state,response_item/compaction \
  <original.jsonl> <fixture.jsonl>
```

- Home-directory paths and the matching Claude project-folder names become `/Users/example/…`. Only
  generic locations remain (`demo-project`, `capture`, `.claude`, `.codex`); the privacy test enforces this.
- E-mail addresses become `demo@example.com`. Account and organisation ids are zeroed. Account plan, credit
  and rate-limit state (`rate_limits`, `credits`, `balance`, `plan_type`, `quotaLimits`) becomes `[elided]`.
- Strings longer than 600 characters (system prompts, instructions) become `[elided N characters]`.
- Line types Switchboard ignores (`--shallow`) keep only their top-level plain fields, so the parsers
  still see every line type that occurs.

## Not covered yet

See `docs/spike/session-formats.md`, "Still unverified": interactive permission prompts and the
`Notification` hook, a Claude **workflow run**, and Codex sub-agents.

## Plan files (`plan/`)

Hand-made, not captured: Plan's file contracts (`docs/contracts/plan-state.md`, `board-copy.md`,
SWB-085) are tested against these. Paths use `/Users/example/demo-project` and owners use `example`.

| Fixture | What it shows |
|---|---|
| `workflows/standard-1.json` | A copy of `plan/workflow.json` v1 from `tinyrobotcompany/custom-skills`, as kept under `<state>/plans/_workflows/` (ADR-0014). A test checks it against `docs/plan/PRD.md` §5 word for word |
| `good/plant-care-s3/` | A new plan answering its base questions in S3 (mockup screen 2), with one answer from the Plan tab in `replies/` |
| `good/plant-care-a2/` | The same plan waiting for approval A2 of its PRD (`prd.md`, mockup screen 3), with an approval and a comment on one part in `replies/` |
| `good/switchboard-build/` | A plan in Build, with all 21 base questions answered, and its `board.json` (mockup screen 4) |
| `hostile/` | Valid files full of HTML, `javascript:` links and control characters, which every reader must show as text |
| `bad/` | One file per reason a file is refused; the test names each reason |

Secret masking is tested where it is implemented, with keys built at run time, so no file here holds
anything a secret scanner would flag.
