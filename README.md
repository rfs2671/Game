# RESONANCE — Act I (XREAL Air 2 Ultra)

## Get an installable APK (no computer needed after one-time setup)
Every push to `main` runs **GitHub Actions**:
1. It downloads the XREAL SDK 3.1.0 straight from XREAL. The SDK isn't stored in this repo.
2. It runs the Unity **EditMode tests and the full-game PlayMode test**. Results show as the "Resonance test results" check.
3. It builds a **debug-signed Android APK** and publishes it under **Releases** as `Resonance.apk`.

On the Beam Pro: open the repo's **Releases** page in the browser, download `Resonance.apk`, allow installing unknown apps, then open it. Run **SYSTEM CHECK** from the title menu first.

**One-time setup:** add 3 repository secrets under Settings > Secrets and variables > Actions:
| Secret | Value |
|---|---|
| `UNITY_EMAIL` | your Unity account email |
| `UNITY_PASSWORD` | your Unity account password |
| `UNITY_LICENSE` | the full text of your Unity license file (`Unity_lic.ulf`) |

To get `Unity_lic.ulf` (free Personal plan), sign in to **Unity Hub** once on any computer and activate a Personal licence. The file is then at:
Windows `C:\ProgramData\Unity\Unity_lic.ulf` · macOS `/Library/Application Support/Unity/Unity_lic.ulf` · Linux `~/.local/share/unity3d/Unity/Unity_lic.ulf`.

The project is based on XREAL's official SDK template: Unity **2022.3.62f2**, XREAL SDK 3.1.0, AR Foundation 5.2, XR Hands 1.4.3 and XRI 2.6.5, with input source set to Hands. You don't need to set up a scene: `RuntimeRig` builds the XR Origin, AR session and managers when the game starts.

