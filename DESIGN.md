# Better FBT: design

Mod for BepisLoader, ResoniteModLoader and MonkeyLoader that improves full-body tracking in Resonite. Target build: 2026.12.24.1224, .NET 11.

## Constraint that decides everything

`VRIKAvatar.OnCommonUpdate` solves the IK on every client separately. So:

- **Synced data** (proxy "Target" offsets, `HeightCompensation`, VRIK sync fields) reaches everyone, with or without the mod.
- **Solver patches** only change what clients with the mod see.

Each feature below says which kind it is. The README must say it too.

## 1. Calibration: stand inside your avatar (synced)

Stock: trackers are mapped to a generic body, then the avatar's bones are pulled to that body's joints.

New flow, started with the button that used to open the full body calibrator:

1. The equipped avatar is shown in its rest pose at its real scale. It stands on the floor under the headset and
   follows head position and yaw.
2. The user lines up and pulls both triggers (one trigger, or a countdown, as an accessibility option).
3. Unmapped trackers are classified and mapped. Reference heights come from the measured head height, not the
   stock hardcoded 1.6 m.
4. The **user capture** is stored: head pose plus every tracked body node pose, relative to a root on the floor under
   the head, facing head yaw.
5. For each proxy: `offset = capturedNode^-1 * avatarRestBone`, with the avatar rest pose placed at the capture root.
   At the calibration pose every IK target then lies exactly on the avatar's own bone.

The capture belongs to the user, not to an avatar. Any avatar equipped later gets its offsets computed from the same
capture (setting, on by default). It is saved on disk with the tracker mapping it was made with, and is not applied
when that mapping has changed.

Scaling: `Height` (stock), `ArmSpan`, or a blend. The user's arm span is measured from the controllers during a T-pose
capture; without a plausible T-pose, fall back to height and say so. Per-avatar overrides (scale mode, lock mode) are
saved locally, keyed so that two different avatars cannot be confused.

A cancel or failure restores every value that was touched.

### Own calibration view, instead of the stock window

The mod has its own calibration and solver, so the stock calibrator (window, mannequin, platform, blue body parts) is
misleading, and its window writes old offsets back (BUGS.md, 3). The user wants it gone, and a window or 3D view only
where it is useful: the VRChat way, the user sees the tracker positions and lines up with the avatar in a T-pose.

- **Opening.** Every way to open the stock calibrator ends in `FullBodyCalibrator.OnAttach` for the local user. A patch
  there removes the stock object and starts our calibration at once, in that world. Doing it again while calibrating
  cancels (the stock button toggles too). Stock calibrators of other users are never touched. A stock calibrator of the
  local user that is still open is removed when ours starts, so nothing needs to be synced to it (`StockCalibrator` and
  the buttons in the stock dialog go away).
- **Switch.** "Use the mod calibration" (on). Off: the stock calibrator opens untouched, without our buttons. The same
  when ours cannot be started because of an exception. An avatar without VRIK, or desktop mode, gets a message from us.
- **What the user sees while calibrating**, all of it local slots, nothing is synced and nobody else sees it:
  - The avatar in its rest pose (as before; the only synced thing is the scale).
  - One marker per tracker at its real position, visible through the avatar, with a label: the body part it will become,
    computed live by the same `TrackerPlan` that is used at the end. Green: will be used. Grey: not on the body. Red:
    switched off in the settings, or not tracking. A tracker kilometres away gets no marker.
  - One small panel in front of the user, following lazily, readable but not in the way of the feet: title "Better FBT", one status line (what to do, or the problem, such as the missing foot), and the buttons Cancel, scale of
    this avatar, lock mode of this avatar.
  - It looks like every window of the game: the layout, sizes, colours and official graphics of `RadiantUI_Panel` and
    `RadiantUI_Constants`. Their code cannot be called, because it creates synced shared components, so the same window
    is built from local parts. Differences: no pin button, and it cannot be grabbed. Marker and status colours are the
    game's Hero green and red, and its middle grey.
  - Scale and lock mode are one button each; a press goes to the next choice. The user tried `<` and `>` in mockups and
    chose the single button. All buttons have fully round ends, unlike the small corners of the game's buttons.
  - One space (24) everywhere, around the content and between all parts of it, instead of the game's uneven 32, 16
    and 8. Cancel has red text and Again blue text (Hero colours) on normal grey buttons;
    coloured buttons were too loud or looked disabled. Messages are one short line.
