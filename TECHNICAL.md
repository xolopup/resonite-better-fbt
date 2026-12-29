# Technical overview

How the mod hooks into Resonite, how it calculates poses, and what shows that it works. For what changes for a user, see
[HOW-IT-WORKS.md](HOW-IT-WORKS.md). Written for mod 0.3.0 and Resonite 2026.12.24.1224.

You should know slots, components, drives and value streams. These words are used throughout:

| Term | Meaning |
|---|---|
| Stock | Resonite without the mod |
| VRIK, `IKSolverVR` | Resonite's IK component, and the solver inside it |
| Node | The slot (`AvatarPoseNode`) that follows one tracked body part |
| Proxy | A slot below the node: the target the IK reaches for. Calibration sets its offset |
| Rest pose | The avatar's bones as they were when its IK was set up, usually a T-pose |
| Pole | The direction an elbow or knee points in |
| Harmony patch | Code that runs before (prefix) or after (postfix) one of the game's own methods |

## 1. Structure

```
            Contract            Bone, Pose, SolveTargets, IHumanoidSolver        69 lines
           ^        ^
      Solver        Geometry    the IK    |    calibration, detection, fixes     about 2,000 lines
           ^        ^
              Mod               patches, avatar access, streaming, UI, files     about 2,200 lines
           ^        v
      Loaders      FrooxEngine  one small class for each mod loader              about 130 lines
```

Arrows point to what a part uses. The rules behind it:

- **The maths doesn't know the game.** `Contract`, `Solver` and `Geometry` use only `System.Numerics`, so they can be tested
  without Resonite, and a game update can't break them. `StructureTests` fails if one of them references a game DLL.
- **The mod doesn't know its loader.** It asks an `IModLoader` for settings, a log and a config folder. Each loader has one
  class in `src/Loaders` that provides them. `StructureTests` checks this too.
- **Solver and calibration don't know each other.** They share only the types in `Contract`.
- **The solver can be replaced.** The mod sees only `IHumanoidSolver`; `SolverFactory` is the one place that names ours.
- **Hooks are independent.** Each patch is applied on its own, so if an update breaks one, the others still load.
- **Errors end in stock behaviour.** Code called by the game runs in a `try`/`catch` that logs once and lets stock go on.
- **Changes are taken back.** Calibration records old values in an `UndoLog`; values held while tracked are in a `HeldValue`.

The two largest classes are `HumanoidSolver` (about 950 lines in three files: order, spine, limbs) and `WornAvatar` (428
lines, everything about the avatar you wear).

| To change | Look in |
|---|---|
| Loading, error handling | `Mod/Startup.cs` (`Startup`, `IModLoader`, `Guard`) |
| One mod loader | `Loaders/<loader>/FbtMod.cs` |
| Packages, releases | `Package.proj`, `.github/workflows/build.yml` |
| Hooks | `Mod/LifecyclePatches.cs`, `Mod/StockFixPatches.cs` |
| Per-frame logic for the worn avatar | `Mod/WornAvatar.cs` |
| Reading bones and targets | `Mod/AvatarRig.cs` |
| Showing the pose to others | `Mod/StreamedPose.cs` |
| Calibration flow | `Mod/CalibrationSession.cs`, `CalibrationApplier.cs`, `TrackerMap.cs` |
| Calibration UI | `Mod/CalibrationPanel.cs`, `TrackerMarkers.cs`, `Geometry/CalibrationView.cs` |
| Calibration maths | `Geometry/Calibration.cs`, `UserCapture.cs` |
| Tracker detection | `Geometry/TrackerClassifier.cs`, `TrackerPlan.cs` |
| Lock modes and fixes for the stock IK | `Geometry/StockFixes.cs` |
| Solver | `Solver/HumanoidSolver.cs` (order), `.Spine.cs`, `.Limbs.cs`, `Geo.cs` (maths helpers) |
| Settings, saved files | `Mod/ModSettings.cs`, `Mod/Storage.cs` |

## 2. What we hook

The mod loader creates its `FbtMod`, which adds the settings and calls `Startup.Start`. That applies 12 Harmony patch classes one by one. If a game update
breaks one, only that one is missing.

