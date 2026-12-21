# Enemy AI: Chaser. Audio Concept Note

**Owner:** Audio  |  **Source:** 01-game-design-doc.md v1.0  |  **Scope:** cue design and hook-up only. Final SFX content is out of scope this sprint (GDD §6).

## 1. Sonic identity
The Chaser sounds heavy, close and organic. Think a low, breathy creature with leathery foley and a dull, meaty impact, not a sci-fi machine. Every combat sound has to be easy to read before it sounds cool. The wind-up is the loudest and clearest "tell" in the set, so the player learns to listen for it and dodge (GDD pillar 1: Readable).

## 2. Cue sheet
All triggers are the GDD §5 events. Priority uses Unity `AudioSource.priority` (0 = most important, 256 = least).

| Cue | Trigger | Tone / Style | Suggested source / layering | Length | Loop? | Variations | Priority |
|---|---|---|---|---|---|---|---|
| Idle ambience *(optional)* | `OnStateChanged` → `Idle` (stop on any other state) | Low breathing, quiet growl | Breath bed + sparse random grunts every 3–6 s | 4–8 s bed | Yes (bed), one-shots on top | 1 bed + 4 grunts, pitch ±5%, vol ±2 dB | 200 |
| Detect | `OnDetected` | Sharp, rising alert snarl | Vocal snarl + short sub "thump" + small transient click | 0.4–0.7 s | No | 4, pitch ±6%, vol ±1.5 dB | 64 |
| Chase loop / footsteps | `OnStateChanged` → `Chase` starts it; leaving `Chase` stops it | Heavy, padded steps + panting | Footstep one-shots timed to Move Speed (3.5 u/s ≈ 2.2 steps/s) + quiet pant loop | Steps 0.15–0.25 s, pant loop 2–3 s | Pant loop yes, steps no | 6 steps, pitch ±8%, vol ±3 dB, never the same clip twice in a row | 160 |
| Attack wind-up (telegraph) | `OnAttackWindup(windupSeconds)` | Inhale + rising growl/whoosh, gets brighter toward the end | Sharp start in the first 30 ms + rising inhale + a mid-range "tell" tone, cut to exactly `windupSeconds` | **0.5 s (= Attack Wind-up)** | No | 3, **pitch fixed (1.0)**, vol ±1 dB | 32 |
| Attack hit | `OnAttackHit(target, damage)` | Dull, meaty thud with a crunch | Body impact + cloth/flesh layer + low sub hit; optionally scale vol by `damage` | 0.3–0.5 s | No | 4, pitch ±5%, vol ±1.5 dB | 16 |
| Attack miss / whiff | `OnAttackMissed` | Airy swipe + annoyed grunt | Air whoosh + short vocal grunt | 0.3–0.4 s | No | 4, pitch ±8%, vol ±2 dB | 48 |
| Damaged | `OnDamaged(amount, currentHealth)` | Pained yelp | Vocal hurt + flesh-impact layer; skip if `currentHealth <= 0` and let Death play instead | 0.2–0.4 s | No | 5, pitch ±7%, vol ±2 dB; 0.15 s per-enemy re-trigger lockout | 80 |
| Death | `OnDeath` | Long, falling groan + body fall | Vocal death groan + body thud + low tail | 1.2–2.0 s (must end < Corpse Duration 3.0 s) | No | 3, pitch ±4%, vol ±1 dB | 8 |
| Lost target *(optional)* | `OnLostTarget` | Puzzled, low "hmph" | Short vocal sniff/grunt | 0.3–0.6 s | No | 3, pitch ±5% | 180 |

