# Dev process

Last reviewed: 2026-11-26

## Branches

- `main` is the only long-lived branch. It takes changes only through pull requests.
- Issue branches: `<n>-<slug>` (e.g. `12-poison-tick-damage`), made from
  `origin/main` in their own worktree `../moria-<n>` by `scripts/worktree-add.sh`
  (sparse: `archive/` is excluded; `uo-files/` stays for the build).
- PRs are squash-merged (#1580): each becomes one commit on `main` whose subject is the PR title with
  ` (#<PR>)` appended, so the title follows the commit format below; the remote branch is deleted after
  merge.

## The merge gate

What "done" means, step by step, is in [Tasks](Tasks.md). What enforces it:

- **CI:** a PR merges only after the `.NET Build` run on its head commit is green.
- **Review (#1230, docs too since #1559):** every change gets an independent review agent before merge (for
  docs, it checks the stated facts against the code), and the PR body says what it found under `## Review`. For Claude,
  `scripts/hooks/require_review.py` denies `gh pr merge` / `merge_pull_request` while that section is
  missing or empty; see [Agent workflow](Agent-Workflow.md).
- **Engine core (#1559):** a PR changing `moriaengine/GameCore/`, `Common/`, `Communication/`,
  `AuxiliaryServer/` or `Tools/SteamEngine.Generators*` needs janslav's approval (pkorpel's for janslav's
  own PRs). `.github/CODEOWNERS` lists the paths (janslav and pkorpel as owners) and asks for the review.
  GitHub's ruleset requires an approval from *a* code owner. That it's janslav's (pkorpel's only for
  janslav's own PRs) is our rule, which the merge hook checks before Claude merges. Label such a PR
  `needs-core-review`.
- **Locally:** `pre-commit` refuses commits on `main`, and `.claude/settings.json` denies pushes to `main`,
  force pushes and `--no-verify` for Claude.

The repo is public, so GitHub Free gives branch rulesets and code-owner reviews.

### Ruleset on `main`

The ruleset named `default` (Settings → Rules → Rulesets) targets the default branch, is active, and has an
empty bypass list. It already restricts deletions, blocks force pushes and requires a pull request with 0
approvals. For #1559 the admin edits it:

- Require a pull request: turn on **Require review from Code Owners**, keep required approvals at 0 (so only
  PRs touching a CODEOWNERS path need an approval), and allow only the **squash** merge method (#1580).
- Require status checks to pass: add `build-and-unit-test` (the `.NET Build` workflow's fast-tier job). It
  runs on every PR, docs-only ones too. "Require branches to be up to date" is already on, so a PR behind
  `main` is updated (GitHub's "Update branch" button) before it can merge.

Check afterwards that a PR touching `moriaengine/GameCore/` shows "Code owner review required". The other
ruleset, `NonMain`, targets every branch and has no rules.

## Hooks (`.pre-commit-config.yaml`)

Install once per clone: `pre-commit install`.

| Stage | Checks |
|---|---|
| pre-commit | merge conflicts, YAML/JSON syntax, files > 1 MB, private keys, gitleaks, no commit on `main` |
| commit-msg | `scripts/commit-msg-check.sh`: no session trailers or generated-with/session links, subject ≤ 72 |
| pre-push | `scripts/test-fast-if-changed.sh`: build + generator tests + fast test tier (~30 s) when the selected ref changes `moriaengine/` |

## CI (`.github/workflows/dotnet.yml`)

- Push / PR to `main`: build (`build.ps1`) + fast tier on `ubuntu-latest`, ~2–3 min.
  A newer push to the same branch or PR cancels the older run (`concurrency`).
- Manual runs (`workflow_dispatch`, Actions → ".NET Build" → Run workflow) take a
  `tier`: `fast` (default, same job as push/PR) or `full` (entire suite incl.
  full-boot `Tests/Protocol`, ~10–25 min).
- If no push/PR run shows up for a PR's head commit within 3 minutes, dispatch the fast tier on the
  branch (`gh workflow run dotnet.yml --ref <branch> -f tier=fast`) and gate the merge on that run.
- The repo is public, so Actions minutes aren't limited. The full-boot tests still run locally
  (`scripts/test-full.sh`) because the whole suite takes ~3 h: the area's classes per PR, the whole suite
  once at the end of a batch of work.

## Tests

| Tier | Where | Run | Time |
|---|---|---|---|
| Fast | `moriaengine/Tests/*.cs`, `Tests/Fixtures/`, `AuxiliaryServer.Tests/`, `Tools/SteamEngine.Generators.Tests/` | `scripts/test-fast.sh [filter]` | seconds |
| Full-boot | `moriaengine/Tests/Protocol/*` (+ server-side helpers in `moriaengine/scripts/Tests/`) | `scripts/test-full.sh [filter]` | ~3 h all (run once per batch; per PR, the area's classes) |

The optional `test-fast.sh` filter applies to the engine and AuxiliaryServer fast tiers; generator tests always run in full.
CI runs the engine and AuxiliaryServer fast tiers but not the generator test project.

The full-boot fixture (`GameServerPairFixture`) starts real AuxiliaryServer +
GameCore processes on fixed ports 2593/2595. `scripts/test-full.sh` holds a
machine-wide lock (`/tmp/moria-fullboot.lock`) so runs from different worktrees
queue instead of colliding, and refuses to start while `scripts/run-local.sh` has the
ports.

### Flaky full-boot tests

Known since issues #100 and #121: a whole-suite `dotnet test` run goes quiet in a
random full-boot class and never finishes. `OwnerAggroTests` and
`LevelingIsolatedTests` fail intermittently, and connection races hit
Economy/Social/CombatScenario.

So `scripts/test-full.sh` without a filter runs the fast tier, then the **shared Core
batch** (every class directly in `SteamEngine.Tests.Protocol.Core`, in one `dotnet test` on
the shared pair plus any dedicated pair a class declares), then **each other full-boot class in
its own `dotnet test`**. The batch is refused when it selects nothing, and fails when a selected
class reports no results or a test reports twice; a fast-tier test keeps that namespace and the
fixtures in step. It shows live progress the whole time (each result as it
lands, `still running (Ns)` lines, the server pair's boot/ready/unresponsive events, a
heartbeat at least every 20 s). A test running longer than `STUCK_SECONDS` (120) is
killed with its whole process tree and reported `STUCK` (not retried); a run that crashed
(a class, or the whole batch) is retried once; plain failures are not. Once the server pair
dies or stops answering, the run's remaining tests fail within seconds. It ends with a per-class summary
(`pass` / `pass … after a crash` / `FAIL` / `STUCK` / `HANG (twice)`), with the full log of
everything that didn't pass in `$TMPDIR/moria-test-full/`. Stopping it (Ctrl+C, kill, or its
parent going away) kills the whole run; `scripts/test-full.sh --kill-stale` cleans up
leftovers, and a run refuses to start while any exist. Details:
moriaengine/docs/current/07-testing/writing-tests.md, "The runner".

Saves: unless the fixture gives each test class its own temp save directory,
full-boot runs write into `moriaengine/saves/` and leave a dirty tree.
Don't run full-boot tests with plain `dotnet test`.

Rule for a PR: a `FAIL` in a class the branch didn't touch that passes when rerun
alone (`scripts/test-full.sh "FullyQualifiedName~<Class>."`) is a flake; note it in
the PR. Fails again: it's real. Never let a dump run: a full hang dump of testhost +
servers is many GB.

**Before chasing a sudden wave of unrelated failures, check `moriaengine/saves/` for a
stale dated snapshot first.** `BackupsManager` always loads the single most-recently
written `saves/<date>/<time>/` snapshot, not the committed `saves/2000-01-01/00_00_00/`
baseline. Many full-boot test classes assume their login account (commonly
`"protocoltest"`) is literally the server's first-ever account
(`accounts.Count == 0` grants auto-creation + max plevel) - once any OTHER test's save
(a different account name, e.g. a persistence-regression test) becomes "latest", every
`protocoltest`-reliant class in every later run fails with a login denial
(`LoginDeniedReason=0`, NoAccount), looking exactly like a real regression. Recurred
several times before the kit existed, same mechanism every time. Fix: delete the stale
`saves/<date>/` directory (gitignored-in-spirit scratch, zero product value, never the
tracked `2000-01-01` baseline) and rerun - don't spend time on the test/code under
inspection until this is ruled out.

**After any full-boot run, `/proc` fills with leftover dotnet/msbuild/VBCSCompiler
entries in state `Z` - these are zombies, not a leak**, consume ~0 resources, and can't
be killed (nothing to signal). A genuinely hung/timed-out run is sandbox scheduling
contention, not these zombies - retry once, don't go hunting for "cleanup."

**A different, real class of failure found 2026-10-17 (#364): a LIVE (not zombie)
`AuxiliaryServer`/`GameCore` pair from one full-boot class can survive into the next
one** - `GameServerPairFixture`'s own teardown doesn't reliably kill its server pair on
every exit path (confirmed: not just the hang case `test-full.sh` already guarded
against, but plain non-hang failures and even ordinary passes). A lingering pair squats
ports 2593/2595, and every LATER class then fails with a misleading
`SocketException: Connection timed out` instead of its real result - once it starts,
it cascades across most of the rest of a run, not a one-off. `test-full.sh` now sweeps
(`lsof -t ... | xargs kill`) before every class, not just after a detected hang, and since
#785 the fixture kills each server's whole process tree, the servers kill themselves when
their test process dies, and the fixture refuses to boot while another run holds the ports. If it
somehow still is: check process start times (`stat -c '%y' /proc/<pid>`) against the
current class's own pair - anything meaningfully older is the leftover, not the zombies
note above (that one's about dead `Z`-state entries that can't interfere; this one is
about live listeners that genuinely do).

## Commits

`area: what changed (#n)`, imperative, ≤ 72 chars. Co-author attribution is allowed;
session trailers and generated-with/session links are not. A body explains a non-obvious why.
Areas follow the code: `combat:`, `skills:`,
`login:`, `tests:`, `ci:`, `docs:`, `scripts:` …

## Wiki

These pages change in the same branch as what they describe, and the review checks
it. Every page has a `Last reviewed:` date.