| Patch | Resonite method | Type | What we do there |
|---|---|---|---|
| `SolvePatch` | `VRIK.SolveIK_Internal` | prefix, postfix, finalizer | Run our solver after the stock IK, or instead of it when streaming |
| `WornUpdatePatch` | `VRIKAvatar.BeforeInputUpdate` | prefix | Per-frame update of the worn avatar, just before its IK |
| `HipsPatch` | `AvatarPoseNode.BeforeInputUpdate` | prefix | Move the hips for the lock mode |
| `SpineBendPatch` | `IKSolverVR.Spine.Bend` | prefix | Fix the spine bend and chest tracker in the stock IK |
| `ElbowPatch` | `IKSolverVR.Arm.Solve` | postfix | Turn the shoulder towards a tracked elbow in the stock IK |
| `OpenPatch` | `FullBodyCalibrator.OnAttach` | prefix | Start our calibration instead of the stock calibrator |
| `UserRootPatch` | `UserRoot.OnCommonUpdate` | postfix | Update a running calibration; clean up lost avatars |
| `DequipPatch` | `VRIKAvatar.OnDequip` | prefix | Put everything back |
| `SavePatch`, `DuplicatePatch` | `Slot.SaveObject`, `Slot.Duplicate` | prefix | Put everything back before the avatar is saved or copied |
| `StockMapPatch` | `FullBodyCalibrator.MapTrackers` | postfix | Notice that the stock calibrator remapped the trackers |
| `StockAvatarPatch` | `FullBodyCalibrator.CalibrateAvatar` | prefix | Leave an avatar alone that the user fits by hand |

We also use two private fields: `VRIK._drives` (the stock bone drives) and `IKSolverVR.bones`.

`VRIK.SolveIK_Internal` runs for every avatar, so `SolvePatch` records in `SolveContext` which avatar is being solved. The
two stock fixes read it to know whether they apply. Our own solver only runs for the local user's worn avatar.

## 3. One frame

```
AvatarPoseNode.BeforeInputUpdate (hips)    HipsPatch: lock mode moves the hips tracker's slot
VRIKAvatar.BeforeInputUpdate               WornAvatar.Tick
  |                                          re-read the skeleton if it changed
  |                                          every 30 frames: apply the saved calibration if needed
  |                                          fade full-body weight in or out, hold settings, start/stop streaming
  +- VRIK.SolveIK_Internal
       prefix     streaming: solve, write to streams, skip the stock IK
       original   stock IK, with our spine, chest and elbow fixes
       postfix    not streaming: solve and overwrite the bones, on this computer only
```

The solver is active while hips and both feet are tracked. A tracking gap of up to 1 s is bridged; after that the result
fades to the stock IK over 0.25 s (`ActivityFade`).

While active, the mod also holds `Spine.RotateChestByHands` at 0 on the avatar, and the horizontal body angle at 0 on the
avatar and the user's `UserPoseController`. `HeldValue` restores the originals.

## 4. Data and spaces

- **Space:** everything is relative to the user root, in metres: left-handed, Y up, Z forward.
- **Rest pose:** built from `IKSolverVR.defaultLocalPositions` and `defaultLocalRotations`, scaled to the avatar's current
  size (`AvatarRig.ReadRest`).
- **Targets:** `AvatarRig.ReadTargets` reads the proxies. Stock aims the foot proxy at the toes when there are any, so it
  is converted back to the foot. Chest, elbow and knee count only if our calibration set their offsets.

## 5. Calibration

`CalibrationSession` runs from opening to the trigger pull; until then only the avatar's scale changes for others. Both
steps below use an undo log, so a cancel or error restores every value.

**Detect trackers** (`TrackerClassifier`). Positions are taken relative to the floor under the head, facing where the head
faces, and divided by head height. Expected heights: hips 0.58, chest 0.82, knees 0.29, feet 0.05. Elbows are expected
52% of the way from shoulder to hand. Every tracker gets a distance to every body part, matches over 0.32 are ruled out,
and a search finds the one-to-one assignment with the lowest total.

**Map trackers.** The capture root `C` is that same point on the floor. For each tracker we choose a body node `N` at a
normal human joint position, and store in Resonite's tracker settings:

```
trackerOffset = tracker⁻¹ · C · N
```

**Fit the avatar** (`CalibrationApplier`). The rest pose is placed so that its headset point is under the user's head.
`B` is where the avatar's own bone then is, relative to `C`:

```
proxyOffset = N⁻¹ · B
```

At the calibration pose, tracker · trackerOffset · proxyOffset = C · B, so each target is exactly on the avatar's own bone.
Chest and knee targets are shifted 0.25 m and 0.2 m forward, because the stock IK treats them as points to look at.

**Scale.** Resonite scales an avatar to the height in the settings. We correct that through `HeightCompensation`:

```
byHeight = measuredHeadHeight / heightInSettings
byArms   = userArmSpan / avatarArmSpan
result   = byHeight + (byArms - byHeight) · weight      weight: Height 0, ArmSpan 1, Blend = setting; limited to 0.25..2
```

**Reuse.** The capture (head pose, head height, arm span, nodes `N`, tracker mapping) is saved without anything about the
avatar. Another avatar only needs the "fit" step again. If the tracker mapping no longer matches, the capture isn't used.

## 6. Lock modes

