# Enemy AI: Chaser. Game Design Document

**Version:** 1.0  |  **Owner:** Game Design  |  **Audience:** Programming, UI/UX, Audio, QA
**Target:** Unity 6, new Input System project (XR/AR). The component must not depend on XR or input code.

---

## 1. Overview

The Chaser is a single, reusable enemy component that notices the player, closes the distance, and makes a melee attack with a clear warning before it hits. It is built as one drop-in MonoBehaviour (`EnemyChaser`) that works in both 3D and 2D projects. It does not need a particular Rigidbody setup, navigation system, or animation rig. Every tunable value is exposed in the Inspector, and every gameplay moment fires a named event, so art and audio can attach to it without code changes.

**Design pillars**
1. **Readable:** Every attack is telegraphed. If the player moves out of range during the wind-up, the attack always misses. The enemy never flickers between states.
2. **Drop-in:** One component, sensible defaults, works in 3D (XZ plane) or 2D (XY plane), with or without a Rigidbody.
3. **Hookable:** All feedback (VFX, SFX, UI, animation) is driven by public events. There is no hard-coded presentation.

---

## 2. Behavior Description

- **Finding the player:** An Inspector `Target` (Transform) reference takes priority. If it is empty, the enemy finds the GameObject tagged `Player` on Start and retries every **1.0 s** until it finds one. If the target is destroyed or deactivated, the enemy returns to Idle.
- **Plane setting (`Plane` enum):**
  - `XZ_3D` (default): All distance and direction maths ignores Y. The enemy turns around world Y so that its `transform.forward` faces the target.
  - `XY_2D`: All maths ignores Z. The enemy faces the target by rotating around Z so that its `transform.right` points at the target. If **Flip Sprite Instead Of Rotating** is enabled (default ON in 2D), it flips `localScale.x` instead of rotating.
- **Movement (Rigidbody-agnostic):** The component detects what is attached and moves accordingly:
  - `Rigidbody`: `MovePosition` / `MoveRotation` in FixedUpdate.
  - `Rigidbody2D`: `MovePosition` / `MoveRotation` in FixedUpdate.
  - Neither: the Transform is moved directly in Update.

  Movement is a straight line toward the target on the chosen plane. The enemy never changes its position on the ignored axis (Y in 3D, Z in 2D), except through the Rigidbody's own gravity.
- **Noticing:** The enemy detects the player when the planar distance is ≤ **Detection Range** and, if line of sight is required, there is a clear line.
- **Line of sight (optional, default OFF):** When **Require Line Of Sight** is ON, the enemy casts a ray (Physics or Physics2D, depending on the plane) from its eye point to the target against the **Obstacle Layers** mask. It checks every **0.2 s**.
- **Pursuing:** The enemy moves toward the player at Move Speed and turns at Turn Speed. It stops at **Stopping Distance** and holds there, facing the player.
- **Attacking:** When the player is in Attack Range and the cooldown is ready, the enemy stops, winds up (telegraph), and then resolves the hit (see the wind-up rule in §4).
- **Losing interest (hysteresis):** Once chasing, the enemy gives up only when the distance is > **Lose-Sight Range**. Because Lose-Sight Range is larger than Detection Range, the enemy cannot flicker between Idle and Chase at the edge of detection. If line of sight is required, the enemy also gives up after the line of sight has been blocked continuously for **LOS Grace Time**.
- **Aggro on damage:** If the enemy is damaged while Idle and a target is known, it enters Chase immediately, whatever the range.

---

## 3. Stats (Inspector defaults)

Units are Unity world units (u). 1 u = 1 m in 3D. For 2D, re-tune these to the project's pixels-per-unit scale.

| Stat | Default | Unit | Notes |
|---|---|---|---|
| Max Health | 100 | HP | The enemy dies at ≤ 0. |
| Detection Range | 8.0 | u | Distance at which Idle → Chase. |
| Lose-Sight Range | 12.0 | u | Must be > Detection Range. The setter clamps it to ≥ Detection Range + 1. |
| Move Speed (chase) | 3.5 | u/s | Player walk speed is assumed to be about 4 u/s, so the player can escape. |
| Turn Speed | 360 | deg/s | Applies in every state except Dead. |
| Stopping Distance | 1.2 | u | Must be < Attack Range. |
| Attack Range | 1.5 | u | Checked when the attack starts and again when the wind-up ends. |
| Attack Damage | 10 | HP | Delivered through `IDamageable.TakeDamage`. |
| Attack Cooldown | 1.5 | s | Starts when an attack resolves, whether it hit or missed. |
| Attack Wind-up | 0.5 | s | The telegraph. The enemy cannot move during it but can still turn. |
| LOS Grace Time | 2.0 | s | Used only when line of sight is required. |
| Require Line Of Sight | false | bool | Optional. |
| Corpse Duration | 3.0 | s | Delay before the GameObject is destroyed after death. 0 = never destroy. |
| **Idle Behavior** | `StandStill` | enum | `StandStill` or `Wander`. |
| Wander Radius | 3.0 | u | Random point within this radius of the spawn point. Wander mode only. |
| Wander Speed | 1.5 | u/s | Wander mode only. |
| Wander Pause | 2–4 | s | Random wait after reaching each wander point. |