AR hand-tracking supernatural action game. Unity + XREAL SDK 3.x. Four levels, roughly an hour of play as built (the design doc's 3–4 hours needs more encounters per level).
Stone and concrete use CC0 scans from Poly Haven (textures and reduced rock meshes, see [CREDITS.md](CREDITS.md));
everything else is procedural. The sound library is synthesised (Resources/Audio, no third-party samples).

**Status:** the code compiles against the Unity/XREAL APIs, but nobody has run it in Unity or on the glasses yet.
Expect a first round of fixes and gesture tuning on your machine.

## Levels

| # | Level | What you do | Unlock |
|---|---|---|---|
| 0 | **The Quarry** | The room fractures into the quarry. Walk, touch, grab, throw, push, shield, block and return fire, then the keystone door. Three creature fights (walker, armoured charger, thrower). The collapse: hold the passage open with both palms, then escape. | Telekinesis, Force Push, Rock Shield |
| 1 | **The Survey Tunnels** | Tunnel sections slide toward you so the whole level fits your room. Press the control panel in order. Lift 3 energy cores into the board (one is jammed in the ceiling, so tear it out). Clear the jammed gate and open it with a two-hand push. In the dark section, your **hand light** reveals markings and **lurkers** that only exist where the light touches. In the gravity room, float rocks into place to build a bridge for the drone. **Beam puzzle:** grab and twist 3 mirror pillars; hidden arrows on the far wall only show from the left, centre or right of your space. Lamps return in a cascade once the panel is restarted. The gate motor brings rock down in front of the gate. Lurkers ramp 1, then 1, then 2, each announced by eyes opening in the dark. The drone opens the shutter, and the reactor powers up in stages. | Gravity Pull |
| 2 | **The Research Station** | Three stations appear in your space. **A:** twist the floating contacts into line. **B:** press the switches in the order from the incident memo. **C:** hold the broken machine together with one hand while plugging in its power with the other. Then the containment breach and **the Mimic**: it copies your hands, and raising both hands over your head makes it expose its core. Finally, defend the unstable generator from waves of creatures. Each repaired station brings back a bank of lights. The breach is a 12-second set-piece. The Mimic copies your hands on a delay that drifts. It fights in three escalating phases; pushing it while it rears back staggers it open. The generator defence is three ramping waves on one clock, with floor warnings before each spawn. | Compression |
| 3 | **The Fracture Chamber** | Crush 3 mechanism parts out of their rock casings with Compression, twist each part so its connector faces you, and slot it into the frame. The chamber reshapes. **Boss: The Formation.** Rock barrage (shield it, or pinch the rocks out of the air and throw them back). Ground rupture (step to the other half of your space). Compression pull (push its rocks away before it heals). Final phase: tear its armour off with telekinesis, then shatter it with a two-hand push. The administrative complex rises. The boss climbs out of the abyss. Its core sits behind an iris of 6 stone petals, which regrow crusted in later phases. Phases escalate from teaching single attacks to combos and double ruptures. | — |

## Powers and gestures

| Gesture | Power |
|---|---|
| Aim + pinch / move forward + release | **Telekinesis** grab / throw (aim-assisted; release while still to place) |
| Twist your wrist while holding | Rotate puzzle pieces |
| Pinch an incoming rock out of the air | Catch it and throw it back |
| Open palm + fast thrust (both hands = heavy) | **Force Push** |
| Open palm held still facing out | **Rock Shield**, which catches shots and charges up; thrust through it to fire the shards |
| Open palm then snap to a fist | **Gravity Pull** pulls up to 6 stones into orbit around your hand; open and thrust to launch them |
| Both hands closed, brought together fast | **Compression** crushes a held stone into a dense shard (5 damage), or crushes armour / casings in front of you |
| Raise a hand in the dark | **Hand light** (Level 1) |

Gesture thresholds are in `Tuning` (Scripts/Input/HandInput.cs).

### Power upgrades
Each level teaches a new power, and each level you finish also deepens one you already have
(`Scripts/Powers/Upgrades.cs`). Between levels, energy gathers in both hands and bursts outward, and the upgrade is named.
The rank is the number of levels behind you, so a level started from Level Select or a checkpoint has exactly the powers
it was balanced for.

| After | Upgrade | What changes |
|---|---|---|
| Level 0 (Quarry) | **Resonant Throw** | Hold a stone ~0.85 s: the tether whitens and the stone charges white-hot. A charged throw flies 18% faster, does +1 damage and bursts on impact (1 damage and a shove to everything within ~1.15 m; never the generator, and only a shove for the Mimic and the boss). |
| Level 1 (Tunnels) | **Shockwave** | Force Push reaches 25% further, its cone is 6° wider and it hits 30% harder. It also deals 1 damage to regular forms, with a second shock ring and a floor ring. |
| Level 2 (Station) | **Mirror Shield** | The shield tears up and forms about 35% faster, catches a little wider and rises with 2 charge. Blocked shots turn gold and fly back at whoever fired them (2 damage). |

## Feel layer
- **Hit-stop** on heavy impacts.
- **World shake** (the environment shakes, never your head).
- **Light flashes** on impacts.
- **Layered impacts:** stretched sparks, physics debris chunks, dust and a glow core.
- **Telekinesis:** a multi-strand jittering tether, a resonant hum on held objects, and throw trails.
- **Audio:** 3D pooled audio with a reverb zone per environment (Quarry, SewerPipe, Hallway, Arena) and crossfaded ambience beds.

## Menus, save, pause
- **Title screen:** Continue, New Game, Level Select (unlocked levels), How to Play, Settings, System Check and Quit.
- **Settings** are saved: volume, ambience, gesture sensitivity (relaxed / normal / strict), subtitles and look.
- **Pause:** look at your left palm for 1 s (Esc in the simulator). Options are Resume, Restart Checkpoint, Restart Level, How to Play, Settings and Quit to Title.
- **Checkpoints:** every step of every level is a checkpoint (35 in all). It is saved as the step starts, and the HUD
  readout shows "CHECKPOINT · SAVED". Continue on the title resumes at that step, e.g. "CONTINUE · LEVEL 1 · GRAVITY ROOM".
  Restart Checkpoint replays the current step, and Restart Level goes back to the level's start. New Game asks before wiping progress.
- **Progress:** Level Select lists the levels you've reached. Credits play at the end of Act I, after which Continue becomes Replay Act I.
- **Dev shortcut:** set `GameBootstrap > Start Level` to 0–3 to skip the menu; -1 is the shipping default.

## Testing
See **SHIP_CHECKLIST.md**:
- **EditMode tests:** content checks.
- **PlayMode test:** the whole game runs automatically.
- **In-game System Check:** the same automated pass on the device.
- **Manual playtest script:** what to verify on the glasses yourself.

## Manual setup (alternative to CI)
1. Use Unity 2022.3 (built-in render pipeline, as in this repo), Android platform. In Package Manager install **XR Plug-in Management**, **XR Interaction Toolkit**, **XR Hands**, **AR Foundation** and **Input System**.
2. Add the **XREAL SDK 3.1** tarball from developer.xreal.com/download.
3. Enable XREAL under XR Plug-in Management (Android). Set **Initial Input Source = Hands** and tracking to **6DoF**.
4. Copy `Assets/Resonance` into your project.
5. Open a new scene, add an XR Origin (AR), then run **Resonance > Setup Current Scene**.
6. Build to the Beam Pro (Build And Run over USB).

`GameBootstrap` has **Start Level** (0–3) and **Start Step** fields for jumping ahead while testing.

## Editor simulator (no glasses)

Press Play. These keys stand in for hand gestures:

| Key | Action |
|---|---|
| WASD | Walk |
| RMB drag | Look |
| Mouse | Aim |
| Scroll | Reach / held-object distance |
| LMB | Pinch / throw (hold **Alt** when you release to place) |
| Space | Push |
| Esc | Pause |
| Shift (hold) | Shield |
| G | Two-hand push |
| F | Both palms |
| Q | Gravity Pull |
| C | Compress |
| Z / X | Twist held object |
| N | Skip step |

## Look: Cinematic vs Glasses
`GameBootstrap > Look` switches the art direction:
- **Cinematic:** dark cold concrete, crushed blacks, one hot accent per level (yellow, cyan, red, amber), and fog. URP post-processing (ACES, desaturation, lift/gamma/gain, bloom, chromatic aberration, film grain, vignette) applies only when the project uses URP; it currently uses the built-in pipeline, so that code is compiled out. Use this look in the editor, for recordings, and for passthrough headsets.
- **Glasses:** the same direction, but surfaces are lifted and post-processing is reduced to bloom and colour. Darkening effects (vignette, crushed blacks) can't show on an optical see-through display. *Glasses look on device* switches this automatically when the game runs on the Beam Pro.

The HUD has corner brackets, a centre reticle, a segmented resonance meter (it fills while you hold, pull or shield), a live telemetry readout and a per-level accent colour.
**Vortex effects:** heavy pushes, Compression, deaths, the Mimic (a permanent vortex around its core) and The Formation's exposed core all tear stone into a swirl with orbiting spark streaks and turning arcs.

## Stone, light and aiming
- **Resonance/Stone shader** (`Assets/Resonance/Shaders`): object-space triplanar mapping of packed scan textures
  (albedo + AO, normal + roughness), so procedural columns and scanned rocks need no UVs and textures stay glued to
  moving rocks. It adds whiteout-blended normal maps, macro variation against tiling, roughness-driven specular and
  a cold rim light. The four strongest point lights are evaluated per pixel in the base pass, because Android's
  quality level allows one pixel light. Fog fades to black, so distant geometry dissolves into the room.
- **Rocks**: four scanned boulders at about 1,600 triangles for liftable rocks and about 420 for scenery, in stretched
  variants (`Resources/Meshes/rocks.bytes`). Liftable rocks use convex mesh colliders.
- **Basalt columns**: irregular chamfered hexagons with cross-joint grooves and chipped, tilted tops.
- **Light**: each level sets its own gradient ambient, fog depth and key light. Additive light shafts with drifting
  dust hang under floodlights, fluorescents and strip lights, and the fluorescent shafts flicker with their tubes.
- **Aim ray**: a faint beam shows where each free hand points. When a rock is targeted, the beam bends onto it,
  pulses travel along it, and a bracket reticle snaps in with a soft tick. Aim direction is smoothed by an adaptive
  filter (`Tuning.AimMinCutoff` / `AimBeta`), and targeting is sticky so a lock doesn't flicker. Idle liftable rocks
  carry a faint blue rim so you can spot them; the aimed rock pulses.

## Powers, enemies and challenge
- **Rock Shield:** hold an open palm still for about 0.4 s. Rocks rip out of the floor in front of you and arc into
  the palm, each landing with a clack and sparks. When the last one arrives, an energy barrier snaps on between them.
  - Blocking a shot ripples the barrier, jolts the rocks and charges the shield: the veins burn hotter, the ring spins
    faster and the hum climbs.
  - Lower the hand and the rocks go dark and crumble to the floor.
  - **Shooting the shield** (thrust while it's up) detonates it as a gold blast. Everything in the cone is thrown
    back and takes small damage: 1, rising to 3 with charge. The rocks fly out as shrapnel.
  - Keeping a shield up is much more forgiving than raising one (`Tuning.ShieldKeep*`). Palm openness is smoothed
    with hysteresis, so tracking wobble doesn't drop it.
- **Force Push:** the palm aura builds as it accelerates. The push shows a visible pressure cone, kicks dust and grit
  off the floor, and adds a hit-stop when it connects.
- **Telekinesis:** grabbing tears a rock off its resting spot. The tether has two crackling spiral strands.
  - While you hold a rock, a lock reticle and guide arc show what a release will hit.
  - The throw is a ballistic shot that leads moving targets, then homes gently for about a second.
  - With a lock, even a timid forward release throws.
- **Creatures:**
  - They erupt part by part out of the ground and ignite with a roar.
  - Their eyes track you and stay visible in the dark for lurkers. Their core lights their own cracks.
  - They stalk, twitch and stutter in space, then lunge. Footfalls thud and shake the world nearby.
  - Attacks are telegraphed: they rear back and their eyes blaze. A slash leaves a visible arc.
  - Hits knock chips off them. They die into falling rock whose light goes out.
- **Damage roles:**
  - Thrown rocks and objects are the main damage: 2, or 3 for big rocks.
  - Force Push is control. It knocks back and interrupts wind-ups; only a heavy two-hand push wounds (1).
  - The shield defends, and its blast is a counter.
- **Play area and cover:** the play area size is asked once (2 x 2, 3 x 3 or 4 x 4 m) and stored in
  `Save.PlayArea`.
  - When a fight starts, destructible stone cover rises inside the play area: two low walls, plus pillars in bigger
    areas. It sinks after 6 quiet seconds.
  - Enemy shots break on it. Each hit chips it and makes its cracks glow ember-hot, until it bursts into rubble.
  - Walkers path around it, and their slashes hit the cover instead of you.
  - A charger that rams cover stuns itself with its core exposed.
- **Challenge curve:** `Creature.Difficulty` scales speed, telegraph time, cooldowns and toughness.
  - Quarry 0.75, with its three training forms at 0.7, 0.75 and 0.8.
  - Tunnels 0.9, Station 1.05, Chamber 1.2.
- **Dev jump:** a file `dev-start.txt` containing `level step` in the app's files folder skips the menu. For example,
  `0 6` starts Quarry Rock Shield training:
  `adb push dev-start.txt /sdcard/Android/data/com.rfs2671.resonance/files/`. Delete the file to get the menu back.

## Checkpoint test
`Tests/PlayMode/CheckpointResumeTest.cs` (explicit, about 4 minutes) boots the game cold into each of the 35 checkpoints in a fresh
scene. It checks for errors, that the step is reached and its world is built, that the checkpoint is saved, and that the
level's powers and upgrade rank are right:
`Unity -batchmode -projectPath . -runTests -testPlatform PlayMode -testFilter Resonance.Tests.CheckpointResumeTest`

## Screenshot tour
`Tests/PlayMode/CaptureScreenshots.cs` is an explicit PlayMode test. It plays every step with the Glasses look and
saves the eye view twice per step plus a wide shot to `Screenshots/`, over black. It doesn't run in CI:
`Unity -batchmode -projectPath . -runTests -testPlatform PlayMode -testFilter Resonance.Tests.CaptureScreenshots`
Set `RESONANCE_CAPTURE_LEVELS=0,3` to photograph only some levels and race through the rest.

## Display constraints this build works around
- **Additive optical display.** Black is see-through, so everything important glows; turn the glasses' tint to max.
- **~52° diagonal field of view.** Action stays 1.6–7 m away and the HUD lazily follows your view.
- **Hand tracking only works in front of you, chest height.** Every interaction is designed there.
- **2 × 2 m room.** Levels slide toward you or fold around you instead of making you walk.

## Files
```
Scripts/Core      Util (meshes, materials), Sfx (audio), Feel (hit-stop, shake, impacts), Player
Scripts/Input     HandInput (XR Hands → gestures + simulator), SimIn
Scripts/Arena     floor detection, pinch-to-place, anchor, bounds
Scripts/Powers    HandPowers (telekinesis, push, shield, gravity pull), PowerSet (unlocks, compression)
Scripts/World     Env (fold transitions, hand light), Quarry, Environments (tunnels/station/chamber),
                  Throwable, Projectile, StoneDoor, Puzzles (buttons, sockets, beam mirrors, drone, machine)
Scripts/Enemies   Creature (walker/charger/thrower/lurker), Launcher, Mimic, Formation (boss)
Scripts/Level     LevelBase + GameFlow, Level0Director, Level1Tunnels, Level2Station, Level3Chamber
Resources/Audio   designed WAVs: SFX, ambience beds, synced tension/combat music, stingers, distant one-shots
                  (Tools/audio/generate_audio.py; AudioDirector mixes them by threat level)
Resources/Textures, Resources/Meshes   CC0 scan textures and reduced rocks (Tools/art, CREDITS.md)
Shaders           Resonance/Stone (triplanar scanned stone), Resonance/Shaft (light shafts)
```