With hips target `H`, head target `D`, and the avatar's rest distance and full reach between hips and head:

| Mode | Hips |
|---|---|
| `Hip` | `H` |
| `Head` | `D + direction(H - D) · restDistance` |
| `Both` | `H` within reach, otherwise `D + direction(H - D) · reach` |

`HipsPatch` applies this for the stock IK (`HipLock.Correct`). It moves the hips tracker's slot, which Resonite already
streams, so others see it without extra messages. Our solver has its own version that also bends the spine, so the move
is subtracted before solving.

## 7. Solver

`HumanoidSolver.Solve` turns the targets into 22 bone poses. Three choices shape it:

- **No memory.** It keeps nothing from earlier frames except the last good pose, which is returned when the input is
  unusable. The same input always gives the same pose, so errors can't build up.
- **No stretching.** Only rotations and the hips position are solved, so bones keep their length.
- **No assumptions about the rig.** Rotations are kept as the difference from the rest pose, so the direction of an
  avatar's bone axes doesn't matter. "Up" comes from the body, not the world, so lying down is not a special case.

The steps, in order:

1. **Hips.** Move towards feet that straight legs couldn't reach, by at most 15% of the leg length (not in `Hip`).
2. **Spine shape** (`SolveSpine`). Split the rotation from hips to head into bend and twist, and share each over the spine
   by fixed weights; neck and head take the largest part. A tracked chest is fixed and splits the spine in two.
3. **Spine length** (`PullToHead`). The lock mode gives the wanted hips-to-head vector. If it is shorter than the spine,
   the back is rounded (`Arch`), down to 75% or a little more, depending on the spine.
4. **Spine fit** (`Pull`). Every segment direction `e` becomes `normalize(e + give · f)`, with one shared force `f` for all
   segments, like an elastic chain pulled at its end. `f` is found with Newton's method on a convex function, so there is
   one answer and it moves smoothly. In `Head` and `Both` the hips are then placed so that the head is exact.
5. **Shoulders** (`PlaceShoulder`). Raise and swing with the arm's direction, then three correction rounds towards a hand
   out of reach or a tracked elbow, with soft limits.
6. **Torso turn.** Without a chest tracker, the torso turns up to about 20° towards a hand out of reach. The spine and
   shoulders are then solved once more.
7. **Arms and legs** (`SolveLimb`). A two-bone limb with lengths `a` and `b` and root-to-target distance `c`:

   ```
   along  = (a² - b² + c²) / 2c        how far along the line the joint is
   height = √(a² - along²)             how far it sticks out
   joint  = axis · along + pole · height
   ```

   - **Pole**, the side the joint points to. Elbow: a fitted function of the hand's direction, plus the hand's rotation.
     Knee: from the hips, turned towards the foot. A tracked joint turns the pole by its rotation and position.
   - **Soft reach.** `c` is eased over the last 3% before full stretch (`Geo.SoftChord`), so that joints don't pop.
   - **Twist** of the hand or foot is shared: 50% to the forearm and 15% to the upper arm; 30% and 10% in the leg.

Rotations of the head, hands, feet, hips and chest are always exact. If positions conflict, this comes first to last: head
(hips in `Hip`), hands and feet, hips, elbows and knees. The chest's position only counts in `Both`.

## 8. Fixes for the stock IK, and what others get

### Fixes

Used when our solver is off or can't run. By default only on your own avatar; "Apply to: Everyone" also fixes others on
your screen.

- **Spine.** Stock's `Bend` divides two whole numbers, so every share is 0 except the last bone's. We use shares that grow
  along the spine (1, 2, 3, …) and add up to 1. The hips are left out while a hips tracker drives them.
- **Chest.** The second `Bend` of a solve is the chest tracker's. We replace the look-at point with its full rotation.
- **Elbow.** The law of cosines gives the shoulder angle that puts a tracked elbow one upper arm away. It is softly
  limited to 35°, and the arm is solved again.

### What others get

Every client solves every avatar's IK itself. So a patch changes only the computer it runs on, and others see only synced
data.

| Written to | Synced | By |
|---|---|---|
| Proxy offsets, `HeightCompensation`, calibrated flags | Yes, on the avatar | Calibration |
| Hips tracker slot | Yes, through Resonite's own stream | Lock mode |
| `RotateChestByHands`, body angle | Yes, while active | `WornAvatar` |
| Bones, `Show to others = Local` | No | Solver |
| Bones, `Show to others = Streamed` | Yes, through our streams | Solver |
| Panel, markers | No, local slots | Calibration |

**Streaming** (`StreamedPose`). A non-persistent slot below the user root gets value streams for all bone rotations and
for the root and hips positions, with `ValueDriver`s that drive the avatar's bones. Newer drives take over the link, so
the stock IK stops moving those bones for everyone. Stock drives keep their target, so they can be linked again: on
dequip, save, copy, calibration, or a failed solve. After three failures it stays local.

