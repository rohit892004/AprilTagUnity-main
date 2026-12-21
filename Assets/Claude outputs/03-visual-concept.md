# Chaser: Visual Direction Note

**Owner:** UI/UX Art  |  **Reads with:** 01-game-design-doc.md (§5 Hooks)  |  **Scope:** direction + hook-up only (assets are out of scope this sprint)

Rule of thumb: **every state change is carried by at least 3 channels at once: silhouette, brightness, motion.** Hue is a bonus, never the only cue.

---

## 1. Silhouette

**Shape language:** a top-heavy **wedge**. Merged head and torso (rounded triangle, point forward), one wide eye slit, two oversized forearm blades, short stubby legs. Circles mean calm and triangles mean threat, so the body moves between those two.

**Proportions (3D, 1 u = 1 m):** height ~1.4 u, width ~1.0 u, blades ~40% of height. The reach from blade tip to body centre should *look* like Attack Range (1.5 u). 2D: same ratios, side view, ~24 × 24 px at 16 PPU.

| State | Pose / silhouette change | Read at a glance |
|---|---|---|
| Idle | Upright, blades folded down and in, slow 0.5 Hz breathing bob | Tall rounded **teardrop** |
| Chase | Torso leans **20–25° forward**, blades swept back | Forward-pointing **arrow/wedge** |
| Attack wind-up | Leans **10° back**, one blade raised high and out to the side, body squashes 10% | Silhouette grows **~30% taller and wider**, with a new spike |
| Attack strike | 2-frame lunge, blade sweeps across the front | Wide horizontal smear |
| Damaged | 0.1 s squash (x 1.1, y 0.9) and a small recoil | A twitch |
| Dead | Collapses to a low, flat mound, blades splayed | **Horizontal** shape, no vertical mass |

Top-down/3/4 cameras: the raised blade must stick out **sideways** as well as up, so the wind-up still reads from above. Add a ground ring the size of Attack Range (see §4).

## 2. State Palette

Body base is always `#262A35` (dark slate). State colour goes on the **eye slit + blade edge emissive** and on the **outline/rim**.

| State | Emissive hex | HDR intensity | Motion cue | Eye shape |
|---|---|---|---|---|
| Idle | `#3F8FB8` cool blue | ×0.6 (dim) | slow breathe, 0.5 Hz | half-closed slit |
| Chase | `#F2A900` amber | ×1.5 (steady) | none, solid | fully open |
| Attack wind-up | `#FF3D8B` hot pink-red | ×1.5 → ×4 ramp | pulse 4 → 12 Hz, gets faster | narrowed and doubled ring |
| Attack hit | `#FFF3B0` hot white-yellow | ×6, 0.08 s | blade flash + impact burst | — |
| Damaged flash | `#FFFFFF` | full-body additive overlay 0.1 s | squash twitch | blink |
| Dead | `#4A4E57` body tint, emissive `#000000` | 0 | fades out over 0.3 s | closed (flat line) |

**Colour-blind safety:** Idle→Chase is a blue→amber change, which stays clear for protan/deutan players. Chase→Wind-up moves *away* from amber toward pink, and also gets brighter, pulses faster, and changes silhouette. Damaged and Hit are both near-white, so they are told apart by *where* they appear (whole body vs. blade/impact point only). Brightness steps (dim → steady → strobing → off) separate all states even in greyscale.

**Contrast (WCAG ratio):** body `#262A35` vs. light background `#F2F2F2` = **12.8:1** (good), but vs. dark background `#101218` = **1.3:1** (disappears). So for dark scenes, turn on a **2 px rim/outline** (`_OutlineColor`, default `#E6EAF0`, **15.5:1** on dark) or tint it with the state colour at 60%. Emissives vs. the body: amber 7.1:1, pink 4.3:1, blue 4.0:1. Idle is deliberately the quietest.

## 3. World-Space Health Bar

