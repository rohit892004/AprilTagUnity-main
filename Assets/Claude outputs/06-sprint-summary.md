# Sprint Report: Enemy AI "Chaser"

**Project / feature:** Unity enemy AI (2D/3D) that chases and attacks the player  |  **Sprint:** Enemy AI, one-feature sprint  |  **Date:** 2 December 2026
**Status:** Feature complete. Pending in-engine QA verification (the code has not yet been compiled or run in Unity).

## Sprint goal and summary

**Goal:** Deliver one reusable enemy component that notices the player, chases them and makes a telegraphed melee attack, in 3D and 2D, with hooks that art and audio can use without code changes.

**Summary:** All five planned deliverables are written: design spec, C# component, visual direction, audio direction and test plan. QA's code review found 16 items. The High item and two others (CR-01, CR-02, CR-07) were fixed during the sprint. **No editor was available in this environment, so the code has not been compiled or run, and none of the test cases have been run yet.** Next we need to import the component into Unity, run the P0 tests and get the design decisions listed below.

## Deliverables

| # | File | Owner | Contents | Status |
|---|---|---|---|---|
| 01 | `01-game-design-doc.md` | Game Designer | Behaviour, Inspector stats, 4-state machine (Idle/Chase/Attack/Dead), transition table, 8 hook events, out-of-scope list | v1.0 done. Needs updates after the decisions below |
| 02 | `02-EnemyAI.cs` | Programmer | Drop-in `EnemyAI` MonoBehaviour (about 990 lines). Works with Rigidbody, Rigidbody2D or Transform movement, optional line-of-sight check, `IDamageable` interface, UnityEvent and C# events, gizmos | Code done. 3 fixes applied. **Not compiled yet** |
| 03 | `03-visual-concept.md` | UI/UX Artist | Silhouette per state, colour-blind-safe state palette, world-space health bar, visual change for each event | Direction done (assets out of scope) |
| 04 | `04-audio-concept.md` | Sound Designer | Cue sheet for each event, wind-up timing rules, mixer groups, ducking, voice limits for many enemies | Direction done (final SFX out of scope) |
| 05 | `05-test-plan.md` | QA | 160 test cases (77 P0 / 61 P1 / 22 P2), edge cases, 16 code-review findings, exit criteria | Draft for review. **Not run yet** |

## Highlights: how the pieces connect

- **One shared set of events.** `OnDetected`, `OnLostTarget`, `OnStateChanged`, `OnAttackWindup`, `OnAttackHit`, `OnAttackMissed`, `OnDamaged` and `OnDeath` are defined in the design doc. The code exposes each one as an Inspector UnityEvent and as a C# event. The visual and audio notes list what each event triggers. VFX, SFX and UI can be connected in the Inspector without code changes.
- **The 0.5 s wind-up warning matches across every discipline.** Design: the enemy stops, winds up for 0.5 s, then checks range and line of sight once, so stepping away during the wind-up always makes it miss. Visuals: the glow changes from amber to pink-red, it pulses faster, a blade rises in the silhouette, and a ring fills on the ground. All of this uses the `windupSeconds` value the event passes in. Audio: a 0.5 s wind-up sound at fixed pitch that starts sharply and leads straight into the hit or whoosh. Hits and misses look and sound different, so players can tell that dodging works.
- **Key default stats:** 100 HP. Detects at 8 u and gives up at 12 u (the gap stops it switching back and forth at the edge of range). Moves at 3.5 u/s, a little slower than the player's 4 u/s, so the player can escape. Attack range 1.5 u, 10 damage, 1.5 s cooldown, 0.5 s wind-up.

## QA outcome

- **Test plan:** 160 cases covering every state, every transition, every event (timing, count and payload), 3D and 2D, the three movement modes, many enemies, null and lifetime risks, frame rate and time scale. P0 tests are to run on Unity 2021.3 LTS and Unity 6 with six movement setups. **Results: none yet.**
- **Code review:** 16 findings. **Fixed during the sprint, pending verification in Unity:** CR-01 (High; an error in a listener could make the enemy deal damage every frame), CR-02 (Medium; an error in a listener could stop the enemy from dying), CR-07 (Low; a NaN damage value made the enemy unkillable). These fixes are written but not yet compiled or tested. They must be re-tested with NULL-08, NULL-18 and NULL-24.
- **Still open (13):** **CR-03 (Medium):** with line of sight on, the default `obstacleLayers = Default` and an empty eye point can make floors or other enemies block the view, so the enemy never notices the player or keeps giving up. We need a code change or a documented setup rule. **7 Low:** events can fire after death in rare cases, events fire when a scene unloads, pooled enemies that start inactive, the Inspector target not taking priority again, line-of-sight edge cases, Rigidbody added or removed at runtime, and type names without a namespace. **5 Info:** design decisions (below).

## Decisions needed from the client / design lead

1. **Approve the new `damageAggroDuration` stat (3.0 s)** (CR-11). It stops an enemy hit from beyond 12 u from dropping back to Idle the next frame. If approved, it goes into the design doc's stats and transition tables.
2. **Component name** (CR-13): keep the code's `EnemyAI` or go back to the design doc's `EnemyChaser`. Also: should the types go in a namespace?
3. **2D means top-down only** (CR-15): side-view 2D with gravity is not supported.
4. **`OnLostTarget` also fires on Attack to Idle**, and losing the target during the wind-up counts as no miss and starts no cooldown (CR-12).
5. **Disabling the component during the wind-up** cancels the attack with no cooldown (CR-14). Also confirm what should happen when `Time.timeScale = 0` (CDT-09).
6. **CR-03:** fix in code, or accept the setup rule "Obstacle layer and eye point required when line of sight is on".

## Risks and next steps

| Risk | Mitigation / next step |
|---|---|
| The code has not been compiled. The fixes and all behaviour are untested | Import as `EnemyAI.cs` into Unity 6 and 2021.3 LTS, aim for 0 errors and 0 warnings, then run all 77 P0 cases, starting with NULL-08/18/24 |
| Line-of-sight settings out of the box (CR-03) | Decide on item 6 above. Until then, keep `Require Line Of Sight` off, its default |
| The design doc no longer matches the code (aggro stat, name, events) | Update the design doc after the decisions above |
| Presentation not yet proven against real events | Connect placeholder VFX and SFX to the 8 events and check the 0.5 s wind-up looks and sounds in sync |
| Performance with many enemies not measured | Run the 50-enemy profiling test (MULTI-09) and a 30-minute stability test in a development build |
