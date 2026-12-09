---
"switchboard": minor
---
Switchboard now tells you when a new release is out. Once a day, an installed Switchboard asks GitHub for its latest release. When a newer one exists, the top of the page shows "Switchboard X.Y.Z is available: `brew upgrade switchboard`", with a link to the release notes. The request sends only the installed version: no sessions, transcripts or account details. Restarts don't add requests. `Switchboard__UpdateCheck=false` turns it off, and a Switchboard run from source never checks. This is the one outbound call Switchboard makes, recorded in ADR-0004.
