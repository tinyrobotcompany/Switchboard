---
"switchboard": minor
---
You can drag images, from Photos, Finder or elsewhere, onto an agent's terminal, as in a native terminal. Switchboard keeps a private copy for a day in `~/.switchboard/drops` and pastes its path, so Claude Code attaches it as an image. PNG, JPEG, GIF and WebP images up to 20 MB are accepted; anything else is refused with a message in the terminal's header.
