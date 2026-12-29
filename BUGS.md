# Bugs

## 1. "Calibrate inside your avatar" leaves out trackers, and the avatar is crunched

Found 2026-12-29 in version 0.1.0, on the first use with real trackers. Fixed in 0.1.1. Confirmed in VR: all three trackers were mapped.

- Happens: the mod says "Done: Hips, RightFoot." with three trackers worn, the calibrator window says "Feet: No Tracker
  Mapped", and the avatar is crunched. Expected: every tracker on the body is mapped, or the calibration stops and says
  which one is missing.
- To see it: wear hips and both feet, with one foot not mapped in the game's settings. Open the full body calibrator,
  press "Calibrate inside your avatar", and pull both triggers.
- Evidence: log line `Calibrated 2 trackers`. The left foot tracker was tracking at the left foot
  (0.07 m high), without a body part. The saved right foot node was 0.12 m below the floor. The avatar's right foot
  target was 0.26 m off and turned by about 120 degrees; the left one was normal.
- Cause (confirmed in the game's code and in the running world), three faults that add up:
  1. `CalibrationSession.Finish` skipped trackers without `IsDeviceActive`. The game sets that only for trackers that are
     mapped already (`VR_Manager`: `IsDeviceActive = ShouldMappingBeActive`), so a new tracker was never mapped.
  2. Existing mappings were kept, also when the tracker is now worn differently.
  3. One foot was accepted. The game then simulates both feet, and the offset made for the tracker bends the simulated
     foot.
- Fix: each calibration maps all trackers from nothing, as the game's own one does (`TrackerPlan`). One foot alone is
  refused with a message, and a saved calibration with one foot is ignored. The log lists every tracker, its position
  and what it became.
- Scope: new with this mod. The game's own T-pose calibration is not affected. Avatars saved after such a calibration keep
  the wrong foot target until they are calibrated again.
- Also part of it: the trackers were switched off in the game's settings, see bug 2. That alone made the game simulate the
  feet in that session.
- Not the cause: a fourth tracker reported a position 9 km up. It is ignored, because it is not on the body.
- Done when: `dotnet run --project tests/Mod Plan` passes (it uses the same tracker layout), and in VR the
  window says "Hips: Tracker Mapped" and "Feet: Tracker Mapped" after the calibration.

## 2. Trackers that are switched off in the game are reported as "not found on your body"

Found 2026-12-29 in version 0.1.1. Fixed in 0.1.2, **not yet confirmed in VR**.

- Happens: "No trackers were found on your body. Check that they are on, then try again.", although all three are worn and
  tracking. Expected: the message names the setting that has them switched off.
- To see it: turn off Settings > Devices > Tracker Settings > Use Trackers, then calibrate inside your avatar.
- Evidence: the log had hips and both feet at the right places, each `-> none`. In the running world every tracker was
  tracking, but not active, also the ones with a mapping, and both feet were simulated by the game.
- Cause (confirmed by replaying the logged positions: they are assigned correctly unless switched off): the mod skips
  switched off trackers, which is right, but did not say so. Not known: whether "Use Trackers" or "Use Tracker" of each
  tracker is off.
- Fix: the message names both settings, and the log says "switched off" per tracker. The mod does not change the settings.
- Scope: the message is new with this mod. The switched off trackers are a game setting; the mod never writes it. The
  game's own calibrator does not warn about it either.
- Done when: `dotnet run --project tests/Mod SwitchedOff` passes, and in VR the message names the setting.

## 3. After calibrating, a tracker that was mapped before gets its old mapping back: foot backwards and off

Found 2026-12-29 in version 0.1.1. Fixed in 0.1.3, **not yet confirmed in
VR**.

- Happens: the mod says "Done", but the right foot points backwards and is 0.17 m below the floor, and the hips are off.
  Expected: every tracker keeps the mapping of the new calibration.
- To see it: with hips or a foot already mapped, open the full body calibrator, wear the tracker differently, and press
  "Calibrate inside your avatar".
- Evidence: right foot offset saved by the mod `-0.012 0.002 0.016`, in use `0.050 0.042 -0.199`, which is the old one.
  The left foot had no mapping before and was right.
- Cause (confirmed in the running world): the game's calibrator window holds a slot with the offset of every mapped
  tracker (`FullBodyCalibrator.Tracker.CalibrationReference`) and writes it to the settings whenever the two differ.
  Writing the new offsets into these slots by hand fixed the foot and the hips at once.
- Fix: the mod gives the new offsets to the open window as well (`StockCalibrator`). It also turns off "Use Symmetry" for
  trackers there, which would copy one foot over the other.
- Since 0.2.0 the mod's own calibration replaces the window, and a window that is still open is closed first. So nothing
  is left that writes old offsets back, and `StockCalibrator` is gone. Not yet confirmed in VR.
- Scope: new with this mod, since 0.1.1 maps mapped trackers again. Trackers without an old mapping are not affected.
- Done when: after calibrating twice in a row with a tracker turned in between, both feet point forward.
- Without the fix: press "Run T-Pose calibration again" in the window first. That removes the old mappings.