- **Status before the triggers.** The problem of the live `TrackerPlan` is shown while lining up, not only afterwards.
- **After it.** The panel shows "Done: 3 trackers." for a few seconds, with a button "Again", then goes
  away. A problem at the trigger pull keeps the calibration running and shows the problem, instead of ending it.
- **A trigger that presses a button of the panel** does not count for finishing.
- Everything goes away on cancel, finish, world change, dequip, respawn, timeout and exceptions.

## 2. Hip/head lock modes (synced)

Runs on the wearer only, and moves the hips target:

- `Hip`: stock behaviour.
- `Head`: the hips move along the hips-head line so that distance stays at the calibrated spine length.
- `Both`: the spine may bend when compressed; the hips only move when the head is out of the spine's reach.

The corrected hips must not cost a sync message per frame: use the engine's streams, as body nodes do. Nothing that the
mod adds may be saved with the avatar or stay behind after dequip.

## 3. Stock solver fixes (only seen by clients with the mod)

- **Spine bend**: `IKSolverVR.Spine.Bend` with `uniformWeight: false` divides two ints, so the last bone gets the whole
  rotation. Spread it so that the total still equals the target rotation. A plain float cast is wrong, because rotating
  a bone also rotates its descendants, and the shares would add up to more than 1. Leave the pelvis out while a hips
  tracker drives it.
- **Chest tracker**: stock uses a point only, so roll is lost. Use the chest proxy's full rotation.
- **Elbow trackers**: stock only sets the bend direction. Also rotate the shoulder towards the tracked elbow, with
  limits.

Setting: apply to own avatar (default) or to everyone.

## 4. Settings applied while full body is active

- `RotateChestByHands` = 0 on the worn avatar.
- Body horizontal angle = 0, so tracked feet do not play the walk animation.

Both can be turned off, and the original values are restored on dequip. The user's saved Resonite settings are not
changed.

## 5. Full custom solver (the main solver)

Goal: the best full-body IK Resonite can have. Do not cut anything because StrikePose may replace it one day.
StrikePose as shipped is not used: it ignores knee and elbow targets and has no chest step. Ideas may be taken from it,
code may not be copied. Sections 2 and 3 improve the stock solver and are the fallback when this one is off.

### Solver (`src/Solver`, no engine dependency)

- Head exact in position and rotation, unless lock mode `Hip` is chosen and the spine cannot reach.
- Lock modes `Hip`, `Head`, `Both` as in section 2.
- Spine: bend and twist spread smoothly over all spine bones and the neck, no neck scrunch, no hunchback, natural
  curve kept from the rest pose. Chest tracker used fully (rotation always, position in `Both`).
- Shoulders move with the hand and, more strongly, with an elbow tracker.
- Elbows and knees: tracked position when there is one; otherwise a stable estimate from hand/foot rotation and body
  orientation. No flips, also when lying, on the side or upside down. No assumption that up is world up.
- Soft reach near full extension, so knees and elbows do not pop.
- Proportions unlike a human (short legs, long torso, big head) must stay well behaved.
- Forearm and upper arm twist spread; optional toes, shoulders, neck, chest and extra spine bones.
- Continuous: a small input change gives a small output change. Never NaN. No allocation per solve.

### Showing it to others

Two modes:

- `Local`: only the wearer sees it. Nothing on the avatar changes.
- `Streamed`: the solved bone rotations and the hips position go out through value streams that drive the bones, and
  stock VRIK is paused for everyone. People without the mod see the result, also when they join later.

`Streamed` has to be fully reversible: on dequip, mode change, exception, loss of trackers, avatar save or duplicate,
and respawn, the stock VRIK has its bone drives back and nothing from the mod is saved in the avatar. `Local` is the
default until `Streamed` has been tested in VR.

## Rules

- All geometry lives in classes without engine state, with tests.
- A test resolves and applies every Harmony patch against the installed game DLLs.
- Every feature has its own switch. An exception in a patch logs once and falls back to stock behaviour.
- Decompiled game code never goes in this folder.
