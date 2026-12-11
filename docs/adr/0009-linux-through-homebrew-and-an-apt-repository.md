# 0009. Linux through Homebrew and a signed apt repository

## Status

Accepted (Simon, 2026-12-11): Homebrew on Linux and a signed apt repository; apt updates are told, not run; the apt
repository's history is replaced at each release and keeps the 3 newest versions.

## Context

Switchboard is released for macOS only: two Mac packages and a Homebrew recipe in `tinyrobotcompany/homebrew-tap`
(ADR-0007). Simon wants Linux next, then Windows.

What already holds on Linux (source inspection and CI):

- CI builds the server and runs every backend test on `ubuntu-24.04`, with Ubuntu's own tmux (3.4).
- The server already allows for Linux: case-sensitive folder comparison (`ProjectFolder.cs`) and file permissions per
  system (`TokenFile.cs`, `UpdateCheckFile.cs`).

What does not:

- The release builds only `osx-arm64` and `osx-x64`.
- The start command (`packaging/switchboard`) is Mac-only:
  - it opens Chrome with `open -a "Google Chrome"`;
  - it updates through `brew`;
  - its tmux hint is `brew install tmux`.
- The Homebrew recipe declares `depends_on :macos`.

Agents call programs from the user's own setup (`claude`, `codex`, their shell, tmux). So Switchboard cannot run in a
sandbox that hides those programs.

## Options

| Option | User runs | Updates | Cost |
|---|---|---|---|
| A. Homebrew on Linux, same tap | `brew install tinyrobotcompany/tap/switchboard` | Automatic at start, as on the Mac | Small: Linux files in the existing recipe |
| B. `.deb`/`.rpm` attached to each release | `sudo apt install ./switchboard_X_amd64.deb` | Manual download | Medium |
| C. Signed apt repository | `sudo apt install switchboard`, then `sudo apt upgrade` | Native, through apt | High: a signing key and a hosted repository |
| D. Release archive and install script into `~/.local` | One `curl … \| sh` | Our own updater | Medium: we own install and update logic |
| E. Snap, Flatpak or AppImage | | | Rejected: their sandboxes hide the user's tmux and agent programs, and AppImage is for graphical apps |
| Do nothing: macOS only | | | Rejected: Simon wants Linux and Windows users |

## Decision

Simon chose **A and C** on 2026-12-11. C is the most native for Debian and Ubuntu users.

### Packages

- Each release builds self-contained `linux-x64` and `linux-arm64` packages on `ubuntu-24.04`. They have the same
  layout as the Mac packages (`bin/`, `libexec/`, `share/`), as `switchboard-<version>-linux-<arch>.tar.gz`.
- CI builds and checks the `linux-x64` package on every PR, as it already does for the Apple silicon one.

### A. Homebrew on Linux

- The recipe in `tinyrobotcompany/homebrew-tap` gains `on_linux` downloads for both architectures. `depends_on :macos`
  goes.
- Updates at start work as on the Mac (ADR-0004, decision of 2026-12-09).

### C. apt repository

- **Hosting:** a new public repository, `tinyrobotcompany/apt`, served free by GitHub Pages. Simon decided on
  2026-12-11 to keep package history out of Switchboard's own repository.
- **History:** each release adds about 86 MB of `.deb` files, and git keeps every file ever committed. So each
  release replaces that repository's `main` branch with one fresh commit holding only the current site (Simon,
  2026-12-11). This is a force-push by the release, with `APT_REPO_TOKEN`, to that repository and branch only.
- **Versions kept:** the 3 newest, about 260 MB (Simon, 2026-12-11). GitHub Pages limits a site to 1 GB. Every
  version stays attached to its GitHub Release.
- **Scope:** Debian and Ubuntu only (Simon, 2026-12-11), on `amd64` and `arm64`. A Fedora/RHEL dnf repository can follow
  later on the same pattern, if there is demand.