- **Size:** 3D: 1.0 u × 0.12 u, 0.35 u above the top of the renderer bounds. 2D: 24 × 4 px (1 px border) at 16 PPU, pixel-snapped.
- **Colours:** frame `#0B0C10` 1 px · background `#14161C` @ 70% alpha · fill `#E5484D` (4.6:1 on bg) · ghost trail `#FFD166` (12.5:1).
- **Low HP (≤ 25%):** fill pulses brightness at 2 Hz and the frame turns `#FFD166`. It does not change hue.
- **Ghost trail:** on damage, the fill snaps to the new value. The ghost holds for 0.35 s, then drains at 1.0 bar-width/s.
- **Visibility:** hidden at full health. Shown on `OnDamaged`, and stays visible while state is Chase/Attack. After 3.0 s with no damage *and* in Idle, it fades out over 0.4 s. On `OnDeath`, the ghost finishes draining and then the bar fades out over 0.3 s.
- **Billboard (3D):** in `LateUpdate`, set `rotation = cam.transform.rotation` (copy the rotation; do not use `LookAt`, which skews it). The bar must **not** inherit enemy rotation. Turn Speed is 360°/s, so parent it to an unrotated anchor or reset world rotation each frame.
- **2D variant:** a SpriteRenderer on sorting layer `WorldUI`, no billboarding. **Flip Sprite** mirrors `localScale.x`, so put the bar on a child that counter-flips (or is not under the flipped transform). Otherwise it drains right-to-left when facing left.

```
   ┌────────────────────────┐
   │██████████████▓▓▓▓░░░░░░│   █ fill #E5484D   ▓ ghost #FFD166   ░ bg #14161C
   └────────────────────────┘
            ▲ (enemy head)
```

## 4. Hook-Up Table (events from GDD §5)

| Event (payload) | Visual change |
|---|---|
| `OnStateChanged(from, to)` | Drive Animator `State` int. Lerp emissive/outline to the target state's palette over 0.15 s (Idle↔Chase). Show the health bar if `to` is Chase/Attack. |
| `OnDetected(target)` | "!" glyph pops above the head (scale 0→1.2→1, 0.6 s total, `#F2A900`). Eye snaps open. Lean into chase pose. |
| `OnLostTarget()` | "?" glyph (0.8 s, `#3F8FB8`). Emissive fades to Idle over 0.5 s. Return to upright pose. Start the health bar 3 s fade timer. |
| `OnAttackWindup(windupSeconds)` | Over **`windupSeconds`** (0.5 s default): emissive lerps `#F2A900`→`#FF3D8B`, intensity ×1.5→×4, pulse 4→12 Hz, outline 1→3 px. Raised-blade pose. Ground ring of radius Attack Range fills 0→100% at `#FF3D8B` 40% alpha. **Frame 1 must already look different** (jump to 50% of the ramp at once). The window is short. |
| `OnAttackHit(target, damage)` | Blade flash `#FFF3B0` ×6 for 0.08 s, impact burst at the target, ring clears. Then go back to Chase colours. |
| `OnAttackMissed()` | Grey swipe trail `#8A93A3`, no flash. Ring clears. Emissive drops straight to Chase. *(Hit and miss must look different, so the player learns that dodging works.)* |
| `OnDamaged(amount, currentHealth)` | Full-body `#FFFFFF` additive overlay 0.1 s plus squash. This is an **overlay**, so it does not cancel the wind-up visuals underneath. Health bar shows, fill snaps to `currentHealth / MaxHealth`, ghost trail starts. |
| `OnDeath()` | **Overrides everything:** kill the wind-up ring/pulse at once (the attack is cancelled), emissive → `#000000` over 0.3 s, body tint → `#4A4E57`, collapse pose. Health bar fades out. Dissolve/fade during the last 0.5 s of Corpse Duration (3.0 s). |

**Layer priority:** Dead > Damaged overlay > Attack > Chase > Idle. Optional: read `CooldownRemaining` to dim the blade edge to ×0.8 while on cooldown, so players can see an opening.
