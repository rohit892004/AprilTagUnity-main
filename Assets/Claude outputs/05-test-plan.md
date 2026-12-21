# EnemyAI (Chaser): Test Plan and Edge-Case Checklist

**Component under test:** `EnemyAI` (file `02-EnemyAI.cs`, renamed to `EnemyAI.cs` in Unity)
**Spec:** `01-game-design-doc.md` v1.0 (Enemy AI: Chaser)
**Owner:** QA  |  **Status:** Draft for sprint review

Priority key: **P0** = blocker, core spec, must pass to ship. **P1** = important, should pass. **P2** = edge or polish, may be waived with a note.

Timing tolerance key (used in Expected columns):
- **+1f** = up to one rendered frame late (`Time.deltaTime`, about 16.7 ms at 60 fps). Timers (wind-up, cooldown, target search, LOS, aggro, wander) all run in `Update`, so they are frame-quantised in every motion mode.
- **+1fx** = up to one physics step late (`Time.fixedDeltaTime`, 0.02 s default). Movement and turning use this in Rigidbody / Rigidbody2D modes.
- **+LOS** = up to 0.2 s late (the line-of-sight cast interval), on top of +1f.

---

## 1. Scope, environment and setup

### 1.1 In scope
- Every state (Idle, Chase, Attack, Dead) and every row of the GDD §4 transition table.
- Every event in GDD §5 (`OnDetected`, `OnLostTarget`, `OnStateChanged`, `OnAttackWindup`, `OnAttackHit`, `OnAttackMissed`, `OnDamaged`, `OnDeath`), both the Inspector `UnityEvent` and the C# `event`, for timing, count, payload and order.
- All Inspector stats in GDD §3, their defaults and validation (OnValidate clamps, property setters).
- Target acquisition (Inspector target, tag search, retry), line of sight, wander, damage and death.
- 3D (XZ) and 2D (XY) planes; Rigidbody, Rigidbody2D and transform-only movement.
- Robustness: null, destroyed or disabled objects, re-entrant listeners, many enemies, time scale and frame rate.
- Code review of `EnemyAI.cs` against the GDD (Section 4).

### 1.2 Out of scope (GDD §6)
Pathfinding and avoidance, enemy separation and flocking, animation or VFX or SFX content, player health and UI, networking, save/load, XR features. Where an out-of-scope gap causes visible behaviour (for example enemies overlapping), we record what we see and do not raise a bug.

### 1.3 Test environment matrix

| Axis | Values |
|---|---|
| Unity version | **2021.3 LTS** (latest patch) and **Unity 6** (6000.0 LTS, latest patch) |
| Scenes | `QA_Enemy_3D` (XZ plane, 3D physics) and `QA_Enemy_2D` (XY plane, 2D physics, top-down, gravity scale 0) |
| Enemy motion setups (3D scene) | **A3** transform-only; **B3** `Rigidbody` kinematic, interpolate on; **C3** `Rigidbody` dynamic with gravity, rotation X/Z frozen, CapsuleCollider |
| Enemy motion setups (2D scene) | **A2** transform-only; **B2** `Rigidbody2D` Kinematic; **C2** `Rigidbody2D` Dynamic, gravity scale 0, freeze rotation off and on |
| Cross configs (P2) | `XY_2D` with 3D `Rigidbody` (uses Rigidbody3D mode); `XZ_3D` with `Rigidbody2D` (must log a warning and move the Transform) |
| Builds | Editor Play Mode for functional tests. **Development build** (Windows/Mac standalone, plus one Android device if XR target is available) for Profiler and GC tests |
| Frame rates | `Application.targetFrameRate` = 15, 30, 60, 144, and uncapped with vSync off |
| Time scales | `Time.timeScale` = 0, 0.5, 1, 2 |

Every P0 case runs on **2 Unity versions × 6 motion setups (A3, B3, C3, A2, B2, C2)**. P1/P2 cases run on A3 and A2 in both Unity versions, plus any setup the case names.

### 1.4 QA tooling (test-only, not shipped)
- **`QAProbe`**: subscribes to every C# event and wires every UnityEvent in the Inspector. Logs `Time.frameCount`, `Time.time`, event name, payload, `CurrentState`, `CooldownRemaining`, `WindupRemaining`, `CurrentHealth` to the Console and a CSV. Keeps per-event counters on screen. Comparing the UnityEvent and C# logs checks that both fire with identical payloads.
- **`QATarget`**: a player stand-in with tag `Player`, implements `IDamageable` and logs every `TakeDamage(amount, source)`. Moves with WASD at 4.0 u/s (the GDD player walk speed). Hotkeys: teleport to preset distances (1.0, 1.4, 1.6, 7.9, 8.1, 11.9, 12.1, 20, 25 u), `SetActive(false/true)`, `Destroy`, `DestroyImmediate`.
- **`QATargetNoDamage`**: same, without `IDamageable`.
- **`QAWall`**: an obstacle on a chosen layer that can be toggled on and off between enemy and target.
- **`QAHarness`** hotkeys: time scale 0/0.5/1/2, frame-rate presets, spawn N enemies in a ring, damage the selected enemy (10, 1000, 0, -5, NaN), toggle `EnemyAI.enabled`, reload the scene.
- **`QAListenerTraps`** (Section 3.4): listeners that throw, destroy the enemy, disable it, deal lethal damage, or call `SetTarget(null)` from inside callbacks.
- Optional: Unity Test Framework Play Mode tests for the timing cases (ATK, CD, DTH), driven by `QAProbe` logs.

### 1.5 Minimal test-scene setup checklist
- [ ] `EnemyAI.cs` imported with the file renamed from `02-EnemyAI.cs`; project compiles with **0 errors and 0 new warnings** in both Unity versions.
- [ ] Only one `IDamageable` type exists in the project (search the project; the interface is in the global namespace).
- [ ] Tag `Player` exists in the Tag Manager (a second copy of the scene removes it for NULL-01).
- [ ] Layer `Obstacle` created; walls on `Obstacle`; floor on `Ground`; enemies on `Enemy`; player on `Player`. A second enemy prefab keeps the default `obstacleLayers = Default` to test the out-of-the-box config.
- [ ] Flat floor at y = 0 (3D). Enemy and player pivots are at the feet (3D) or the sprite centre (2D).
- [ ] Enemy prefab variants for A3/B3/C3 and A2/B2/C2 as in 1.3. The 2D sprite art faces +X.
- [ ] `eyePoint` child at (0, 1.6, 0) on 3D prefabs. One variant has `eyePoint` empty.
- [ ] `QATarget` (tagged `Player`) at 20 u from the enemy at scene start.
- [ ] `QAProbe` attached to each enemy; Console set to collapse off and pause-on-error off; Profiler connected for perf runs.
- [ ] Gizmos on in the Scene view. With the enemy selected, check yellow circle at 8 u, grey at 12 u, red at 1.5 u, cyan at 3 u (Wander only), and a green or magenta LOS line in Play Mode.
- [ ] A copy of each scene with 10 enemies and one with 50 enemies (ring of radius 15 u around the player).

---

## 2. Functional test cases

Default stats are assumed unless the preconditions say otherwise: Max Health 100, Detection 8.0 u, Lose-Sight 12.0 u, Move 3.5 u/s, Turn 360 deg/s, Stopping 1.2 u, Attack Range 1.5 u, Damage 10, Cooldown 1.5 s, Wind-up 0.5 s, LOS off, LOS check 0.2 s, LOS grace 2.0 s, Corpse 3.0 s, Idle StandStill, Wander radius 3.0 u, Wander speed 1.5 u/s, Wander pause 2 to 4 s, target search interval 1.0 s, `damageAggroDuration` 3.0 s. "Distance" always means planar distance.

### 2.1 Setup, defaults and validation

