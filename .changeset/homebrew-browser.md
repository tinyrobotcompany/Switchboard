---
"switchboard": patch
---
Fix the Homebrew start opening a page that never loads your sessions. `switchboard` opened the default browser, and Safari blocks Switchboard's sign-in cookie on `http://127.0.0.1`, so every request was refused. It now opens Google Chrome when it's installed, as the source start already did. Without Chrome, it says Chrome is needed. If a browser still blocks the cookie, the page now says "Sign-in blocked" instead of staying empty, and tells you to restart Switchboard with Chrome installed.
