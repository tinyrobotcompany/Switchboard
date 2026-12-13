---
"switchboard": minor
---
File paths an agent prints in a terminal can now be clicked to open the file at that line in your editor. Choose VS Code, Cursor, Zed or IntelliJ IDEA under "Open file paths in" in a terminal's Appearance panel; the choice applies to every terminal and is kept in this browser. Absolute paths, `~/` paths and paths relative to the agent's folder work, with an optional `:line` or `:line:col`. Until you choose, file paths stay plain text. The browser asks once before it opens an editor.
