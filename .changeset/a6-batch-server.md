---
"switchboard": minor
---
Approve A6 with a batch of issues: `POST /api/plans/{id}/batch` reads the board again, checks every issue is still Ready and free, and saves the batch for the batch starter, which starts them in your order, at most 2 at a time. `GET /api/plans/{id}/batches` shows how each batch goes, and the plan list sums up the newest. No setup changes are needed.
