---
"switchboard": patch
---
Adds sanitised Claude Code session fixtures (a main session, a sub-agent and every hook event from one purpose-made run) for building Switchboard's log readers test-first. A new `sanitise-fixtures.mjs` turns captured logs into committable fixtures: home paths, e-mail addresses and account ids are removed, and long internal content is elided. A privacy test fails the build if any fixture contains personal paths, handles, e-mail addresses or identifiers.
