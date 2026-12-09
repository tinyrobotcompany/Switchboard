# 0007. Mac packages built and checked on Linux, with no Mac in the release pipeline

## Status

Accepted (on merge of the pull request that adds this record, #124).

## Context

Each release builds two Mac packages (Apple silicon and Intel) and updates the Homebrew recipe in
`tinyrobotcompany/homebrew-tap`. Until now the `Packages` job ran on a GitHub `macos-15` runner. That runner
signed the programs and installed the new recipe with Homebrew: `brew install`, `brew test`, a start and
`/api/health`, all before publishing.

On 2026-12-09 that job waited 5 minutes for a Mac runner for v0.26.0. For v0.27.0 it waited 15 minutes twice,
and was cancelled both times without running. So v0.27.0 never reached Homebrew. Simon decided that releases
must not depend on Mac runners. He rejected a Mac check after publishing as well, even one with automatic
rollback: "I don't want this mac install that just fails".

## Options

1. **Keep the Mac job.** It installs for real before publishing. Releases wait for a Mac, sometimes for an
   unbounded time. Rejected.
2. **Build on Linux, then run a Mac check after publishing that rolls the recipe back.** No wait, and a broken
   release is withdrawn automatically. It still depends on Mac runners and adds a job that can fail or hang.
   Rejected by Simon.
3. **Build and check on Linux only.** Chosen.

## Decision

- **Build:** the `Packages` job runs on `ubuntu-24.04`. The .NET 10 SDK signs Mac programs itself, on any
  system: `_EnableMacOSCodeSign` depends only on the target being `osx-*`.
- **Check before publishing:** `.github/scripts/check-mac-package.mjs` checks both packages before anything is
  published:
  - every file the recipe installs, and that the two programs are executable;
  - `VERSION`;
  - the start command parses;
  - the server is a 64-bit Mach-O for the right chip;
  - for Apple silicon, an ad-hoc signature that covers the whole program, with every page hash and the
    requirements hash recomputed and every length bounded.
  
  The generated recipe must also parse (`ruby -c`).
- **Check on every PR:** CI builds and checks the Apple silicon package (artifact `mac-package-arm64`).
- **No Mac anywhere in the pipeline:** no Mac runner, before or after publishing.

## Consequences

- A release reaches Homebrew minutes after its merge.
- **Accepted risk:** nothing installs the recipe and starts the server on a Mac before users get it. The
  following would still be published:
  - a server that passes every check above but crashes on macOS;
  - a recipe that parses but installs wrongly.
  
  This replaces the Medium finding of the Codex review of #124, decided by Simon on 2026-12-09.
- **What limits that risk:**
  - the package is built the same way as before; only the system building it changed;
  - the signature is checked as macOS checks it. Apple's `codesign --verify --strict` accepted a package built
    on Linux, which then started and answered `/api/health` on Simon's Mac (#124);
  - if Homebrew cannot install a release, `switchboard` starts the installed one (#121).
- **Recovery from a broken release:** merge a fix, which makes a new release minutes later. Alternatively,
  revert the recipe commit in `tinyrobotcompany/homebrew-tap`.

## Review triggers

- A release that fails on a Mac after passing these checks.
- GitHub Mac runners that become reliably available without queueing.
