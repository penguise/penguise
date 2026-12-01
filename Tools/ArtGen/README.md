# ArtGen

The penguin, outfit and igloo art is drawn from code: Python writes SVG, ImageMagick renders it to PNG.
These scripts regenerate every sprite in `Assets/Sprites/Characters` and `Assets/Sprites/Props`
exactly (pixel for pixel), so change the art here, never by hand-editing the PNGs.

Unity does not import this folder (it lives outside `Assets`).

## Requirements

- Python 3.12 with Pillow
- ImageMagick 7 (`magick` on `PATH`) with SVG support

Run the scripts with `python -I <script> ...`. Each script adds its own folder to the import path. Outputs go to the
folders you pass, so write to a scratch folder and copy the results into `Assets` yourself.

## Penguin (`penguin/`)

| Script | Purpose |
| --- | --- |
| `penguin.py` | Base penguin parts (feet, flippers, body, belly, eyes, beak) as separate SVG groups |
| `outfit.py` | Beanie and sweater (white, tinted per player in game), plus the flipper clip paths for dressing |
| `run.py` | Run cycle rig: kinematics, springs, and a per-point deformation field. Also the cloth skinning at the near armhole |
| `idle.py` | Idle clips on the same rig: the shared breath plus fidgets (blink, double blink, flap, stomp, look) |
| `export_penguin.py <out>` | `Penguin.png`, `PenguinOutfit.png` (1024 canvas), and the `PenguinRun.png` / `PenguinOutfitRun.png` sheets (4x4 of 256 px) |
| `export_idle.py <work> <out>` | Renders the idle frames into `<work>/tmp` and packs `PenguinIdle0..3.png` / `PenguinOutfitIdle0..3.png` (8x8 of 256 px) |
| `preview_idle.py <work>` | After `export_idle.py`: one GIF per clip, a contact sheet, and an 8-penguin group GIF with random phases |
| `faint.py` | Knocked-out clips on the idle rig: dizzy walk loop (spiral eyes, stars), the fall backwards, lying down. Timings must match `PenguinRunner.cs` |
| `export_faint.py <work> <out>` | Renders the knocked-out frames into `<work>/tmp` and packs `PenguinDizzy/Faint/Down.png` and their `PenguinOutfit…` sheets (cropped cells). Prints each sheet's cell size and feet pivot, and the timings |
| `preview_faint.py <work> [loops] [color]` | After `export_faint.py`: the dizzy walk, fall and lying as one GIF plus a contact sheet |
| `fish_catch.py <work> [color] [game]` | Ice fishing clips on the idle rig: catch (fish pops into a "+1") and miss (bare hook, sad). Previews them at a drawn hole, or with `game` at the background hole's geometry |
| `export_fishing.py <work> <out> [GameGround.png]` | Renders the fishing clips at the game's hole and packs `PenguinFishCatch/Miss` (body with rod), `PenguinOutfitFishCatch/Miss`, `FishTackleCatch/Miss` (line, float, fish; untinted, in front) and `FishEffectCatch` / `FishEffectCatchFlipped` (sparkles and "+1", unlit; the flipped sheet's "+1" is pre-mirrored). Prints cell sizes, pivots and each layer's first frame; with the background, also writes GIFs of both sides on the real hole |
| `slide.py <work> [color] [pose]` | Belly slide on the idle rig (run, prep, dive, slide, rise, stand); previews it, or only the lying pose |
| `export_slide.py <work> <out> <cs>` | Renders the game's three slide clips about a moving reference (feet standing, body middle lying): intro (out of the run, dive, one loop on the belly; 25 fps by time), loop (24 frames over one loop distance) and outro (slow-down, rise, settle; by time). Packs `PenguinSlide_<n>` / `PenguinOutfitSlide_<n>` and writes `PenguinSlideClip.cs` (frame counts, lengths, per-frame distance and lying share). Prints cell size and pivot |
| `check_run_cover.py <work> [frames]` | Run frames: counts body pixels showing where the sweater should cover |
| `check_face.py <work>` | Run frames: the outfit never covers the beak or the eyes |
| `check_idle_cover.py <work>` | After `export_idle.py`: counts body pixels showing below the collar in every idle frame |

Every animated path uses absolute `M`/`C`/`L`/`Z` commands only, because the deformation moves path points one by one.

Every body and outfit layer shares one canvas and pivot. Unity imports them with:

- Still sprites: 1250 pixels per unit, custom pivot (0.5, 0.0156), which is the feet.
- Sheets: sliced into 256 px cells with the same pivot, at 312.5 pixels per unit.
  - Run sheets: `PenguinRun_00..15`.
  - Idle sheets: `PenguinIdle_000..251`, numbered across sheets.