**Late joiners.** Somebody who joins loads all drives at once, sorted by the user who created them and then by age, and
the last one gets the bone. On an avatar that another user created, that can be the stock drive. So 30 updates after every
join, `StreamedPose.TakeOver` replaces our drivers with new ones on the same streams. The new user gets those as a normal
change, after their copy of the world, so they win. This has not been tested with a second user yet.

## 9. Evidence

### Compared with Resonite's own IK

`StockComparison` runs the installed game's `IKSolverVR` and our solver on the same bodies, and measures the distance to the
real pose.

- **Real poses.** Each body is posed from joint angles, so every bone's true position is known. Targets are read from it.
- **Bodies.** 4 avatars (human, short legs, long legs, straight spine) × 100 poses: 17 written by hand, such as sitting,
  crouching, bowing and lying, and 83 random blends of them.
- **Perfect calibration for stock.** Chest and knee goals are exactly where the stock calibrator puts them.
- **Unchanged game code.** Only the check that synced fields belong to a running world is replaced, because no world runs.
- **Control.** With a perfectly straight spine, stock returns the rest pose with 0.0 error everywhere but the elbows. So it
  is fed correctly, and its other errors are its own.

The result table is in [HOW-IT-WORKS.md](HOW-IT-WORKS.md#all-results). The test fails if our average is ever worse than
stock's for hips, chest and spine rotation, elbows or knees.

Limits, so you can judge it yourself:

- The bodies are computer-made. They bend their spine evenly, which is close to what our solver does, so the results for an
  **untracked** chest favour us. Tracked parts don't have this problem: there the truth is the tracker.
- Our solver was developed with the 17 poses. The blends were added later.
- Left out on the stock side: the walk animation, and moving the head bone by up to 2.5 cm after the IK.
- Trackers don't slip or shake here, and calibration by hand can't be measured.
- For tracker detection, stock's rule was rewritten from reading its code, because the original needs a running game.

### Tests of the solver itself

146 tests on 15 skeletons, among them short legs, chibi, missing bones, random bone axes, 1/20 and 20 times the size.

| Question | Result |
|---|---|
| Does standing as calibrated give the rest pose? | Yes, within 0.0004° |
| Are targets reached? | Head exact in `Head` and `Both`; hands and feet within 0.5% of the limb's length |
| Do joints flip or pop? | Not in sweeps of 1,500 small steps; the largest change in one step is 2.1° |
| Does one joint take the whole bend? | At most half of it |
| Is a sideways lean of the chest tracker followed? | Yes, 0° off |
| Does it matter which way is up? | No, the same pose in any orientation |
| Does nonsense input break it? | 156 bad inputs per skeleton, no invalid output |
| What does it cost? | 2.4–2.8 µs per solve on the test computer, no memory allocated |

### Tests of the mod

52 tests. They cover calibration, tracker detection, undo, calibration and solver together, and the installed game: every
patch is really applied to its DLLs, and private fields and bone order are checked. They pass with the Harmony version of
each of the three loaders.

### Tests of the packages

`tests/Loaders` gives each finished package to its real loader, with the game's DLLs but without starting the game. It
checks that the loader accepts the package, that all 12 methods get patched, and that a changed setting is saved.

### Not tested

No test runs Resonite itself. Not confirmed in VR yet: how the solver feels, the new calibration panel, and `Streamed` with
other people. The README has the [full list](README.md#what-has-not-been-tested).

### Run it yourself

You need the .NET 11 SDK and an installed Resonite. The game is not started.

```
dotnet run --project tests/Mod -- StockComparison     the comparison
dotnet run --project tests/Mod                        all mod tests; run this after a Resonite update
dotnet run -c Release --project tests/Solver          the solver tests
dotnet run --project tests/Mod -- --without-game      what GitHub runs; needs no Resonite

dotnet msbuild Package.proj                           build the packages, then for each loader:
dotnet run --project tests/Loaders -- <BepisLoader|ResoniteModLoader|MonkeyLoader> <the loader's folder>
```

## 10. When something goes wrong

- Hooks run inside `Guard` or their own `try`/`catch`: an error is logged once per feature, and stock behaviour goes on.
- If the solver throws, it is off for that avatar until the avatar is loaded again.
- If `SolvePatch`, `WornUpdatePatch`, `DequipPatch`, `SavePatch` or `DuplicatePatch` can't be applied, streaming is not
  allowed.
- Log: `BepInEx\LogOutput.log` (BepisLoader), the game's `Logs` folder (ResoniteModLoader), `MonkeyLoader\Logs`
  (MonkeyLoader).
