# How Better FBT works

What the mod does differently from vanilla Resonite, why, and how much it helps. Anything not mentioned works as in
vanilla. For the code, see [TECHNICAL.md](TECHNICAL.md).

> **What the numbers mean.** They come from running Resonite's own IK code (2026.12.24.1224) and the mod's solver on the
> same 400 computer-made poses. They show how accurate the solvers are, not how the mod feels. The current version
> **has not been tested in VR yet**.

## In short

| | Vanilla | Mod |
|---|---|---|
| Calibration | Fit your trackers to a mannequin, then adjust each avatar by hand | Stand inside your avatar once; every avatar is fitted from that |
| IK | Resonite's VRIK | The mod's own solver, on your avatar |

With all eight trackers (hips, chest, feet, knees, elbows), this is how far each solver is from the real pose on average,
on human-sized avatars:

| | Vanilla | Mod |
|---|---|---|
| Hips rotation | 10.3° | 0.0° |
| Chest rotation | 6.0° | 0.0° |
| Elbows | 4.1 cm | 0.3 cm |
| Knees | 1.3 cm | 0.2 cm |

Vanilla got a perfect calibration here, so this is the IK alone. The worst cases, and where vanilla is better, are
[further down](#all-results).

## Calibration

You still T-pose and pull both triggers. The rest changes:

| | Vanilla | Mod |
|---|---|---|
| What you line up with | A mannequin | Your own avatar |
| Fitting the avatar | A second step: drag handles for hips, feet and knees | Automatic, for every tracked point |
| Another avatar | Adjust and save each one | Fitted when you put it on |
| Your height | The number typed in the settings | Measured from your headset |
| Avatar scale | By height, with a manual correction | By height, arm span, or a mix |
| Telling trackers apart | Fixed heights, for eyes at 1.6 m | Heights relative to yours; all trackers matched together |
| Only one foot found | Left out without a warning | Refused, and it says which foot is missing |
| Only one knee tracker | Not used | Used |
| Trackers turned off in the settings | No warning | It says so |
| On screen | Window, mannequin and platform in the world | One small panel that only you see |

**Why it fits better.** An avatar has a *proxy* slot for every tracked point: the target its IK reaches for. Calibration
is finding where that proxy belongs relative to your tracker. Vanilla goes through the mannequin: tracker to mannequin,
then mannequin to avatar by hand and eye. The mod places your avatar's rest pose around you and stores the offset from
each tracker straight to the avatar's own bone.

**Why once is enough.** What it saves describes your body: where your head, hands and trackers were. For another avatar it
repeats the calculation with that avatar's bones.

**Who notices the detection.** Mostly short people. In simulated T-poses, vanilla's rule names every tracker correctly
from 1.5 m tall, but only half the time at 1.4 m. The mod was right for everyone from 1.3 to 2.0 m.

## Hips or head

Your spine and the avatar's are rarely the same length, so hips and head can't always both be in the right place. Vanilla
keeps the hips in place and bends the spine to make up for it. The mod lets you choose, also per avatar:

| Lock mode | |
|---|---|
| `Hip` | Like vanilla: the hips stay in place |
| `Head` (default) | The head stays in place; the hips move so the spine keeps its length |
| `Both` | The head stays in place; the spine bends first, and the hips move only when it can't reach |

## Solver

It replaces VRIK on your own avatar while your hips and both feet are tracked.

| | Vanilla | Mod |
|---|---|---|
| Spine bend | All in one bone | Spread over the spine and neck |
| Spine shape | Bent the solver's way, even when you stand still | The avatar's own curve |
| Chest tracker | A point to look at, so leaning sideways is lost | Full rotation |
| Elbow and knee trackers | Only the direction of the bend | Position and rotation; an elbow also moves the shoulder |
| Arm length | Stretches, already in a T-pose | Never changes; the shoulder helps to reach |
| Hands | Turn the chest | Don't, unless a hand is out of reach and there is no chest tracker |
| Moving with the thumbstick | Tracked feet can play the walk animation | Feet stay on the trackers |

Three of these can be seen directly in Resonite's code:

- **Spine bend.** `Spine.Bend` should give each bone a larger share, but divides two whole numbers, so every share except
  the last is rounded down to 0. A 46° bend becomes hips 0°, spine 0°, chest 46°.
- **Spine shape.** To connect hips and head, vanilla solves the spine like an arm, with a fixed bend direction. On an
  avatar whose spine curves by 2 cm, that turns the hips by 12° while you stand exactly as calibrated. With a perfectly
  straight spine the error is 0°, so how much you see depends on the avatar.
- **Arm length.** The arm starts to stretch at 90% of its reach. In a T-pose it is 5% too long, which pushes the elbow
  about 8 cm out of place.

If you turn the solver off, Resonite's IK runs with the mod's fixes for spine bend, chest tracker and elbows. The last two
rows of the table have their own switches.

## All results

Distance from the real pose, as average / worst. Lower is better.

| | Hips and feet: vanilla | Hips and feet: mod | All eight: vanilla | All eight: mod |
|---|---|---|---|---|
| Hips rotation | 12.3° / 29.9° | **0.0° / 0.0°** | 10.3° / 27.9° | **0.0° / 0.0°** |
| Chest rotation | 8.6° / 29.5° | **2.7° / 20.6°** | 6.0° / 14.3° | **0.0° / 0.0°** |
| Elbows | 5.0 / **9.6** cm | **3.4** / 10.2 cm | 4.1 / 7.9 cm | **0.3 / 2.3 cm** |
| Knees | 1.3 / **8.6** cm | **0.6** / 8.8 cm | 1.3 / 9.9 cm | **0.2 / 2.2 cm** |
| Feet | 0.1 / 1.7 cm | 0.1 / **0.4** cm | 0.1 / 3.1 cm | **0.0 / 0.4 cm** |
| Head | 0.5 / 2.3 cm | **0.0 / 0.0 cm** | 0.2 / 1.1 cm | **0.0 / 0.0 cm** |
| Hands | 0.0 / **0.0** cm | 0.0 / 0.2 cm | 0.0 / **0.0** cm | 0.0 / 0.2 cm |
| Hips position | 0.0 / **0.0** cm | 0.0 / 0.4 cm | 0.0 / **0.0** cm | 0.0 / 0.4 cm |

What this says:

- **More trackers, more gain.** Vanilla uses extra trackers only as hints; the mod follows them.
- **Untracked elbows and knees stay a guess.** The mod guesses better on average, but its worst cases are slightly worse
  than vanilla's.
- **Vanilla is more exact for hands and hips position**, by at most 4 mm. The mod gives that up to keep bone lengths and to
  ease joints into full stretch instead of snapping.

How the test was made, its limits, and how to run it yourself: [TECHNICAL.md](TECHNICAL.md#9-evidence).

## What others see

Every player's game works out your IK by itself, from your synced tracking data and the offsets on your avatar. So by
default, players without the mod get:

- **Yes:** your calibration, scale and lock mode.
- **No:** the solver and the fixes. They see vanilla's IK with your calibration.

With **Show to others** on `Streamed` (experimental), the mod sends your finished pose through value streams, so everyone
should see the solver. It hasn't been tested with other people yet.

Settings, files and installation are in the [README](README.md).
