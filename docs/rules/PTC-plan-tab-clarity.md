# PTC — Plan tab clarity

Slice 1 covers feedback 3, 5, 6, 7, 8, 9 and 11 from v0.69.0. Simon starts a new plan,
answers the base and follow-up questions and decides A1 in the browser. At each pause he can
tell what happened, who acts next and where, without checking the terminal.

## Reading the list

- PTC1 Mix starting and active plans in one list, newest start first regardless of whose turn it is.
  Use the recorded start or creation time. For a plan without either, use its first recorded history
  event as an estimate. Unknown dates come last, ties by plan ID ascending. Edits, replies and
  refreshes never promote a plan. Keep the existing archive order. This replaces waiting-first order.
- PTC2 Every valid starting card shows a moving indicator and “Starting · 40 s” with whole seconds
  elapsed from its recorded start, advancing across refreshes. Replace it with the same plan’s card
  when plan.json arrives, without duplication. Preserve the existing start expiry and failure handling.
- PTC3 A working card shows the same indicator, a prominent “Planner working” badge, the current
  step title from the plan’s workflow and when work began. If only the last write is known, label it
  “Last updated”. Use the step ID if its title is unavailable. A missing time never becomes a made-up date.
- PTC4 Give each card one current instruction. For example, “Nothing to do now. The planner is working”,
  “Your turn: answer 12 follow-up questions”, “Your turn: confirm you’re done or ask for more questions”
  or “Your turn: review the tech stack and approve it or ask for changes”. Use the same remaining
  questions as the form, including deferred ones and excluding saved replies. Use singular for one.
  Hide future approvals during questions and follow-up confirmation. Offer Review only for a supported
  review. Preserve recovery instructions for unreadable plans and unavailable planners. Finished plans
  show completion without an activity signal.
- PTC5 Words and shape distinguish working, waiting and saved replies even in a still, monochrome image.
  Use the Plan tab’s existing light and dark themes. With reduced motion, show a static activity symbol
  and the same text and time. Announce state changes without announcing each tick. Stop timers when
  activity ends or the view closes. Never show negative elapsed time.

## Sending answers and decisions

- PTC6 On a successful answer send, return to the list and focus the same card. Show the actual batch
  count and what follows, for example “Sent 21 answers. The planner is reading them. The card will
  change when there are follow-up questions or the next step starts.” Show activity and “Nothing to do
  now” only if there is no remaining action. For a partial send, show how many remain and keep Answer
  available. Name the actual choice for finishing or continuing follow-ups instead of counting it as an answer.
- PTC7 After A1 succeeds, replace the decision controls with a focused result panel at the top
  (role="status"). In order, show the decision, the submitted change request text if any, current
  delivery or activity, what happens next and one primary action, “Back to plans”. Remove both decision
  buttons. Collapse the exact review sent under “Show the stack review you approved” or “Show the stack
  review you asked to change”. Expanding it never restores the buttons.
- PTC8 Approval says “You approved the tech stack” and “The technology review is complete. Writing the PRD is the next step, but this functionality is not available yet.” A change request says “You asked for changes” and “Next: the planner revises
  the stack review. You’ll review it again.” The card echoes the decision and next step while pending.
  A comment alone leaves the decision open. Back to plans focuses that card, or the list heading if gone.
- PTC9 For answers and decisions, distinguish notified, queued, ended and unknown planners. Show activity
  while the notified planner processes the reply. For queued replies say when notification will happen.
  For ended or unknown planners keep the recovery message. If the planner exits after notification, stop activity on both the panel and card even without a new revision. Never claim a saved reply was read.
  On reload or in another tab, show only details the current records establish. If only the target is
  known, say “Decision sent” without guessing which. Never offer the same pending action again.
- PTC10 Keep the sender’s confirmation through background refresh in this view. The first refresh showing a new state replaces
  stale activity and instructions on the panel and card, even if it arrives during Send. Preserve the
  decision receipt separately. A new review can require a new decision. Never carry a receipt across
  plans or rounds, or move focus on a background refresh.

## What the planner writes in custom-skills

- PTC11 Publish a new workflow version. Every approval instruction addresses the reader, states the
  action and where it happens, and avoids third-person names. Check every consumer and matching
  Switchboard fixture. Retain prior versions. Use direct instructions on existing cards without
  rewriting any saved workflow or live plan, including game-1 and coding-factory.
- PTC12 After consuming each answer round, the planner prints one factual line with the count and next
  action, such as “Read 21 answers. Next: up to 12 follow-up questions.” Use the real limit and branch.
  When questions are complete, say the stack review comes next. Never solicit answers or approval in the terminal.
- PTC13 When consuming a valid A1 decision, record it once and publish the resulting state before
  starting further work. Approval records S5 done and stops before S6. Remove activity after acknowledgement. A change request returns S5 to
  revision without completing it. The next successful refresh reflects that transition. Print one line
  naming the next action. Preserve approval and revision checks. No new post-A1 work or plan-state format.

## Boundaries

- PTC14 Validate the current plan, round, revision and existing confirmation requirements before sending.
  A double click sends once. Keep the server’s refusal and unsent text on failure or a competing send.
  Preserve existing stale-review, disappearance and reread protections. A failed send never produces a receipt.
- PTC15 Render all supplied text literally, including markup, leading dashes, paths and control characters.
  Never interpret it as commands, options, paths or links. Keep existing limits including 4,000 characters
  per approval comment, 16 KiB per reply, 256 KiB per workflow and 1 MiB per plan or review. Keep long
  text readable without widening the page.
- PTC16 On macOS and Linux keep keyboard and pointer access. Focus the form or review heading on entry
  and the confirming button in the dialog. Trap Tab and Shift+Tab, block background interaction and allow
  Escape to cancel from anywhere inside before sending. Prevent dismissal during Send. Cancel restores
  the trigger. Keep focus visible on errors and on return to the list. The review disclosure works by
  keyboard and reports its expanded state.

## Release checkpoint

Use a fresh plan in the released app with the matching skills. Repeat Simon’s browser inputs through
both question rounds and A1. Check both decision outcomes, partial sends, planner unavailability,
refresh, keyboard focus and reduced motion. Ask Simon where he still had to guess what was happening.
Wait for his feedback before start-form work (slice 2) or review-row wording (slice 3).
