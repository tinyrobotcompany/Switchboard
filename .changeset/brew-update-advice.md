---
"switchboard": patch
---
The update notice and the README now say `brew update && brew upgrade switchboard`. Homebrew refreshes its taps by itself only once a day, so `brew upgrade switchboard` alone could say it was already up to date when a newer release was out. The sign-in cookie check also no longer accepts a cached answer.
