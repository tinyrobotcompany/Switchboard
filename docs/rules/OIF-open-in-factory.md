# OIF: Open in Factory (Simon, 2026-12-25)

The first piece of the path from plan mode into the code factory. Once a plan's issues are on GitHub, its card in the
Plan tab offers **Open in Factory**, which shows that repository's factory board. Agreed with plan mode on #243
(comment 8059348621). The button reads the plan; it never writes the plan state, approves anything or starts an agent.
The words **board**, **read** and **start** mean what they mean in FB (`FB-factory-board.md`) and FR
(`FR-factory-run.md`).

## Behaviours

- OIF1 A plan's **repository name** is `plan.repository.name`, and only when it is a repository name the factory
  accepts (FB19: `owner/name`, as the board's own check says). The card's label, which can be a folder path or
  "Repository not named yet", is never used for it. A name that is not a string, is empty, is a path, or holds a
  space, a control character or a third segment is no repository name. The plan list's summary carries this name on
  its own, computed from `plan.repository.name` alone.
- OIF2 A plan card shows **Open in Factory** when, and only when, the plan can be read, it has a repository name
  (OIF1), and its step S10 has the status `done`. It stays in every later step and once every step is done. It is not
  shown when S10 has any other status or is missing, on a card whose plan file cannot be read now (even if its last
  good state had S10 done), on a starting plan, or on an archived plan.
- OIF3 Pressing it shows the Factory tab, with the Factory tab selected as if Simon had chosen it, and the board reads
  that repository (FB2): the chosen repository is that name, Refresh reads it again, and a board that reads is
  remembered as the one shown last, like any other read. The name need not be one of the known repositories; when it
  is, that repository's button shows as chosen.
- OIF4 What the read shows is the board's own: the issues, a failure in the board's words, or, when Switchboard knows
  no folder of the repository, the note that it cannot start an Agent in Chief there (FR12). A refusal of the name
  shows as the board's failure; it is never the Other repository field's refusal (FB29), and the field keeps what it
  held.
- OIF5 Focus moves to the board's heading, which then names the plan's repository ("Issues in owner/name"), once the
  Factory tab shows, so a keyboard or screen reader user lands on what opened. The heading takes focus without being
  in the tab order. No focus rule of FR15 applies, because no start can be under way (OIF6).
- OIF6 A read or a start under way on the board is never cut short, overlapped or queued behind (FB7, FR14). While the
  board reads or a start runs, every Open in Factory is unavailable, like the board's own read controls: it is
  `aria-disabled`, keeps focus when pressed, does nothing (no tab change, no read), and its description says "The
  factory board is busy. Try again when it finishes." It is available again once the read or start ends, so a start's
  outcome (FR15) is always shown on the board it was started from before another board can replace it.
  A request that still reaches the board while it is busy is dropped whole: no read and no focus move, then or later.
- OIF7 Open in Factory takes precedence over the repository remembered from last time (FB2): when it is pressed before
  the Factory tab was ever shown, only the plan's repository is read, never the remembered one first or after it.
- OIF8 Pressing it again for the same repository reads the board again (a fresh read each press, as Refresh does),
  subject to OIF6.
- OIF9 Open in Factory starts nothing and sends nothing but the board read: no plan reply, no plan state write, no
  Agent in Chief start, no approval. Ready issues still start only from their own Start Agent in Chief (FR12, FR13).
- OIF11 Each press is read at most once. A board that starts afresh (FB33, after sign-in is lost and comes back)
  never reads an earlier press, whether its tab is shown or hidden.
- OIF12 Nothing about Open in Factory outlives the board. When sign-in is lost, the board is no longer busy, so Open in
  Factory is available again and never says the board is busy. A press made while the page is not signed in reads
  nothing, then or once sign-in comes back.
- OIF10 The button is a native button named "Open in Factory", in the card's actions with the card's other buttons,
  reachable by keyboard and usable with Enter and Space. Its look follows the card's secondary buttons (Connect its
  planner); it is never styled as the card's main action.

## Boundary checklist

- Checked before any side effect: OIF1 and OIF2 decide whether the button exists; nothing is read until it is
  pressed, and only the board read follows (OIF9).
- Input that could become an option, path or control character: the name comes from a file an agent writes. Only a
  name matching FB19 is offered (OIF1), and the server checks it again on the read (FB19).
- Limits: one read at a time, and none while a start runs (OIF6).
- Mac and Linux: no keyboard shortcut is added.
- Cleanup and failure: a failed read shows the board's failure (OIF4); nothing waits behind a read (OIF6).
- Two callers at once: two presses, or a press and a Refresh, never run two reads: the first makes the board busy and
  the second does nothing (OIF6, FB7).

## Out of scope

Batch approval at A6 and starting issues from the plan (#244). The plan workflow's own wording stays with plan mode.
