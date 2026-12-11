---
"switchboard": patch
---
Claude Code agents now show the right state in three cases that were wrong:
- A question Claude Code asks you (the "Ask" dialog with numbered answers) moves the agent to Needs you, "Question for you", with the question, also while you are typing an answer. It was listed as Working or Idle.
- A workflow launch prompt ("Run a dynamic workflow?") moves the agent to Needs you. Its second hint line ("ctrl+g to edit script…") hid it, so it was listed as Working.
- An agent waiting for a workflow or background shell to finish stays in Working. A notice on the right of its screen, such as "Update installed · restart to apply", hid its working line, so it was listed as Your turn.