- Clip order and frame counts must match `PenguinIdle.cs`; frame timings must match `PenguinRunner.cs`.
- Fishing sheets: cells cropped per clip and layer (printed by `export_fishing.py`), 312.5 pixels per unit, sliced
  `<sheet>_0..n` numbered across a layer's sheets (`PenguinFishCatch_0.png`, `_1.png`). Tackle and effect sheets
  leave out empty frames: their sprite 0 is clip frame `first` (`PenguinRunner.CatchTackleFirst` and so on). The
  stand distance (`GAME_STAND`) must match `GameLayout.FishingStand`; frame counts must match `PenguinRunner.cs`.
- Knocked-out sheets: cells cropped per clip (sizes and pivots printed by `export_faint.py`), sliced
  `PenguinDizzy_00..23`, `PenguinFaint_00..28`, `PenguinDown_00..35` (outfit sheets alike), same 312.5 pixels per unit
  and feet pivot.
- Slide sheets: 255 x 283 px cells, 8 per row, custom pivot (0.470588, 0.053004) (printed by `export_slide.py`), 312.5
  pixels per unit, sliced `PenguinSlide_0..131` / `PenguinOutfitSlide_0..131` numbered across the three sheets. Copy the
  generated `PenguinSlideClip.cs` to `Assets/Scripts/`.

## Igloo (`igloo/`)

| Script | Purpose |
| --- | --- |
| `igloo.py <out.svg> [door deg]` | Igloo from a small 3D model with an orthographic camera (tunnel turned 25°, camera 23.6° up) |
| `export_igloo.py <out>` | `Igloo.png` (doorless body, 1254 canvas), `IglooDoorFront.png` / `IglooDoorBack.png` (cropped), `IglooWindowDark.png` (lamp-off window pane, cropped, centre pivot), `IglooWindowHeal.png` (mint heal pane, same crop), the heal particles `HealPlus.png` / `HealSparkle.png` (128 px, centre pivot), `IglooWindowPoison.png` (lime poison pane, same crop), `PoisonBubble.png` / `PoisonPop.png` (128 px), `TorchSpot.png` (flashlight spot, canvas scale) and `StealFish.png` (fish with "-1", 320 px wide), all centre pivot. Checks that the flashlight spot stays inside the window hole. Prints the door pivot, hinge, window, pane centre, dome apex and axes |
| `export_doorway.py <out>` | `IglooDoorway.png`, the doorway mask with its pivot on the hinge. Prints the ground-plane numbers used by `IglooGround.cs` |
| `export_outline.py <work> <out png>` | `IglooOutline.png`: the closed igloo's outer outline as a white band (covers the 7 px ink line and grows 10 px outward; same canvas, pivot and import settings as `Igloo.png`), tinted by `GameLayout.SetIglooMark` |
| `igloo_hull.py <Igloo.png> 0.8` | Prints `GameLayout.IglooHull` (convex hull, alpha >= 64) as C# |
| `preview_door.py <out>` | Door open/close flipbook SVG and frames |
| `preview_action.py <work> [seconds]` | Night action seen from outside (lamp flicker and shake) as day/night GIFs plus a timeline; its curves match `IglooAction.cs` |
| `preview_heal.py <work> [seconds]` | Night heal seen from outside (lamp dims, heartbeat swell with a mint window glow, hop, rising plus signs and sparkles) as day/night GIFs, key frames and a timeline; its curves and particles match `IglooAction.cs` (`Kind.Heal`) |
| `preview_steal.py <work> [seconds]` | Night theft seen from outside: the lamp is turned down, a flashlight spot wanders in the dark window, tiptoe creaks, a glint, then a fish with "-1" floats off the dome. Its curves match `IglooAction.cs` (`Kind.Steal`) |
| `preview_poison.py <work> [seconds]` | Night poisoning seen from outside: the lamp dims, the window glows a sick lime and pulses unevenly, the igloo sways slowly, purple bubbles rise from the dome and pop. Its curves and bubbles match `IglooAction.cs` (`Kind.Poison`) |
| `cue_render.py` | Shared renderer for `preview_steal.py` and `preview_poison.py`: day/night GIFs, key frames and timeline |

Igloo sprites (action particles too) are 300 pixels per unit. The body's pivot is the base center. The door and doorway pivots are on the hinge. When the igloo art changes:

1. Re-export with `export_igloo.py` and `export_doorway.py`.
2. Update the printed fractions in `GameLayout.cs` (`IglooWindow`, `IglooWindowDark`, `IglooDoorHinge`, `IglooApex`), the door sprites' pivot, and `IglooGround.cs`.
3. Regenerate `IglooHull` with `igloo_hull.py`.
4. Run `GameLayoutChecks.Run()` in the Editor.

## Ice hole (`hole/`)

| Script | Output |
|---|---|
| `export_hole_glow.py <GameGround.png> <out png>` | `HoleGlow.png`: soft white light over the hole's water, cut from the background art (400 px per reference unit, centre pivot on `GameLayout.FishingWater`), tinted by the night target choice |