**Damage contract:** Define `IDamageable { void TakeDamage(float amount, GameObject source); }`. The enemy implements it. The enemy calls it on the target, looking on the target and its parents. If the target has no `IDamageable`, the hit still counts and `OnAttackHit` still fires.

---

## 4. States

Cooldown **ticks down in every state except Dead**. It is not paused or reset by changes of state.

### Idle
- **Entry:** Spawn, losing the target, or the target being destroyed.
- **Behaviour:** In `StandStill`, the enemy does not move. In `Wander`, it walks to a random point within Wander Radius of its spawn point and pauses for 2–4 s before picking the next point.
- **Exit:** To Chase when the player is detected (distance ≤ Detection Range, plus line of sight if required) or when the enemy is damaged.

### Chase
- **Entry:** From Idle on detection or damage, or from Attack after the attack resolves.
- **Behaviour:** Moves toward the target and stops at Stopping Distance. Always turns to face the target.
- **Exit:** To Attack when distance ≤ Attack Range, cooldown is ready, and line of sight is clear (if required). To Idle when distance > Lose-Sight Range, line of sight has been blocked for longer than LOS Grace Time, or the target is lost.

### Attack
- **Entry:** From Chase, as above. Fires `OnAttackWindup` at once.
- **Behaviour:** The enemy holds position for the Attack Wind-up (0.5 s) and keeps turning toward the target.
- **Wind-up rule:** The attack commits when it starts and is resolved once, when the wind-up ends:
  - **Hit:** The planar distance is ≤ Attack Range and line of sight is clear (if required). Damage is applied and `OnAttackHit` fires.
  - **Miss:** Any other case. No damage is applied and `OnAttackMissed` fires.

  Hit or miss, the cooldown starts. If the enemy dies during the wind-up, the attack is cancelled: no damage, no hit or miss event, no cooldown.
- **Exit:** To Chase right after the attack resolves. To Idle if the target is destroyed during the wind-up.

### Dead (terminal)
- **Entry:** Health ≤ 0, from any state.
- **Behaviour:** Movement, turning, attacks, and cooldown all stop. Further damage is ignored. `OnDeath` fires exactly once. The enemy disables its colliders and destroys itself after Corpse Duration (if that value is > 0).
- **Exit:** None.

### Transition table

| From | To | Condition |
|---|---|---|
| Idle | Chase | dist ≤ Detection Range AND (LOS clear OR LOS not required) |
| Idle | Chase | Enemy took damage and a target is known |
| Chase | Attack | dist ≤ Attack Range AND cooldown ready AND (LOS clear OR not required) |
| Chase | Idle | dist > Lose-Sight Range |
| Chase | Idle | LOS required AND LOS blocked for > LOS Grace Time |
| Chase / Attack | Idle | Target destroyed or inactive |
| Attack | Chase | Wind-up has ended and the attack resolved (hit or miss) |
| Any (not Dead) | Dead | Health ≤ 0 |

---

## 5. Hooks for Other Disciplines

Each hook is exposed as an Inspector-wireable `UnityEvent` and as a matching C# `event Action<...>` for code.

| Event | Payload | Fires when | Typical use |
|---|---|---|---|
| `OnDetected` | `Transform target` | Idle → Chase | Alert bark or "!" icon |
| `OnLostTarget` | none | Chase → Idle (because the target was lost) | "Huh?" bark, give-up animation |
| `OnStateChanged` | `EnemyState from, EnemyState to` | Any state change | Animator parameters, debug UI |
| `OnAttackWindup` | `float windupSeconds` | Attack wind-up starts | Telegraph VFX, wind-up SFX, flash |
| `OnAttackHit` | `Transform target, float damage` | A resolved attack hits | Impact SFX/VFX, screen shake |
| `OnAttackMissed` | none | A resolved attack misses | Whoosh SFX |
| `OnDamaged` | `float amount, float currentHealth` | The enemy takes damage (not when Dead) | Hit flash, hurt SFX, health bar |
| `OnDeath` | none | Health reaches ≤ 0 (fires once) | Death SFX/VFX, score, despawn |

Public read-only properties for UI and QA: `CurrentState`, `CurrentHealth`, `MaxHealth`, `CooldownRemaining`, `Target`.

**QA support:** Scene-view gizmos show Detection Range (yellow), Lose-Sight Range (grey), and Attack Range (red), drawn on the selected plane.

---

## 6. Out of Scope (this sprint)

- Pathfinding, NavMesh, and obstacle avoidance. Movement is a straight line only.
- Animation assets, Animator Controllers, models, sprites, VFX and SFX content. Only the hooks are in scope.
- Multiple attack types, ranged attacks, combos, stagger or knockback, and blocking.
- Group or flocking behaviour, separation between enemies, and spawning systems.
- Player health, player UI, and the player's own attack. The enemy only calls `IDamageable`.
- Networking or multiplayer, save/load, and difficulty scaling.
- XR- or AR-specific features such as plane detection and anchoring.