| ID | Area | Preconditions | Steps | Expected result | Pri |
|---|---|---|---|---|---|
| INIT-01 | Build | Fresh project, each Unity version | Import the renamed `EnemyAI.cs`, let it compile | 0 errors, 0 warnings. The component can be added from Add Component. `[DisallowMultipleComponent]` blocks adding a second copy | P0 |
| INIT-02 | Defaults | Empty GameObject | Add `EnemyAI`, inspect | Every value matches the defaults listed above. Plane = `XZ_3D`, Flip Sprite = ON, Require LOS = OFF, obstacleLayers = Default, Player Tag = "Player" | P0 |
| INIT-03 | Initial state | Enemy and target at 20 u | Enter Play Mode, read properties on frame 1 | `CurrentState` = Idle, `CurrentHealth` = 100, `MaxHealth` = 100, `CooldownRemaining` = 0, `WindupRemaining` = 0, `Target` = player. **No** `OnStateChanged` on start | P0 |
| INIT-04 | Validation (Inspector) | Edit mode | Set Lose-Sight to 5 (Detection 8). Set Stopping to 2.0 (Attack 1.5). Set Wander Pause Max to 1 (Min 2) | Lose-Sight clamps to **9.0**. Stopping clamps to **1.45** (Attack − 0.05). Pause Max clamps to **2.0**. No errors in edit mode | P1 |
| INIT-05 | Validation (API) | Play Mode | `DetectionRange = 15` and read `LoseSightRange`. Then `LoseSightRange = 3` | LoseSight becomes **16** (15 + 1). Setting 3 gives **16** (it stays ≥ Detection + 1). `DetectionRange = -2` gives 0 | P1 |
| INIT-06 | Gizmos | Enemy selected | Look at the Scene view in Edit and Play Mode, both planes | Circles drawn on the selected plane (XZ or XY): yellow 8, grey 12, red 1.5, cyan wander radius around the spawn point in Play Mode. LOS line green when clear, magenta when blocked | P2 |

### 2.2 Target acquisition

| ID | Area | Preconditions | Steps | Expected result | Pri |
|---|---|---|---|---|---|
| TGT-01 | Inspector target priority | Inspector Target = `DummyA` (untagged, active). `QATarget` tagged Player also present | Play | `Target` == DummyA. Enemy chases DummyA when within 8 u and ignores the Player-tagged object | P0 |
| TGT-02 | Tag search on Start | Target field empty, Player present | Play | `Target` == player from the first frame | P0 |
| TGT-03 | Retry every 1.0 s | Target empty, no Player-tagged object at start | Spawn a Player-tagged object at t = 2.3 s, 5 u away | Acquired at the next search tick (t ≈ 3.0 s, +1f), then Idle → Chase. Profiler or log shows `FindWithTag` runs about once per second while no target exists, not every frame | P1 |
| TGT-04 | SetTarget | Chase on player | `SetTarget(DummyB)` at 5 u. Then `SetTarget(null)` | Switches to DummyB with no state change. `SetTarget(null)` → Chase → Idle, `OnLostTarget` ×1. Tag search runs on the next frame and re-acquires the Player-tagged object (documented behaviour) | P1 |
| TGT-05 | Target deactivated (Chase) | Chase, player at 5 u | `player.SetActive(false)` | Next frame: Idle, `OnStateChanged(Chase, Idle)` ×1, `OnLostTarget` ×1, `Target` == null. Reactivate → re-acquired within 1.0 s (+1f), then Chase and `OnDetected` ×1 (player is within 8 u) | P0 |
| TGT-06 | Target destroyed (Chase) | Chase, player at 5 u | `Destroy(player)` | Next frame: Idle, `OnLostTarget` ×1, no exceptions, `Target` == null | P0 |
| TGT-07 | Target parent deactivated | Player is a child of `Rig` | `Rig.SetActive(false)` | Same as TGT-05 (`activeInHierarchy` is used) | P1 |

### 2.3 Idle and detection (Idle → Chase)

| ID | Area | Preconditions | Steps | Expected result | Pri |
|---|---|---|---|---|---|
| DET-01 | Detect (T: Idle→Chase, range) | Idle, player at 8.1 u | Teleport player to 7.9 u | Stays Idle at 8.1. At 7.9: Chase in the same frame (+1f). `OnStateChanged(Idle, Chase)` ×1, then `OnDetected(player)` ×1 | P0 |
| DET-02 | Boundary | Transform mode, exact placement | Player at exactly 8.000 u, then 8.001 | 8.000 → Chase (≤). 8.001 → stays Idle | P1 |
| DET-03 | Planar distance | 3D: player at (7.9, +10, 0) relative. 2D: player at z = +50 | Play | Detected in both: Y is ignored in 3D and Z in 2D | P1 |
| DET-04 | Hysteresis (no flicker) | Chase | Move player between 8 and 12 u for 30 s, and teleport 7.9 ↔ 8.1 ↔ 11.9 each frame for 5 s | Stays in Chase. 0 extra `OnStateChanged`, `OnDetected` or `OnLostTarget` events | P0 |
| DET-05 | Detect with LOS required | Require LOS ON, `Obstacle` mask, wall between, player at 5 u | Wait 5 s, then remove the wall | No Chase while blocked. After removal: Chase within 0.2 s (+LOS) | P0 |
| DET-06 | LOS off ignores walls | Require LOS OFF, wall between | Player at 7.9 u | Chase immediately; walls ignored | P1 |
| DET-07 | Idle, no target | No player, no tag object | Run 60 s | Stays Idle. 0 exceptions. 0 events | P1 |

### 2.4 Chase

