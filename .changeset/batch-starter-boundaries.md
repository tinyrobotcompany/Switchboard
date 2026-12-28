---
"switchboard": patch
---
No change in how Switchboard behaves: this adds the batch starter's boundary and regression tests, which check that a batch waits rather than acts when a record cannot be read or saved, survives a restart, and never holds up another batch.