## 3. Wind-up timing (making it readable)
- The wind-up clip lasts exactly **0.5 s**, the same as the GDD Attack Wind-up. The hit or whoosh plays the moment the attack resolves, so the two cues join with no gap and form one "inhale → strike" gesture.
- **Do not randomise pitch on this cue.** In Unity, changing pitch also changes how long the clip plays, which would put it out of sync with the attack timing. Vary volume and clip choice only.
- Use the `windupSeconds` payload, not a hard-coded value. If designers retune the wind-up, set `source.pitch = clip.length / windupSeconds` to stretch the clip to fit, clamped to 0.8–1.25. Outside that range, swap to a short or long clip variant instead.
- Put a clear attack at the very start of the clip (within about 30 ms), so the player hears the warning straight away and gets almost the full 0.5 s to step out of the 1.5 u Attack Range. The rising build gives a sense of "now!" without hiding the start.
- **Death during wind-up cancels the attack** (GDD §4: no hit or miss event fires). On `OnDeath`, stop the wind-up source with a 20 ms fade, so the telegraph doesn't hang with no payoff.

## 4. Mix & implementation notes
**Spatialisation**
- **3D (`XZ_3D`):** `spatialBlend = 1`. Use a Custom/Linear rolloff with `minDistance = 2 u` and `maxDistance = 12 u` (= Lose-Sight Range). Detect at 8 u (Detection Range) should still sit around -6 dB, clearly audible. Ambience uses `maxDistance ≈ 10 u`, so a careful player can hear an enemy a little before it notices them. Combat cues (wind-up, hit, miss) can use `minDistance = 3 u`, because they always happen within about 1.5 u of the player.
- **2D (`XY_2D`):** `spatialBlend = 0` by default (flat, no distance cue). If you want a sense of position, either (a) keep it at 0, set `panStereo` from the X offset to the camera, and scale volume with the same 2/12 u curve, or (b) use `spatialBlend = 1` with the listener on the camera. With (b), remember the camera's Z offset (e.g. -10) is added to every distance, so increase the min and max distances to match. Re-tune both if PPU scaling changes the ranges (GDD §3).
- Use mono imports for every spatialised cue.

**Audio Mixer groups**
`Master → SFX → Enemy → { Enemy_Vocal (detect, hurt, death, lost), Enemy_Combat (wind-up, hit, miss), Enemy_Foley (steps, pant), Enemy_Ambience }`, plus `Music` next to `SFX`. Put a Duck Volume effect on `Enemy_Foley` and `Enemy_Ambience`, side-chained from `Enemy_Combat`, at about -4 dB. Wind-ups from nearby enemies then cut through their own footsteps.

**Voice limiting (multiple enemies)**
- A small static `EnemyAudioBudget` keeps the shared limits:
  - **Detect:** at most **2 barks in any 1 s window** across all enemies. Extra barks are dropped, not queued.
  - **Wind-up:** at most 3 at once. **Hit:** at most 2 at once.
  - **Footsteps:** only the 3 closest chasing enemies play steps. Others play just the pant loop, or nothing.
- AudioSource priority (table above) decides what Unity drops when it runs out of real voices. Death and hit are never dropped before footsteps.

**Ducking on death**
On `OnDeath`, switch to a "EnemyDeath" mixer snapshot over 0.05 s: `Music` -3 dB and the other enemies' `Enemy_Foley` -4 dB. Switch back to "Default" over 0.8 s. If several deaths happen within 0.5 s, keep the snapshot active rather than switching it again each time.

**Avoiding detect spam**
- The GDD's hysteresis (lose interest only at 12 u, detect at 8 u) already stops the enemy flickering between Idle and Chase. Audio should still guard against it:
  - **Per-enemy detect cooldown of 4 s:** if `OnDetected` fires again within 4 s, skip the bark. This covers lose → re-detect cycles, aggro on damage, and LOS grace-time edge cases.
  - Count the global 2-per-second budget above against the same check.
- When an aggro-on-damage `OnDetected` and `OnDamaged` arrive in the same frame, play only the hurt cue. The two vocals would otherwise clash on `Enemy_Vocal`.
- Start and stop the chase loop on `OnStateChanged`, never on `OnDetected`. That way Attack → Chase re-entries don't restart the detect bark, and the loop follows the true state.
- Footsteps stop during `Attack`, because the enemy holds still during the wind-up. Fade the pant loop out over 0.1 s so the wind-up sits in a clean gap.
