# TT: timing tests run in CI, not in the hook (#189)

Simon, 2026-12-29: "run the timing tests only in CI". A test that checks a wall-clock limit fails on a loaded Mac
whatever the code does, and blocked four commits on 2026-12-29. Its target stays enforced, on CI's machines.

- TT1 A backend test that asserts a wall-clock limit (a `Stopwatch` or `Elapsed` time, or a percentile of such times,
  compared with a limit) carries `[Trait("Category", "Performance")]` on its method or its class. Every other
  backend test has no such trait. One table-driven check runs over every C# file under `backend/*.Tests/` (repository
  script tests), so a new timing test without the trait fails the hook. Waiting up to a limit for something to happen
  (a deadline in a helper, a `NextAsync` timeout) is not a wall-clock assertion.
- TT2 `scripts/test.sh`, when `CI` is not `true`, runs the backend tests with `--filter "Category!=Performance"` and
  prints, before the backend tests: "Backend: the timing tests (Category=Performance) are skipped here; CI runs them."
  When `CI` is `true` (GitHub Actions sets it), it runs every backend test, with no filter and no such line. The rest
  of the backend step (restore, build, coverage gate, every test project must discover tests) is the same either way.
- TT3 A test that checks behaviour and also a time is split: the behaviour stays in a test the hook runs, and only the
  time moves to a Performance test. This applies to: start-up with a year of history (reads the recent session and
  none of the old ones), a board read whose gh fails or hangs (a plain sentence, 503, no exception text), and a plan
  change on the event stream (the live update carries the plan and the recorded planner).
- TT4 No test in the hook depends on how fast the machine is. The page-cancellation test of the session log follower
  holds the first page until the test releases it, and checks that the second page was cancelled before it releases
  the first, so the second page is always cancelled while it waits, however slowly the machine runs either step. Its
  only time limits are one-minute guards that end a broken test instead of hanging the suite; reaching one fails it.
- TT5 A wait in the session log follower tests for an event that does arrive (`RecordingSink.WaitForRawAsync`,
  `WaitForAsync`) gives up after 30 seconds by default, not 5, so a slow machine only makes the test slower. A test
  that checks that something does not arrive keeps its own short wait.