- **Package:** `switchboard_<version>_<arch>.deb`, installed under `/usr/lib/switchboard`, with `/usr/bin/switchboard`
  linking to its start command.
  - It declares `Depends: tmux (>= 3.4)`. 3.4 is the lowest tmux the tests run against.
  - So it installs on Ubuntu 24.04 and later and on Debian 13 and later. Debian 12 (tmux 3.3a) is not supported until a
    test runs against it.
- **Signing:**
  - Simon creates a dedicated key on his own machine. Its private half is the repository secret `APT_SIGNING_KEY`,
    used only by the publishing step.
  - Its public half is published in the apt repository. Users install it into `/etc/apt/keyrings/` and name it in
    `signed-by`. It is never trusted system-wide.
  - Each publication signs the index (`InRelease`, `Release.gpg`).
- **Publishing:** after the GitHub Release, the release job:
  1. adds the new `.deb` files to `tinyrobotcompany/apt`;
  2. regenerates and signs the index;
  3. pushes, with `APT_REPO_TOKEN`: contents read/write on that repository only.
- **Check before publishing:**
  - Each `.deb` is installed with `apt` in a clean `ubuntu:24.04` and `debian:13` container: the `amd64` one on
    `ubuntu-24.04`, the `arm64` one on GitHub's `ubuntu-24.04-arm` runner, free for this public repository.
  - Each container starts the server and checks `/api/health`.
  - Nothing is published if any of these fails.
- **Updates:** upgrading a system package needs `sudo`. So when an apt-installed Switchboard finds a newer release, it
  starts the installed one and tells the user (Simon, 2026-12-11):
  `Switchboard X is available: sudo apt update && sudo apt upgrade switchboard`. The page shows the same notice. The
  start never runs `sudo` and never asks for a password. A system that runs unattended upgrades also picks it up.

### Start command on Linux

- It opens Google Chrome (`google-chrome-stable` or `google-chrome`), still required by ADR-0004. Without Chrome, it
  opens the default browser with `xdg-open` and gives the same warning as on the Mac.
- It updates according to how Switchboard was installed:
  - Homebrew, on Mac or Linux: automatic;
  - apt: a notice;
  - an unpacked archive: nothing, as today.
- Its tmux hint names the system's package manager.

## Consequences

- Linux users get the same single `switchboard` command as Mac users, through Homebrew or apt.
- Each release takes a few more minutes: two more packages and two container installs per architecture.
- **New things to look after:**
  - the signing key: an expiry date, rotation, and revocation if it leaks;
  - the token `APT_REPO_TOKEN`, which may force-push to `tinyrobotcompany/apt`'s `main`;
  - `tinyrobotcompany/apt` and its GitHub Pages site.
  
  No paid service is added.
- **Risk: a leaked signing key** would let someone sign packages that apt trusts for Switchboard.
  - The secret is scoped to one step.
  - Users trust the key only for this repository (`signed-by`).
  - The key is replaced through a release that ships the new public key, and the old one is revoked.
- **Risk: the site outgrows GitHub Pages** (1 GB). With 3 versions kept and no history, it stays near 260 MB.
- **Accepted: apt users can only go back 2 versions through apt.** Older ones are on their GitHub Releases.
- **Not covered:**
  - Fedora/RHEL and other distributions;
  - Debian 12 and Ubuntu before 24.04;
  - Windows, which has no native tmux and is expected to run Switchboard inside WSL (a later decision).
- The PRD's platform line changes from macOS only to macOS, Ubuntu 24.04+ and Debian 13+.

## Implementation, in this order

1. This record and the PRD.
2. Linux packages in the release and in CI, and the Linux start command.
3. Homebrew on Linux (A).
4. The `.deb`, its container checks and the apt repository (C). Needs from Simon first:
   - the `tinyrobotcompany/apt` repository with GitHub Pages;
   - the signing key in `APT_SIGNING_KEY`;
   - the token in `APT_REPO_TOKEN`.

## Review triggers

- Requests for Fedora, RHEL or another distribution.
- A Debian 12 or older-tmux request, which needs a test against that tmux first.
- A leaked or expiring signing key.
- The Windows decision, if WSL turns out not to be enough.
