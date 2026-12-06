---
"switchboard": patch
---
Text and tables in the browser terminal line up again. The terminal now waits for its monospace font before measuring characters, and draws with WebGL, which joins table and box lines itself. Browsers without WebGL keep the previous drawing.