| ID | Area | Preconditions | Steps | Expected result | Pri |
|---|---|---|---|---|---|
| CHS-01 | Speed | Chase, player stationary at 7.9 u | Measure displacement over 1.0 s | 3.5 u ± 0.06 (+1f or +1fx). Path is a straight line toward the target | P0 |
| CHS-02 | Stopping distance | Player stationary | Let the enemy arrive | Stops at 1.2 u (± 0.02) about (7.9 − 1.2)/3.5 ≈ **1.91 s** after detection. No jitter or oscillation, faces the player. Then attacks (it is inside 1.5 u) | P0 |
| CHS-03 | Turn speed | Chase, enemy holding at 1.2 u, cooldown running | Teleport player directly behind (180°) | Facing converges in **0.5 s** (360 deg/s; +1f or +1fx). 3D: `transform.forward` (Y-flattened) points at the target. 2D rotate mode: `transform.right` points at the target | P1 |
| CHS-04 | Ignored axis | A3/A2/B3/B2 | Chase a player at a different height (3D, +3 Y) or depth (2D, Z = +5) for 10 s | Enemy Y (3D) or Z (2D) is unchanged (exact in A3/A2/B3/B2; only gravity may change it in C3) | P0 |
| CHS-05 | Lose target by range (T: Chase→Idle, range) | Chase, player at 5 u, cooldown active so no wind-up | Player walks straight away at 4.0 u/s | Gap grows 0.5 u/s. Idle when distance > 12 u, about **14 s** later. `OnStateChanged(Chase, Idle)` ×1, `OnLostTarget` ×1, no `OnDetected`. Wander (if enabled) resumes after a 2 to 4 s pause | P0 |
| CHS-06 | Lose boundary | Chase (not from damage aggro) | Teleport player to 12.0 u, then 12.1 u | 12.0 → stays Chase (only > gives up). 12.1 → Idle next frame | P1 |
| CHS-07 | LOS grace (T: Chase→Idle, LOS) | LOS ON, Chase at 5 u, enemy cooldown active | Drop the wall between them and hold it | Idle after the LOS is blocked for > 2.0 s: 2.0 to 2.2 s after the wall appears (+LOS). `OnLostTarget` ×1 | P0 |
| CHS-08 | LOS grace reset | As CHS-07 | Wall on for 1.5 s, off for 0.5 s, on again | No give-up at 2.0 s after the first block. Blocked time restarts, so give-up comes about 2.0 to 2.2 s after the second block | P0 |
| CHS-09 | No attack without LOS | LOS ON, player at 1.0 u, wall between (thin, player reachable), cooldown 0 | Hold | No `OnAttackWindup` while blocked. Idle after the grace time | P1 |
| CHS-10 | Inside stopping distance | Player walks into the enemy (0.3 u) | Hold | Enemy does not back off, no NaN position, keeps facing, attacks when cooldown allows | P1 |
| CHS-11 | Collider reach (config) | C3/C2 with enemy radius 0.8 and player radius 0.8 (centres can't get closer than 1.6 u) | Chase | Enemy can never reach 1.5 u, so it never attacks. Record and report as a **content setup rule**: combined collider radii must be < Attack Range | P1 |

### 2.5 Attack (wind-up and resolution)

| ID | Area | Preconditions | Steps | Expected result | Pri |
|---|---|---|---|---|---|
| ATK-01 | Start (T: Chase→Attack) | Chase, cooldown 0, player stationary | Enemy reaches 1.2 u | Attack starts on the first frame with distance ≤ 1.5 u. `OnStateChanged(Chase, Attack)` ×1, then `OnAttackWindup(0.5)` ×1. `WindupRemaining` = 0.5 and counts down | P0 |
| ATK-02 | Hold and turn in wind-up | Attack | Player circles the enemy at 1.0 u during the wind-up | Enemy position delta = 0 (A3/A2/B3/B2) while it keeps rotating to face the player at 360 deg/s | P0 |
| ATK-03 | Hit | Player stays at 1.0 u | Wait | Resolves at **0.5 s** after wind-up start (+1f). In order: `TakeDamage(10, enemyGO)` ×1 on the player, `OnAttackHit(player, 10)` ×1, `CooldownRemaining` = 1.5, `OnStateChanged(Attack, Chase)` ×1 | P0 |
| ATK-04 | Miss (range) | Attack | Player steps to 1.6 u at t = 0.3 s and stays | At 0.5 s: `OnAttackMissed` ×1, no `TakeDamage`, no `OnAttackHit`, `CooldownRemaining` = 1.5, back to Chase | P0 |
| ATK-05 | Commit then resolve once | Attack | Player leaves to 3 u at 0.1 s, returns to 1.0 u at 0.4 s | **Hit** (only the end-of-wind-up check matters). Exactly 1 resolution event | P0 |
| ATK-06 | Miss (LOS at resolve) | LOS ON, Attack started with LOS clear | Drop a wall between them at 0.45 s (inside the 0.2 s cache window) | Miss: the resolution uses a fresh cast, not the cached value | P1 |
| ATK-07 | IDamageable on parent | Target = child "HitPoint" of the object that implements IDamageable | Hit | Parent's `TakeDamage(10, enemyGO)` called ×1. `OnAttackHit` payload target = HitPoint | P1 |
| ATK-08 | No IDamageable | `QATargetNoDamage` | Hit | No exception. No damage. `OnAttackHit(target, 10)` still fires ×1; cooldown 1.5 starts | P0 |
| ATK-09 | One resolution per wind-up | Player moves randomly within 0 to 3 u for 60 s | Count events | `#OnAttackWindup == #OnAttackHit + #OnAttackMissed` (± 1 if one is in progress at the end) | P0 |
| ATK-10 | Zero wind-up | Wind-up = 0 | Attack | `OnAttackWindup(0)`. Resolves on the next frame. Cooldown still applies | P2 |
| ATK-11 | Zero cooldown | Cooldown = 0, player at 1.0 u | 10 s | An attack every 0.5 s (+1 to 2f). Never 2 resolutions in one frame | P2 |
| ATK-12 | Damage source | Hit | Read `source` in `QATarget` log | `source` == the enemy's GameObject | P1 |

### 2.6 Cooldown (basic; timing edges in 3.3)

| ID | Area | Preconditions | Steps | Expected result | Pri |
|---|---|---|---|---|---|
| CD-01 | Blocks re-attack | Player at 1.0 u | Let the enemy attack repeatedly | Next `OnAttackWindup` is ≥ 1.5 s after the previous resolution (+1f). `CooldownRemaining` goes 1.5 → 0 linearly | P0 |
| CD-02 | Not reset by state changes | Hit, then player runs to 13 u (Idle), returns at once | Watch `CooldownRemaining` | Keeps counting down across Chase → Idle → Chase. Never reset to 1.5 or 0 by a state change | P0 |

### 2.7 Damage, health and aggro

| ID | Area | Preconditions | Steps | Expected result | Pri |
|---|---|---|---|---|---|
| DMG-01 | Damage | Idle, player at 20 u | `TakeDamage(25, src)` | `CurrentHealth` 75. `OnDamaged(25, 75)` ×1. `LastDamageSource` == src | P0 |
| DMG-02 | Invalid amounts | Any | `TakeDamage(0)`, `TakeDamage(-5)` | Ignored. No event, no health change, no aggro | P1 |
| DMG-03 | Damage in Chase / Attack | Mid wind-up | `TakeDamage(10)` | Health 90, `OnDamaged` ×1, no state change. The wind-up continues and resolves normally (no stagger; out of scope) | P1 |
| DMG-04 | Aggro (T: Idle→Chase, damage) | Idle, player known at 20 u | `TakeDamage(10, player)` | Chase **in the same call**. In order: `OnDamaged(10, 90)`, `OnStateChanged(Idle, Chase)`, `OnDetected(player)`. See OTH-05 for what happens next | P0 |
| DMG-05 | Damage with no target | Idle, no target known | `TakeDamage(10)` | `OnDamaged` only. Stays Idle | P1 |
| DMG-06 | Overkill | Any | `TakeDamage(1000)` | `CurrentHealth` = 0 (never negative). In order: `OnDamaged(1000, 0)`, `OnStateChanged(x, Dead)`, `OnDeath` | P0 |
| DMG-07 | Death at exactly 0 | Health 10 | `TakeDamage(10)` | Dead (≤ 0) | P1 |

### 2.8 Death (T: Any → Dead)

| ID | Area | Preconditions | Steps | Expected result | Pri |
|---|---|---|---|---|---|
| DTH-01 | From each state | Idle; Chase; Attack (separate runs) | Lethal damage | `OnStateChanged(Idle/Chase/Attack, Dead)` ×1, `OnDeath` ×1 | P0 |
| DTH-02 | Death mid wind-up | Attack at 0.25 s, cooldown 0 | Lethal damage | No `TakeDamage` on the player, no `OnAttackHit` or `OnAttackMissed` (ever, including 0.5 s later). `CooldownRemaining` stays 0 (no cooldown). `WindupRemaining` = 0 | P0 |
| DTH-03 | Dead is inert | Dead | Move the player around for 5 s, damage again ×5 | No movement, no turning, no attacks, `CooldownRemaining` frozen at its value at death. No `OnDamaged`, health stays 0. No `OnStateChanged` | P0 |
| DTH-04 | Colliders and bodies | Each motion setup, with child colliders | Kill | All enabled `Collider`/`Collider2D` on self and active children disabled. B3/C3: `isKinematic` = true and no Continuous-mode warning. B2/C2: `simulated` = false. Body does not fall through the floor | P0 |
| DTH-05 | Corpse timer | Corpse 3.0; then corpse 0 | Kill | GameObject destroyed 3.0 s after death (+1f). With 0: still present after 10 s | P0 |
| DTH-06 | Once only | Two scripts each deal 1000 damage in the same frame | Kill | `OnDeath` ×1, `OnStateChanged(*, Dead)` ×1, `OnDamaged` ×1 (the second call is ignored) | P0 |

### 2.9 Idle behaviour (Wander)

| ID | Area | Preconditions | Steps | Expected result | Pri |
|---|---|---|---|---|---|
| WAN-01 | StandStill | Idle StandStill | 30 s without the player in range | Position and rotation unchanged | P1 |
| WAN-02 | Wander pattern | Wander, player far | Log 50 legs | Every wander point is within 3.0 u of the **spawn** point. Walk speed 1.5 u/s. Pauses uniformly in [2, 4] s. Faces the walk direction. Ignored axis unchanged | P1 |
| WAN-03 | First pause | Wander | Enter Play Mode / return to Idle from Chase | Enemy pauses 2 to 4 s before the first leg | P2 |
| WAN-04 | Interrupt | Wander mid-leg | Player enters 7.9 u | Chase immediately. Wander stops | P1 |

### 2.10 Event contract (each event fires exactly when and as often as specified)

For every row: the UnityEvent and the C# event both fire, the same number of times, with identical payloads, UnityEvent first.

| ID | Event | Preconditions / Steps | Expected result | Pri |
|---|---|---|---|---|
| EVT-01 | `OnDetected(Transform)` | DET-01 and DMG-04 | ×1 per Idle → Chase (detection or damage aggro). Payload = current target. Never on Attack → Chase. Never in Dead | P0 |
| EVT-02 | `OnLostTarget()` | CHS-05, CHS-07, TGT-05, TGT-06, ESC-06 | ×1 per Chase → Idle (range, LOS grace, target lost). **Also fires on Attack → Idle** when the target is lost mid wind-up (see finding CR-12). Never on death, never at Start | P0 |
| EVT-03 | `OnStateChanged(from, to)` | Full scripted run: detect → chase → attack hit → chase → attack miss → lose → damage aggro → death | ×1 per actual change, with the correct (from, to). Never `from == to`. **Not** at Start (initial Idle). Fires before the state-specific event | P0 |
| EVT-04 | `OnAttackWindup(float)` | ATK-01 | ×1 at Attack entry. Payload = 0.5 (Attack Wind-up value) | P0 |
| EVT-05 | `OnAttackHit(Transform, float)` | ATK-03, ATK-08 | ×1 per hit at wind-up end. Payload (target, 10). Fires after `TakeDamage` on the target | P0 |
| EVT-06 | `OnAttackMissed()` | ATK-04 | ×1 per miss at wind-up end. Never together with a hit for the same wind-up | P0 |
| EVT-07 | `OnDamaged(float, float)` | DMG-01, DMG-06, DTH-03 | ×1 per accepted hit. Payload (amount, health after the hit). Not for amount ≤ 0. Not when Dead. On a lethal hit it fires once with health 0, before `OnDeath` | P0 |
| EVT-08 | `OnDeath()` | DTH-01, DTH-06 | Exactly ×1 per enemy lifetime, after `OnStateChanged(*, Dead)` | P0 |
| EVT-09 | No listeners | All UnityEvents empty, no C# subscribers | Run the full scripted run | No exceptions | P0 |
| EVT-10 | Property consistency | Inside every event callback, read `CurrentState`, `CooldownRemaining`, `CurrentHealth` | State already equals `to` inside `OnStateChanged`. `CooldownRemaining` = 1.5 inside `OnAttackHit`/`OnAttackMissed`. `CurrentHealth` already reduced inside `OnDamaged` | P1 |

### 2.11 Transition and event traceability

| GDD transition | Covered by |
|---|---|
| Idle → Chase (distance ≤ 8, LOS clear or not required) | DET-01, DET-02, DET-03, DET-05, DET-06 |
| Idle → Chase (damaged and target known) | DMG-04, DMG-05 (negative), OTH-05 to OTH-08 |
| Chase → Attack (≤ 1.5, cooldown ready, LOS) | ATK-01, CHS-09 (negative), CD-01, CDT-* |
| Chase → Idle (distance > 12) | CHS-05, CHS-06, ESC-04 |
| Chase → Idle (LOS blocked > 2.0 s) | CHS-07, CHS-08, OTH-10 |
| Chase / Attack → Idle (target destroyed or inactive) | TGT-05, TGT-06, TGT-07, NULL-04, NULL-05 |
| Attack → Chase (resolved, hit or miss) | ATK-03, ATK-04, ATK-05 |
| Any (not Dead) → Dead | DTH-01, DTH-02, DMG-06 |

---

## 3. Edge cases

### 3.1 Multiple enemies

| ID | Case | Steps | Expected result | Pri |
|---|---|---|---|---|
| MULTI-01 | 10 on one player | 10 enemies in a ring at 7 u, player in the centre (stationary, IDamageable logging) | All 10 detect (`OnDetected` ×10 total, one per enemy). Each reaches about 1.2 u (they overlap in A3/A2; that is out of scope). Each attacks on its own 2.0 s cycle | P0 |
| MULTI-02 | All attacking at once | As MULTI-01, spawn all at 1.0 u at the same frame | 10 wind-ups start on the same frame and 10 resolutions happen on the same frame. Player receives exactly 10 `TakeDamage(10, enemy_i)` calls, each with a different `source`. No enemy hits twice | P0 |
| MULTI-03 | Independent cooldowns | Enemy A attacks at t=0, B at t=0.7 | A's next wind-up ≥ 1.5 s after A's resolve, independent of B. Damaging or killing A does not change B's `CooldownRemaining` | P0 |
| MULTI-04 | One dies | Kill 1 of 10 mid-fight (including mid wind-up) | Only that enemy's `OnDeath` fires. The other 9 keep their state, timers and targets. No events fire on the others | P0 |
| MULTI-05 | Blocking each other (physics) | C3/C2: 10 enemies chase through a 1 u wide corridor | Enemies push or queue. No exceptions, no tunnelling, no enemy launched or tipped over. Rear enemies stay in Chase (no attack until in 1.5 u). Record behaviour (no separation is in scope) | P1 |
| MULTI-06 | Blocking LOS | LOS ON with the **default** obstacle mask (Default layer), enemies on Default, 5 enemies in a line toward the player | Record whether enemies behind others lose LOS and drop to Idle after 2.0 s, then re-detect when the line clears (Idle/Chase cycling, `OnLostTarget`/`OnDetected` spam). Repeat with obstacle mask = `Obstacle` only: no cycling. See CR-03 | P1 |
| MULTI-07 | Dead bodies | Kill an enemy standing between another enemy and the player (LOS ON) | Dead enemy's colliders are off, so it no longer blocks LOS or movement | P2 |
| MULTI-08 | Two players | Two Player-tagged objects | Each enemy picks one (`FindWithTag` returns one; which one is not defined). Use Inspector targets for deterministic tests | P2 |
| MULTI-09 | Perf: 50+ enemies | 50 and 100 enemies, mix of Idle (out of range), Chase and Attack, LOS ON and OFF, Development build, Profiler Deep Profile off | **GC Alloc = 0 B** in `EnemyAI.Update` and `EnemyAI.FixedUpdate` over 600 steady-state frames (no deaths). Record total EnemyAI CPU ms per frame (proposed budget: < 0.5 ms for 50 on desktop). Allocation is allowed only at death (`GetComponentsInChildren`) and on the first invocation of each UnityEvent. If an allocation shows only in the Editor (for example at attack resolution against a target without `IDamageable`), re-measure in the build before filing | P0 |
| MULTI-10 | Perf: no target | 50 enemies, no Player tag object | `FindWithTag` about 50 calls per second total, 0 B GC per frame. Note: all enemies search on the same frame (spike every 1.0 s); record its size | P1 |
| MULTI-11 | Mass death | Kill 50 enemies on the same frame | 50 × `OnDeath`, one-off allocation spike only, all destroyed 3.0 s later on the same frame. No exceptions | P1 |

### 3.2 Player escaping mid-attack

| ID | Case | Steps | Expected result | Pri |
|---|---|---|---|---|
| ESC-01 | Leaves range during wind-up | Wind-up starts with player at 1.0 u. Player walks away at 4 u/s at t = 0.1 s | Distance at 0.5 s ≈ 2.6 u → **miss**: `OnAttackMissed` ×1, no damage, `CooldownRemaining` = 1.5, Chase. The enemy did not move during the wind-up | P0 |
| ESC-02 | Leaves and re-enters within the wind-up | Out to 2.0 u at 0.1 s, back to 1.0 u at 0.45 s | **Hit** (resolved once, at the end). This is the spec; flag to design only if it looks unfair in playtest | P0 |
| ESC-03 | Teleport out | Teleport player to 10 u at 0.2 s | Miss at 0.5 s. Next frame in Chase toward 10 u (still < 12) | P0 |
| ESC-04 | Teleport beyond Lose-Sight during wind-up | Teleport player to 20 u at 0.2 s | The enemy stays in Attack until 0.5 s (lose-sight is not checked during the wind-up), resolves as a **miss** (cooldown 1.5 starts), then Chase → Idle on the next frame. Events: `OnAttackMissed`, `OnStateChanged(Attack, Chase)`, `OnStateChanged(Chase, Idle)`, `OnLostTarget`, each ×1 | P0 |
| ESC-05 | Teleport in at the last moment | Player at 1.6 u through the wind-up, teleports to 1.0 u at 0.49 s | Hit | P1 |
| ESC-06 | Deactivated or destroyed mid wind-up | `SetActive(false)` at 0.3 s (then repeat with `Destroy`) | Next frame: Attack → Idle. `OnStateChanged(Attack, Idle)` ×1, `OnLostTarget` ×1. **No** hit, **no** miss, **no** cooldown. See CR-12 | P0 |
| ESC-07 | Re-spawn after ESC-06 | New Player-tagged object spawned at 1.0 u right after ESC-06 | Acquired on the next tag search (searchTimer is reset to 0, so the next frame), Idle → Chase → Attack with **no** cooldown. Flag to design (CR-12) | P1 |
| ESC-08 | Strafe at the edge | Player orbits at 1.45 to 1.55 u during many wind-ups | Each wind-up resolves exactly once. No double events | P1 |
| ESC-09 | Escape speed sanity | Player at 4 u/s directly away, starting at 5 u, cooldown running | Enemy never re-enters attack range. Gives up at about 14 s (distance > 12) | P1 |

### 3.3 Cooldown timing

| ID | Case | Steps | Expected result | Pri |
|---|---|---|---|---|
| CDT-01 | Ticks in Chase | Hit, then the player stays at 3 u | `CooldownRemaining` falls by `Time.deltaTime` every frame and reaches 0 at 1.5 s (+1f) | P0 |
| CDT-02 | Ticks in Idle | Hit, then teleport the player to 20 u (Idle) | Keeps ticking in Idle. It is 0 at 1.5 s. Teleport back to 1.0 u at 2.0 s → Idle → Chase → Attack starts at once (no fresh cooldown) | P0 |
| CDT-03 | Boundary 1.5 s | Player at 1.0 u, 60 fps fixed | Next wind-up starts on the first frame where the time since the resolve frame is ≥ 1.5 s. Never earlier (count frames: ≥ 90 frames at 60 fps) | P0 |
| CDT-04 | Full cycle timing | Player stationary at 1.0 u, 10 cycles | Wind-up start to next wind-up start = **2.0 s** (0.5 + 1.5), +2f max. 10 cycles in 20.0 to 20.4 s at 60 fps. About 5 DPS against the player (10 dmg / 2.0 s) | P0 |
| CDT-05 | Hit and miss both start it | Alternate hit and miss (player steps in and out) | After every resolution `CooldownRemaining` = 1.5, regardless of the outcome | P0 |
| CDT-06 | Low frame rate | targetFrameRate 15 and 30 | Wind-up 0.5 s (+1f: ≤ 0.567 s at 15 fps). Cooldown 1.5 s (+1f). No double resolution. Movement does not overshoot the stopping distance (A3/A2) | P1 |
| CDT-07 | High frame rate | 144 fps and uncapped | Same timings within +1f. Movement speed still 3.5 u/s | P1 |
| CDT-08 | Hitch | Insert a 300 ms `Thread.Sleep` mid wind-up and mid cooldown | Timers advance by the capped delta (`Time.maximumDeltaTime`, 0.333 s default). The wind-up resolves exactly once | P2 |
| CDT-09 | timeScale = 0 | Pause mid wind-up and mid cooldown for 5 s | No progress in wind-up, cooldown, LOS grace, aggro, wander, corpse timer. No movement or turning (A modes: dt = 0; B/C modes: no FixedUpdate). Record: transitions can still fire with dt = 0 if the target moves during pause or the enemy is damaged (for example damage aggro). Confirm with design whether that is acceptable | P0 |
| CDT-10 | timeScale = 0.5 | Full attack cycle | Wind-up 1.0 s real time, cooldown 3.0 s real time, move 1.75 u per real second | P1 |
| CDT-11 | timeScale = 2 | Full attack cycle | Wind-up 0.25 s real, cooldown 0.75 s real. B/C modes: physics steps double; speed per game second unchanged | P1 |
| CDT-12 | Frozen in Dead | Kill with 1.0 s cooldown remaining | `CooldownRemaining` stays 1.0 until destroyed | P1 |
| CDT-13 | Disabled component | Disable `EnemyAI` for 3 s with 1.5 s cooldown | Cooldown does **not** tick while disabled (no `Update`). Record; disabled is not a GDD state | P2 |

### 3.4 Null-reference and lifetime risks

Code walk: every place a null, destroyed or disabled object can be reached, and the test for it.

| ID | Code location | Risk | Steps | Expected result | Pri |
|---|---|---|---|---|---|
| NULL-01 | `AcquireTarget` → `GameObject.FindWithTag` | Tag `Player` not defined in the Tag Manager (throws `UnityException`) | Remove the tag, play | Exactly one `LogError` per enemy ("tag 'Player' is not defined"). No more searches, no exception spam, Idle forever. `SetTarget(x)` still works | P0 |
| NULL-02 | `AcquireTarget` | `playerTag` empty string | Clear the field | No search, no exception. Note: also no warning (silent), see CR-16 | P2 |
| NULL-03 | `AcquireTarget` | No target in scene | Play 60 s | Idle, 0 exceptions, search about once per second | P0 |
| NULL-04 | `UpdateTargetAcquisition`, `HasUsableTarget`, `IsUsable` | Target destroyed mid-chase | `Destroy(player)` | Idle next frame, `OnLostTarget` ×1, 0 exceptions. Also check `Target` returns null (not a destroyed object) | P0 |
| NULL-05 | `UpdateAttack` | Target destroyed mid wind-up | Destroy at 0.3 s | Idle, no resolution, 0 exceptions | P0 |
| NULL-06 | `ResolveAttack` → `victim.GetComponentInParent<IDamageable>()` | Target without `IDamageable` | ATK-08 | No exception; hit still counts | P0 |
| NULL-07 | `ResolveAttack` → `damageable.TakeDamage` → `OnAttackHit(victim, …)` | Player's `TakeDamage` calls `DestroyImmediate(player)` or `SetActive(false)` | Lethal hit on the player | `Destroy`: OK. `SetActive(false)`: `OnAttackHit` fires, then Chase → Idle next frame with `OnLostTarget`. `DestroyImmediate`: `OnAttackHit` receives a destroyed Transform; listeners must null-check. Record | P1 |
| NULL-08 | `ResolveAttack` → `damageable.TakeDamage` | Player's `TakeDamage` throws | Make `QATarget.TakeDamage` throw | **Expected by spec:** one hit, then cooldown. **Code today:** the enemy stays in Attack and resolves again every frame (CR-01) | P0 |
| NULL-09 | `ResolveAttack` → `ReferenceEquals(damageable, this)` | Target is the enemy itself or its child (enemy tagged Player by mistake) | Tag the enemy `Player`, no other player | No self-damage. Record that `OnAttackHit` fires against itself every 2.0 s | P2 |
| NULL-10 | `EyePosition` | `eyePoint` empty | Play with LOS ON | Ray starts at the pivot; no exception. Check the false-block risk with the floor (CR-03) | P1 |
| NULL-11 | `EyePosition` | `eyePoint` destroyed at runtime | Destroy the eye child mid-chase | Falls back to the pivot; no exception | P1 |
| NULL-12 | `ResolveMotionMode` | No Rigidbody / Rigidbody2D | A3/A2 | Transform mode, works | P0 |
| NULL-13 | `ResolveMotionMode` | `Rigidbody2D` on an `XZ_3D` enemy | Play | One `LogWarning` per enemy at Awake. Transform mode used | P1 |
| NULL-14 | `GetBodyPosition`, `MoveBody`, `FaceDirection` (body3D/body2D cached in Awake) | Rigidbody **removed** at runtime | `Destroy(GetComponent<Rigidbody>())` mid-chase | **Code today:** `MissingReferenceException` every FixedUpdate (CR-10). Record | P2 |
| NULL-15 | `ResolveMotionMode` | Rigidbody **added** at runtime after Awake | `AddComponent<Rigidbody>()` | Stays in Transform mode and moves the Transform of a physics body (CR-10). Record | P2 |
| NULL-16 | UnityEvent fields | UnityEvents unassigned, or with a persistent listener whose target object is deleted ("Missing") | Run the scripted run | No exceptions. Unity skips calls whose target object is destroyed | P0 |
| NULL-17 | C# events | Subscriber is a destroyed MonoBehaviour that did not unsubscribe | Subscribe, destroy the subscriber, trigger events | The C# delegate still runs. If it touches Unity API, a `MissingReferenceException` propagates into EnemyAI (see CR-01/CR-02 for the effect) | P1 |
| NULL-18 | `ChangeState`, `ResolveAttack`, `TakeDamage` | **Listener throws** | `QAListenerTraps.Throw` on each event in turn | Record behaviour per event. Known: `OnAttackHit` / `OnAttackMissed` throw → repeated resolution every frame (CR-01). `OnDamaged` throw → lethal hit does not kill (CR-02). `OnStateChanged` throw → state-specific event (OnDetected, OnAttackWindup, OnLostTarget, OnDeath) skipped (CR-02) | P0 |
| NULL-19 | `ChangeState` re-entrancy guard (`if (currentState != next) return`) | Listener changes state inside a callback | (a) `OnStateChanged(Idle, Chase)` listener calls `SetTarget(null)`. (b) `OnAttackWindup` listener deals lethal damage. (c) `OnDetected` listener deals lethal damage. (d) `OnDamaged` listener deals lethal damage | (a) Idle, `OnLostTarget` ×1, `OnDetected` not fired. (b)(c)(d) Dead, `OnDeath` ×1. **Check the C# event after the UnityEvent:** with the trap on the UnityEvent, the C# `OnAttackWindup`/`OnDetected`/`OnDamaged` still fires after `OnDeath` (CR-04) | P1 |
| NULL-20 | `ChangeState`, `EnterDead` | Listener destroys the enemy inside a callback | `Destroy(enemy.gameObject)` in `OnDetected`, `OnAttackWindup`, `OnAttackHit`, `OnDeath` | `Destroy` is deferred: the current call completes and no exceptions. If the enemy was in Attack, `OnDisable` fires `OnStateChanged(Attack, Chase)` during destruction (CR-05). `DestroyImmediate` inside a callback is **unsupported**; record the exception and document it | P1 |
| NULL-21 | `ResolveAttack` | Enemy dies inside its own resolution (thorns: player's `TakeDamage` deals lethal damage back) | Thorns `QATarget` | Dead, `OnDeath` ×1, then `OnAttackHit` still fires after `OnDeath` (CR-04). No further transitions. Record | P1 |
| NULL-22 | `TakeDamage` | Damage while Dead | DTH-03 | Ignored, no events | P0 |
| NULL-23 | `TakeDamage` | Damage before `Awake` (enemy instantiated inactive or pooled inactive) | `Instantiate` inactive, call `TakeDamage(1)`, then activate | **Code today:** dies at once (health field is 0 before Awake), and after activation it stays Dead with 100 HP (CR-06). Record | P2 |
| NULL-24 | `TakeDamage` | `TakeDamage(NaN)` | Harness | **Code today:** health becomes NaN and the enemy can never die (CR-07) | P2 |
| NULL-25 | `TakeDamage` | `source` null | `TakeDamage(10, null)` | Works. `LastDamageSource` null | P1 |
| NULL-26 | `SetTarget` | Called before Start, on an inactive target, or while Dead | Each case | Before Start: kept and used. Inactive: drops the current target, tag search resumes. Dead: only stores the field; no state change | P1 |
| NULL-27 | `OnValidate` | Edit mode, prefab asset, prefab mode, multi-select edit, domain reload | Change values in each | Only clamps run (guarded by `initialized`). No exceptions, no prefab overrides unless a value was actually clamped | P1 |
| NULL-28 | `OnValidate` | Play Mode Inspector edits | Change Plane, Max Health (down), add a Rigidbody, then touch any field | Motion mode re-resolved. `CurrentHealth` clamped to the new max. Warning repeats for XZ + Rigidbody2D (expected) | P2 |
| NULL-29 | `OnDrawGizmosSelected` | Edit mode, target missing | Select enemy | No exceptions | P2 |
| NULL-30 | `EnterDead` | Enemy with inactive child colliders | Kill, then activate the child | Inactive children are not found by `GetComponentsInChildren`, so their colliders come back enabled. Record | P2 |

### 3.5 Other edge cases

| ID | Case | Steps | Expected result | Pri |
|---|---|---|---|---|
| OTH-01 | 3D height ignored | Player on a 5 u high platform, planar 1.0 u from the enemy | Enemy detects, holds at 1.2 u planar under the platform, attacks and **hits** (Y is ignored by spec). Flag to design if unwanted | P1 |
| OTH-02 | 2D Z ignored | Player at z = −10 in 2D | Behaves as if z were equal; enemy Z unchanged | P1 |
| OTH-03 | 2D sprite flip | XY_2D, Flip ON | Player crosses from right to left of the enemy | `localScale.x` sign flips at once (no turn speed), magnitude kept. Rotation unchanged. No flip while the target is within 0.01 u in X (directly above/below). Child `eyePoint` mirrors with the flip | P0 |
| OTH-04 | 2D rotate | XY_2D, Flip OFF | Player circles the enemy | `transform.right` tracks the target at 360 deg/s. Sprite is upside down when facing left (by spec: rotation only). Flag to art | P1 |
| OTH-05 | Damage aggro, near | Idle, player at 20 u stationary | `TakeDamage(10)` | Chase. Reaches 12 u after (20 − 12)/3.5 ≈ **2.29 s** (< 3.0 s), aggro clears, chase continues to 1.2 u at ≈ 5.37 s. No `OnLostTarget` | P0 |
| OTH-06 | Damage aggro, far | Idle, player at 25 u stationary | `TakeDamage(10)` | Chase for **3.0 s** (+1f): the enemy closes to about 14.5 u, then Chase → Idle and `OnLostTarget` ×1 | P0 |
| OTH-07 | Damage aggro duration = 0 | `damageAggroDuration` = 0, player at 20 u | `TakeDamage(10)` | Chase, then Idle on the **next frame** (`OnDetected` and `OnLostTarget` one frame apart). This is the literal GDD rule and breaks the "never flickers" pillar; it is why the extra stat exists | P1 |
| OTH-08 | Aggro re-hit | As OTH-06; hit again every 2 s | Each hit while Idle re-aggroes for 3 s. Each hit while still in Chase does **not** extend the timer | P1 |
| OTH-09 | Aggro vs LOS | LOS ON, wall between, player at 20 u | Damage | Chase. Gives up after LOS blocked > 2.0 s (+LOS); the aggro timer does not suppress LOS give-up | P1 |
| OTH-10 | LOS on, obstacles | LOS ON, `Obstacle` mask. Wall types: thin box, MeshCollider, trigger collider, wall on a layer not in the mask | Only non-trigger colliders on masked layers block. Triggers and other layers do not. Enemy's own colliders and the target's colliders never block (including a collider on the target's parent, e.g. an XR rig root) | P0 |
| OTH-11 | LOS floor false-block | LOS ON, **default** mask (Default), floor on Default, no eyePoint, pivots at the feet; also bumpy terrain | Approach to 5 u | Record whether the floor or terrain blocks the ray (enemy never detects or gives up after 2 s). See CR-03 | P1 |
| OTH-12 | LOS with many colliders | Target with 10 child colliders on a masked layer, enemy with 4, wall between | Wall must block. **Risk:** the 8-hit buffer fills with self/target hits and the wall is missed (CR-09) | P2 |
| OTH-13 | LOS 2D | XY_2D, `Physics2D.queriesStartInColliders` ON | Wall on/off | Same as OTH-10 with 2D colliders; the enemy's own collider at the start point is ignored | P0 |
| OTH-14 | Wander leash | Wander. Lure the enemy 20 u from spawn, then escape (Idle) | It walks back toward the spawn area leg by leg. Each leg is capped by the stuck guard of 2 × 3.0 / 1.5 + 1 = **5.0 s** (7.5 u at 1.5 u/s), with 2 to 4 s pauses between. Ends wandering within 3.0 u of spawn | P1 |
| OTH-15 | Wander stuck guard | Wander point placed behind a wall (C3/C2) | Walk | Gives up after 5.0 s (+1f), pauses 2 to 4 s, picks a new point. Never stuck for longer | P1 |
| OTH-16 | Wander zero values | Radius 0; pause min = max = 0 | Run 30 s | No exceptions, no NaN, no visible jitter beyond facing | P2 |
| OTH-17 | Disable mid wind-up | Attack at 0.25 s | `enabled = false`, wait 1 s, `enabled = true` | On disable: `OnStateChanged(Attack, Chase)` ×1, no hit or miss, no damage, cooldown unchanged (no cooldown starts). On enable (player still at 1.0 u): next frame Chase → Attack, `OnAttackWindup(0.5)` again. Flag for design (CR-14) | P0 |
| OTH-18 | Deactivate GameObject mid wind-up | Same with `SetActive(false/true)` | Same as OTH-17 | P1 |
| OTH-19 | Disabled but damaged | `enabled = false`, Idle, target known | `TakeDamage(10)`; then lethal | Damage still applies; state goes to Chase while disabled. Lethal → Dead, `OnDeath`, corpse destroyed after 3 s even while disabled | P2 |
| OTH-20 | Scene reload | Reload mid-chase and mid wind-up, 10 times | No exceptions (including from `OnDisable` events during unload, CR-05), no duplicated C# subscriptions, enemy count and memory stable (Memory Profiler snapshot 1 vs 10) | P0 |
| OTH-21 | DontDestroyOnLoad player | Player persists across reload | Enemies in the new scene acquire it on Start | P1 |
| OTH-22 | Rigidbody dynamic behaviour | C3 and C2 | Chase on a slope, be pushed by another body, fall off a ledge | Gravity still applies (C3). The enemy does not tip over (rotation frozen X/Z). Record any jitter from `MovePosition` on dynamic bodies | P1 |
| OTH-23 | 2D side-view | XY_2D with Rigidbody2D Dynamic, gravity 1, player on a ledge above | Chase | Record: the enemy moves straight toward the player in XY, so it rises off the ground. See CR-15 | P2 |
| OTH-24 | Interpolation | B3 with Interpolate, 144 fps | Chase | Smooth motion; distance checks (transform) and movement (body) agree within 0.05 u | P2 |
| OTH-25 | Unity 6 parity | Run all P0 in Unity 6 | Same results as 2021.3. No obsolete-API warnings | P0 |

---

## 4. Code review findings

Severity: **High** (gameplay-breaking, reachable in normal development), **Medium** (wrong behaviour in plausible conditions), **Low** (edge case or minor spec deviation), **Info** (needs a design decision or doc update; not a code defect).

> **Status update (in-sprint fix):** CR-01, CR-02 and CR-07 were patched in `02-EnemyAI.cs` after this review. `ResolveAttack()`, `TakeDamage()` and `ChangeState()` now put external calls inside `try/finally`, so the state transition (leave Attack, die at 0 HP, fire the state-specific event such as `OnDeath`) always runs. A listener exception still shows in the Console, but it no longer corrupts the state machine. `TakeDamage` now rejects NaN with `!(amount > 0f)`. Mark these **Fixed — pending verification** and re-run NULL-08, NULL-18 and NULL-24 in Unity. In the case tables, the "Code today" notes for those rows describe the pre-fix behaviour. All other findings are still open.

| ID | Sev | Location | Finding | Test | Suggested fix |
|---|---|---|---|---|---|
| CR-01 | **High** | `ResolveAttack()` | Damage is applied and `cooldownRemaining` set **before** the hit/miss events, and `ChangeState(Chase)` runs **after** them. If the target's `TakeDamage`, or any `OnAttackHit` / `OnAttackMissed` listener (UnityEvent or C#), throws, the method exits with the state still Attack and `windupRemaining = 0`. Next frame `UpdateAttack` decrements below 0 and calls `ResolveAttack` again. While the player stays in range, the enemy deals 10 damage **every frame** (about 600 HP/s at 60 fps), with no telegraph and no cooldown. A null reference in an Inspector-wired VFX/SFX listener is enough to trigger it | NULL-08, NULL-18 | Commit state first (set `currentState`/run `ChangeState(Chase)` or a "resolved" flag) before calling external code, or wrap target and listener calls in try/catch with `Debug.LogException` |
| CR-02 | Medium | `TakeDamage()`, `ChangeState()` | Same root cause. `OnDamaged` is invoked before the death check: if a listener throws, a lethal hit leaves the enemy alive at 0 HP (immortal if the listener always throws, because health stays 0). In `ChangeState`, state is committed and `EnterState` has run before `OnStateChanged`; a throwing listener skips `OnDetected` / `OnLostTarget` / `OnAttackWindup` / `OnDeath` (for Dead: colliders off, destroy scheduled, but no `OnDeath`, so no score) | NULL-18 | Run the death check before notifying, or isolate listener exceptions |
| CR-03 | Medium (risk) | Defaults: `obstacleLayers = 1`, `EyePosition`, `CheckLineOfSight()` | With LOS on and the default config, the ray runs from the enemy pivot (often at the feet when `eyePoint` is empty) to the target pivot (also often at the feet) against the **Default** layer. Floors, terrain and other enemies are usually on Default. Result: false blocks, so the enemy never detects, or gives up after 2.0 s. In a crowd, enemies behind other enemies cycle Idle → Chase (`OnLostTarget` / `OnDetected` spam) | OTH-11, MULTI-06 | Default `obstacleLayers` to Nothing (force a choice) or document a required Obstacle layer. Make `eyePoint` required when LOS is on, or offset the eye. Consider a target aim offset |
| CR-04 | Low | `ChangeState()` (event switch), `TakeDamage()`, `ResolveAttack()` | Re-entrancy is checked only once, after `OnStateChanged`. Each UnityEvent → C# event pair is not re-checked. If a UnityEvent listener kills the enemy, the matching C# event still fires **after** `OnDeath`: C# `OnDetected`, `OnAttackWindup` or `OnLostTarget` on a dead enemy, and C# `OnDamaged` after death (GDD: "not when Dead"). In `ResolveAttack`, a thorns-style reflect that kills the enemy inside the target's `TakeDamage` makes `OnAttackHit` fire after `OnDeath` | NULL-19, NULL-21 | Re-check `currentState` between the UnityEvent and C# invocations, and after `damageable.TakeDamage` |
| CR-05 | Low | `OnDisable()` | `OnDisable` also runs on `Destroy` and on scene unload. An enemy in Attack then fires `OnStateChanged(Attack, Chase)` during teardown, when listeners (UI, managers) may already be destroyed. C# subscribers can throw `MissingReferenceException` during scene changes | OTH-20, NULL-20 | Cancel the wind-up silently (reset fields without events) or skip events when the object or scene is being torn down |
| CR-06 | Low | `TakeDamage()` / `Awake()` | `currentHealth` is only set in `Awake`. Damage to an instance that has never been active (instantiated inactive, pooled) sees health 0 and kills it at once. After activation, `Awake` sets health to 100 but the state stays Dead | NULL-23 | Initialise `currentHealth` on the field or lazily; ignore damage until initialised |
| CR-07 | Low | `TakeDamage()` | `amount <= 0f` lets NaN through. `Mathf.Max(0f, NaN)` returns NaN, so `currentHealth` becomes NaN and `<= 0` is never true again: the enemy can't die | NULL-24 | Use `if (!(amount > 0f)) return;` or `float.IsNaN` check |
| CR-08 | Low (spec) | `UpdateTargetAcquisition()` | GDD: the Inspector target takes priority. If the Inspector target is inactive when acquisition runs and a Player-tagged object is found, the enemy keeps the tag target even after the Inspector target becomes active again (the method returns early while any target is usable) | TGT-01 variant: Inspector target inactive at Start, activate it at 3 s | While holding a tag-found target, keep checking `IsUsable(target)` and switch to it |
| CR-09 | Low | `CheckLineOfSight()`, `IsSelfOrTarget()` | (a) Only 8 hits are kept (`MaxLineOfSightHits`). In 3D `RaycastNonAlloc` results are unordered; if 8 or more self/target colliders on masked layers fill the buffer, the obstacle is missed and LOS reads clear. (b) `currentTarget.IsChildOf(hit)` ignores **any** collider on an ancestor of the target, so if the player is parented under a level root or moving platform that has colliders, those colliders never block LOS | OTH-12, OTH-10 | Larger buffer or a first-hit query with self/target layers excluded from the mask. Limit the ancestor exception to the target's own rig root |
| CR-10 | Low | `ResolveMotionMode()` (Awake only in builds) | Rigidbody references are cached once. Removing the body at runtime gives a `MissingReferenceException` every FixedUpdate (`GetBodyPosition`). Adding one later leaves the enemy in Transform mode, moving a physics body by its Transform. `OnValidate` re-resolves only in the Editor | NULL-14, NULL-15 | Document "body must exist at Awake", or re-resolve when a cached body is Unity-null |
| CR-11 | **Info (design sign-off)** | `damageAggroDuration` (3.0 s), `TakeDamage()`, `UpdateChase()` | Not in the GDD. After damage aggro from Idle, the "distance > Lose-Sight → Idle" rule is suspended for up to 3.0 s or until the target comes within 12 u. Without it, the GDD rule makes the enemy flicker Chase → Idle on the next frame when hit from beyond 12 u (OTH-07), which breaks pillar 1. The fix looks right, but it changes a spec transition and adds a stat, so design must approve the value and add it to the GDD §3 table and §4 transition table | OTH-05 to OTH-09 | Design to sign off and update the GDD |
| CR-12 | Info (spec gap) | `UpdateAttack()` / `LoseTarget()`; `ChangeState()` Idle case | (a) `OnLostTarget` also fires on **Attack → Idle**. The GDD event table says "Chase → Idle", while the transition table has "Chase / Attack → Idle". (b) When the target is lost mid wind-up, there is no hit/miss event and no cooldown. A respawned or re-acquired target in range can be attacked at once (ESC-07). GDD is silent on both | ESC-06, ESC-07 | Design to confirm; update the GDD event table |
| CR-13 | Low (spec) | Class name; `EnemyPlane` | GDD names the component `EnemyChaser` and the enum `Plane`; code uses `EnemyAI` and `EnemyPlane` (the enum rename is documented and justified: it avoids `UnityEngine.Plane`). `IDamageable`, `EnemyState`, `IdleBehavior`, `EnemyPlane` are in the global namespace and may collide with types already in the project | INIT-01 | Align GDD and code names; consider a namespace |
| CR-14 | Info (spec gap) | `OnDisable()` | Disabling mid wind-up cancels the attack with no cooldown (like death). On re-enable the enemy can start a new wind-up at once. A future stun or cutscene system that toggles the component could cancel and restart attacks. Cooldown also does not tick while disabled. GDD does not define either | OTH-17, CDT-13 | Design to confirm the intended behaviour |
| CR-15 | Info | Movement in `XY_2D` | Movement is a straight line in X and Y. With a Dynamic Rigidbody2D and gravity (side-view 2D), `MovePosition` drives the enemy up toward a player above it. Correct for top-down 2D; the GDD does not say whether side-view is supported | OTH-23 | Design to state "XY_2D = top-down only" in the GDD |
| CR-16 | Info | `AcquireTarget()` | Empty `playerTag` silently disables the search (no warning). After an undefined-tag error, `tagSearchFailed` is permanent for that instance, so fixing the tag at runtime has no effect | NULL-01, NULL-02 | Log a warning for an empty tag; acceptable otherwise |

Checked and **not** a finding: hysteresis and clamps match the GDD; cooldown ticks in all non-Dead states and is never reset by state changes; the wind-up resolves exactly once with a fresh LOS cast; death mid wind-up cancels with no event and no cooldown; `OnDeath` is guarded against double death; Dead ignores damage; movement cannot overshoot the stopping distance and avoids divide-by-zero; no per-frame allocations seen in `Update`/`FixedUpdate` on code reading (to be confirmed by MULTI-09); no Unity 6 renamed APIs (`velocity`, `drag`, `isKinematic` on 2D) are used.

---

## 5. Exit criteria and sign-off checklist

**Functional**
- [ ] 100% of P0 cases pass on **Unity 2021.3 LTS and Unity 6**, in both scenes, on all six motion setups (A3, B3, C3, A2, B2, C2).
- [ ] ≥ 95% of P1 cases pass; each failure has a ticket, and each waiver has a written reason.
- [ ] P2 cases run at least once on A3 and A2; results recorded.
- [ ] Every row of the GDD transition table and every event in GDD §5 has a passing case (traceability table 2.11 complete).
- [ ] Event counts from `QAProbe` match the expected counts for the scripted 10-minute run; UnityEvent and C# logs are identical.

**Stability and performance**
- [ ] 0 exceptions and 0 unexpected errors or warnings in a 30-minute soak (10 enemies, random player movement, deaths and respawns, 5 scene reloads), both Unity versions.
- [ ] Profiler (Development build): **0 B GC Alloc** in `EnemyAI.Update` and `EnemyAI.FixedUpdate` over 600 steady-state frames with 50 enemies (MULTI-09); EnemyAI CPU time within the agreed budget.
- [ ] No memory growth across 10 scene reloads (OTH-20).

**Code review**
- [ ] CR-01 (High) fixed and NULL-08 / NULL-18 re-tested.
- [ ] CR-02 and CR-03 (Medium) fixed, or accepted by the lead with a documented content rule (for CR-03: required Obstacle layer and `eyePoint` when LOS is on).
- [ ] Low findings (CR-04 to CR-10, CR-13) fixed or ticketed for a later sprint.

**Design sign-off (blocking)**
- [ ] CR-11: `damageAggroDuration` (3.0 s) approved or changed, and added to GDD §3 and §4.
- [ ] CR-12: `OnLostTarget` on Attack → Idle, and "target lost mid wind-up = no miss, no cooldown", confirmed; GDD event table updated.
- [ ] CR-14: disable/re-enable mid wind-up behaviour confirmed.
- [ ] CR-15: XY_2D scope (top-down only) stated in the GDD.
- [ ] CDT-09: behaviour at `Time.timeScale = 0` (transitions can still fire) accepted.
- [ ] Component name (`EnemyAI` vs `EnemyChaser`) agreed and the GDD updated.

**Hand-off**
- [ ] Content setup rules published for art and level design: combined collider radii < Attack Range (CHS-11); 2D art faces +X; 3D Rigidbody rotation X/Z frozen; Rigidbody present at Awake; top-down 2D uses gravity scale 0.
- [ ] Test results (pass/fail per case, Unity version, setup, build) attached to the sprint ticket. QA sign-off: ____________  Date: ________
