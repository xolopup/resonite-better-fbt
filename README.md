# Better FBT

A mod for people with full body trackers in Resonite. It makes your avatar fit your body better, with a new
calibration, its own full-body IK, and fixes for the built-in IK.

**Status: not tested in VR yet.** See [What has not been tested](#what-has-not-been-tested).

More: [how it differs from vanilla, with measurements](HOW-IT-WORKS.md) and [how the code works](TECHNICAL.md).

## What it does

- **Its own calibration, instead of the game's window.** Your avatar stands around you in its own rest pose, and every
  tracker shows which body part it will be. You line up and pull both triggers. Every tracker is then tied to the avatar's
  own bones, not to a generic body.
- **One calibration for all avatars.** The next avatar you put on is fitted from the same calibration. It is kept until
  the trackers are mapped differently.
- **Scale by height, arm span, or a mix.** It uses your measured head height, not the one typed in
  the game's settings.
- **Lock modes**, for when your spine and the avatar's are not equally long:
  - `Hip`: the game's normal behaviour.
  - `Head` (default): the hips move so that the spine keeps its length.
  - `Both`: the spine may bend; the hips only move when the head would be out of reach.
- **Fixes for the built-in IK**: the whole spine bends instead of only the chest, a chest tracker's sideways lean counts,
  and elbow trackers also move the shoulder.
- **While your hips and feet are tracked**: hands no longer turn the chest, and feet do not play the walk animation.
- **Its own IK (custom solver)**, on by default while your hips and feet are tracked. It bends the whole spine, uses chest,
  elbow and knee trackers fully, moves the shoulders, and keeps working when you lie down. The fixes above are the
  fallback for when it is off.

It works with avatars that use the normal Resonite IK (VRIK). Avatars converted to StrikePose are left alone.

## Install

Close Resonite and get the package for your mod loader from the releases. Use only one of them.

| Mod loader | Package | Where it goes |
|---|---|---|
| BepisLoader | `...-BepisLoader.zip` | Import it in Gale as a local mod. By hand: put its `plugins\BetterFbt` folder into `BepInEx\plugins`. Also needs BepInExResoniteShim and BepisModSettings |
| ResoniteModLoader | `...-ResoniteModLoader.zip` | Unpack it into the game folder; the DLL ends up in `rml_mods` |
| MonkeyLoader | `...-MonkeyLoader.nupkg` | Put it into `MonkeyLoader\Mods` as it is |

To remove the mod, delete what you added.

## Build and release

You need the .NET 11 SDK, but not Resonite.

    dotnet msbuild Package.proj

This puts all three packages into `build`. To build and copy straight into Gale's "Default" profile:

    dotnet build src/Loaders/BepisLoader -c Release -p:CopyToPlugins=true

GitHub does the same for every push to `main` and every pull request. To release:

1. Change `<Version>` in `Directory.Build.props`.
2. Run the tests that need the game; GitHub can't. [How](TECHNICAL.md#run-it-yourself)
3. Push a tag with that version, such as `v0.3.0`. GitHub makes a release with the three packages.

## Calibrate

1. Put on your avatar, turn on all trackers, and stand up straight.
2. Open the full body calibrator from the game. Instead of the game's window, the mod's calibration starts at once: your
   avatar stands around you, and a small panel is in front of you.
3. Check the markers. Every tracker has one, visible through the avatar:
   - green: will be used, with the name of the body part
   - grey: not on your body
   - red: switched off in the game's settings, or not tracking
4. Stand inside the avatar: feet in its feet, facing the same way, arms out to the sides.
5. Let go of the triggers, then pull both.

The panel says what to do, or what is wrong, such as a missing foot tracker. If something is wrong when you pull the
triggers, the calibration goes on and you can try again. At the end it shows how many trackers are used, with a button
**Again**, and goes away after a few seconds.

To stop, press **Cancel** or the red ✕ or open the calibrator again; everything goes back to how it was. It also stops when you take
the avatar off, respawn, go to another world, or do not finish within three minutes.

Every calibration maps all trackers again, also those that had a body part before.

The panel has two buttons to choose the scale and lock mode for only the avatar you wear; each press goes to the next choice. Only you see the avatar's rest
pose, the markers and the panel.

To use the game's own calibrator, turn off "Use the mod calibration" in the settings. If you fit an avatar by hand in the
game's own avatar calibration, the mod leaves that avatar alone until it is loaded again.

## Settings

In the game's settings, under the mod settings.

| Setting | Default | |
|---|---|---|
| Use the mod calibration | on | Off: the full body calibrator opens the game's own window |
| Use calibration for every avatar | on | Fits every avatar you put on |
| One trigger is enough | off | |
| Countdown | 0 (off) | Finishes by itself after this many seconds |
| Avatar scale | Height | `Height`, `ArmSpan` or `Blend`. Arm span needs a T-pose while calibrating |
| Arm span share | 0.5 | For `Blend` |
| Lock mode | Head | `Hip`, `Head` or `Both` |
| Bend the whole spine | on | |
| Full chest tracker rotation | on | |
| Elbow trackers move the shoulder | on | |
| Apply to | OwnAvatar | `Everyone` also fixes other people's avatars, on your screen only |
| Hands do not turn the chest | on | |
| No walk animation on tracked feet | on | |
| Use the custom solver | on | Off: the built-in IK with the fixes above |
| Show to others | Local | `Local`: only you see the custom solver. `Streamed`: everyone does (experimental) |
| Shoulder movement, Soft reach, Twist spread | 1 | How strong each effect is, 0 to 1 |
| Keep spine curve | 1 | Only for lock mode `Both` |
| Elbow angle, Knee angle | 0 | Turns elbows and knees that have no tracker, in degrees |

## What others see

Every client calculates the IK of every avatar by itself, so people without the mod only see what is sent to them.

| | People without the mod |
|---|---|
| Calibration and scale | Yes |
| Lock modes | Yes |
| Hands do not turn the chest, no walk animation | Yes |
| Spine, chest and elbow fixes | **No.** Only you, or others who have the mod and set "Apply to" to `Everyone` |
| Custom solver, `Local` | No. Others see the built-in IK with your calibration and lock mode |
| Custom solver, `Streamed` | Meant to be visible to everyone. Experimental |

## What is stored

- **On the avatar**: the calibration (target positions and height compensation), as with the game's own calibrator. If
  you save the avatar while or after wearing it, the calibration is saved with it.
- **On your computer**: `resonite-better-fbt.capture.json` and `resonite-better-fbt.avatars.json` in the mod loader's config folder
  (`BepInEx\config`, `rml_config` or `MonkeyLoader\Configs`).
- **In the game's tracker settings**: the mapping of trackers that the mod mapped.

The "while tracked" changes are taken back when you take the avatar off, save it or copy it. If somebody else copies
your avatar while you wear it, their copy has these two values changed.

## What has not been tested

Automatic tests cover the custom solver, also compared with the game's own IK, the calibration geometry, both together,
and that every patch fits the installed game version (2026.12.24.1224). First use in VR found a calibration bug, see [BUGS.md](BUGS.md).
Not confirmed in VR yet:

- the mod in the running game with ResoniteModLoader or MonkeyLoader; so far each loader only loaded it in a test
- the calibration view (new in 0.2.0): the markers, the panel and its buttons, and that the game's window stays away
- the calibration from start to end, with real trackers
- how the custom solver, the lock modes and the elbow fix feel
- whether others see the lock modes smoothly
- `Streamed`: giving the bones to the streams and back, with other people and with people who join later

[How to run the tests](TECHNICAL.md#run-it-yourself). None of them starts the game.
