---
"switchboard": minor
---
Switchboard has a Plan tab beside Sessions. It lists every plan with its repository, a bar of its workflow steps with the current one marked, and the approval or answers it waits for; a plan whose file can no longer be read says so. Both tabs show how many items need you, so a waiting plan or agent is seen from either one. A form starts a plan from an idea, a folder (with your recent projects offered, and Tab completing the folder as in New agent) or a new repository's name, and the planner. Sessions stays the default tab, and its terminals keep their size while Plan is shown. The tab needs the plan endpoints (`GET` and `POST /api/plans`), which come in a later release; until then it says the plans cannot be read.
