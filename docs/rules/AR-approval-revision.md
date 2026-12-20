# AR — Approval after comments (PS6, APB7, APB10, PIX-09)

- AR1 Only an approval wait may carry an optional integer `approvalRevision` from zero through the current
  plan revision. The planner sets it to the revision that opens the wait and preserves it when recording
  comments. A new review starts a new wait. Without the field only the current revision qualifies.
- AR2 Both validators accept approve, requestChanges and comment for the same plan and waiting approval
  from the opening revision through the current revision inclusive. Earlier and future replies fail.
  All target, part and question checks still apply. Other replies require the exact current revision.
- AR3 After checking the submitted revision and before writing, Switchboard uses the opening revision in
  the approval reply and decision filename, including the done folder check. Two callers on different
  revisions of that wait can create only one decision. Refusal writes nothing and sends no notice.

- AR4 A pending decision blocks another decision for its approval at any supported revision, including
  ten or more ASCII digits. Return the pending 409 without a notice or changing any file.
- AR5 The domain rejects an opening revision on other waits or outside the valid range even if called
  without schema validation. An invalid opening revision cannot change the reply filename.

Existing reply limits, safe names, exclusive creation and cleanup apply on macOS and Linux. The writer
owns the opening revision just as it owns output recordings. A wait with changed outputs must never
reuse it. The writer tests live with PS6 in custom-skills.
