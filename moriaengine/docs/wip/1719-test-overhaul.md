# #1719: Core protocol test overhaul

Shared instructions and lessons from the Core protocol test conversions. Individual
sub-issues own their scope, scenarios and validation results.

## Coverage and test shape

- Use the cheapest tier that proves the same invariant. Keep live world, wire and process
  behavior in full-boot protocol tests. Move pure logic to the fast tier only when the new
  test exercises the same behavior and preserves the regression.
- Prefer one representative happy path per area and a few focused refusals or boundaries.
  Do not multiply combinations already covered separately or bundle unrelated regressions
  just because a server is running.
- Drive the real path under test: client packets, commands, triggers or process transitions
  as appropriate. Server-side helpers arrange setup and report state; they must not replace
  the action being tested. Use an ordinary account for player behavior and an admin only
  where setup, observation or the scenario requires one.
- Assert the exact observable outcome. A marker can prove a branch ran, but a success-shaped
  message or the absence of a crash does not prove the outcome. Do not invent refusal cases
  the engine does not promise to handle, or turn functional assertions into speed targets.
- Capture a log position before each command and match only new output. Wait for packets,
  completion markers, observed state or process exit, with a bound. Do not sleep to let the
  server settle. Prove an absence only after an ordered positive observation that fences
  the action under test.

## Fixture ownership and cleanup

- Use the existing shared server pair for cases that can safely share a running world.
  Tests that control process startup/shutdown or replace the live world own their servers
  under `Core/Lifecycle`. Never stop or restart a fixture owned by the collection.
- Shared tests must pass in any order, with or without a fresh boot. Use `ProtocolTest`
  and `GameTestScope` rather than adding a fixture or collection solely for one converted
  class.
- Register cleanup before setup can fail, and record each resource as soon as it exists.
  Restore shared state, drain pending work before deleting its output, and remove only
  resources the test owns. Clean up after partial setup and failed assertions as well as
  success. Disconnect clients before deleting their accounts; never delete the fixture's
  admin account.
- Restore the running server's state as well as files on disk. Cleanup that is safe after
  process exit may be insufficient on a live shared pair. Report cleanup errors and mark
  the shared fixture unusable if restoration cannot be verified.
- The shared fixture keeps save snapshots available to the running `BackupsManager`, then
  removes test-created snapshots after its processes stop and before releasing the port lock.
- Keep server-side scenario state in locals, parameters or scoped state on its owner,
  not in mutable static fields. Give static readonly `TagKey`s a purpose comment.

## Helpers, review and validation

- Reuse existing helpers and APIs, such as `TestCommands`, instead of copying
  connection/listing/command helpers or using reflection where an API exists.
- Give a specialized server helper a name matching its protocol test class and mirror the
  `Tests/Protocol` folder under `scripts/Tests`. Use generic names only for genuinely shared
  helpers.
- Document nontrivial methods and blocks. Comments describe current behavior; retain an
  issue reference when it explains the test's purpose. Separate mechanical refactoring
  from behavior changes where each commit can remain safe, and fold review corrections into
  the changes they address.
- Run the changed protocol cases first through `scripts/test-full.sh`, one invocation at
  a time. Red-check a new or strengthened assertion and remove the perturbation before the
  green run. Run related cases together to check shared-state isolation, and verify that
  the expected tests ran and the fixture was actually shared. A filter does not guarantee
  execution order.
- Run the fast tier, verify failure-path cleanup where the change affects ownership, and
  record exact commands and results. Get independent review before merge. Run the full
  protocol suite at the batch boundary rather than for every conversion.
