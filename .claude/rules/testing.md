---
paths:
  - "moriaengine/Tests/**"
  - "moriaengine/scripts/Tests/**"
---

# Tests

Read `moriaengine/docs/current/07-testing/writing-tests.md` first: the tier to use, where a test lives, ownership
and cleanup on the shared pair, fencing and absence checks, the runner, fixtures, accounts and the gotchas.
`current-state.md` beside it says which older tests don't follow it; don't copy their patterns. To run and debug
full-boot tests, use the `protocol-tests` skill.

## A test has to prove something

- **Red-check it:** revert just the fix (switch off only the line under test), see the test fail with the
  reported symptom, then restore. Confirm a server really booted, not a cached pass.
- **No vacuous passes.** Assert that the branch ran (the dialog's title, the marker, the state change).
  `a != null || b != null` never reads `b`. A direct helper call proves nothing about the `.def` line that
  calls it, so run the real trigger. Assert the invariant itself (`damage >= 0`), not a relative comparison.
  Pair every negative test with a positive one.
- **Before calling a failure "pre-existing"**, A/B it against the unchanged code with the same filter, in
  isolation.
- Pin tunables and dates in the test. Poll instead of sleeping a fixed time. Statistical checks need enough
  samples (2000, not 500) and loose ratios.
- Player behaviour must be tested from a disposable account (`Scope.NewAccount()`), not the GM first account or
  the fixture admin.
- **Never add a test to an older class.** Convert the class to the guide first (`ProtocolTest`, disposable
  accounts, owned cleanup), then add the new test.
- A new protocol test must use `ProtocolTest` on the shared pair: register cleanup before the change,
  restore and verify shared state, fence every command, and never sleep. A test that boots, reloads or stops
  servers must go in its area's `Lifecycle/` folder and own them.
- **Test what the code does, not what it might do wrong.** Don't write a test against a bad scenario
  that no code handles. If the scenario is likely or possible, the runtime should handle it actively
  (a check, a guard, an error), and the test covers that handling. If nothing should handle it, it doesn't
  need a test.
- Fast-tier tests have no loaded content. Extract pure logic into directly testable functions where possible.
- Clean up the walls, items and NPCs a test places.
