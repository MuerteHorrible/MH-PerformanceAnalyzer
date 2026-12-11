# MH Performance Analyzer

Find out what makes Railroader stutter: record a session and get an offline report of frame times, lag spikes, memory and how much main-thread time each mod takes.

It is meant for players who want to know whether a mod, a setting or the game itself causes hitches, and for modders who want to check what their mod costs.

## How to use

1. Open Preferences > Mods > MH Performance Analyzer.
2. Optional: type a session label, for example `seasons off`.
3. Click **Start recording**, then play (or leave the game idle) for a few minutes.
4. Click **Stop recording**. Quitting the game also stops it and writes the report.
5. Click **Open report**.

Nothing is recorded until you click Start. Recording stops when you click Stop or quit the game.

## Benchmark run

A benchmark run takes the camera on the same trip every time, so two runs see the same scenery in the same order and compare fairly. Use it to test a mod, a setting or a game update: one run before the change, one after.

1. Load a game on the standard map and open Preferences > Mods > MH Performance Analyzer.
2. Under **Benchmark**, choose the **Length**: 5 km (about 3 min), 10 km (about 6 min) or the full route from Sylva to Bryson (28 km, about 16 min).
3. Click **Run benchmark** and close the menus. A message at the bottom of the screen tells you what it is doing.
4. The game's fly camera jumps to Sylva, waits until the scenery around it has loaded, then follows the main line towards Bryson at 108 km/h, 40 m above the track, while it records.
5. At the end you get your camera back and the session is saved with the label "benchmark", for example `benchmark sylva-5km`.

- Moving the camera, switching camera or pressing Esc cancels the run straight away and gives the camera back. The recording is kept, labelled `benchmark cancelled`.
- The run only moves the camera. It does not pause the game or change the time, the weather, your trains or your save.
- Longer runs catch more spikes, so their comparisons are more reliable. With the short run, record two runs before and two after a change.
- Other things still differ between runs: the time of day, the weather and trains moving around. A save made only for benchmarking keeps those the same too.

## The report

The report opens in your web browser and works offline. Every figure is stored inside the page.

- **Findings and steady play:** findings from fixed rules (info, warning, suspect), frame times while playing, CPU and GPU time, your graphics settings and the loaded mods.
- **Timeline record:** one point per second for frame time, CPU main and render thread, GPU, memory, garbage collection and draw calls. Red ticks mark spikes; click one to see its record.
- **Spikes:** every spike with its frame time, state (gameplay, loading, saving and so on), CPU and GPU time, and the mod that took the most time in that frame. You can group the spikes by mod.
- **Mod time:** main-thread time of the busiest mods over the session, and every timed method.
- **Session comparison:** the last recorded session against an earlier one, lined up on time since the world loaded, with checks for whether the two are comparable (same mods, same view). Two benchmark runs of the same length line up by distance along the route instead, so the same bridge is at the same place in both.
- **Summary:** the same figures as text.
- **ai-report.md:** a copy button for a ready-made prompt with this session's figures, to paste into any AI assistant if you want a second opinion. An AI's answer is its own interpretation: check it against the figures before you act on it.

There is a light and a dark mode.

## Settings

All in Preferences > Mods > MH Performance Analyzer, and with MH Hub installed also in the F9 window, in the Settings tab. Hover over a setting to see what it does and its default. The ones under Recording settings apply from the next Start.

- **Recording**, **Report** and **Output folder:** start or stop a recording, open the newest report, open the Output folder.
- **Session label:** added to the next session's folder name.
- **Benchmark:** the **Length** (5 km, 10 km or the full route) and **Run** (see Benchmark run).

Recording settings:

- **Per-mod timing:** times the code of other mods. Switch it off to record frame times only.
- **Only these mods** and **Skip mods:** mod ids, comma separated. They cover Relay scripts too.
- **Skip methods:** `Namespace.Type.Method`, comma separated; a Relay script is written like `rex/seasons:Main.rl`.
- **Calls per frame:** a method called more often than this per frame stops being timed, to keep the cost low.
- **Spike threshold (ms)** (33.3), **Spike multiplier** (x 3 the recent median) and **Spike cooldown (ms)** (500): what counts as a spike.
- **Memory sample (s):** how often memory is read.
- **Sessions to keep:** older sessions are deleted automatically. Labelled sessions are never deleted.
- **Defaults:** Reset puts every setting on the card back to its default.

## Files

Everything is in the mod's own `Output` folder. **Open Output folder** opens it.

- `index.html`: the report for your newest 30 sessions, with the session picker.
- One folder per session, named after the date, time, map and label: `report.html`, `summary.md`, `ai-report.md`, `report.json` (all figures), `frames.csv` (one row per second; benchmark runs add the distance along the route), `spikes.jsonl` (one line per spike), `mod-timing.csv`, `mods.json`, `system.json` and `session.json`.
- `settings.json`: your settings. Created with the defaults at the first start; after that the mod always uses yours, adding any new settings with their defaults. A file it cannot read is kept as `settings.json.broken` and a fresh one is written. The game log and console say which happened.

## Privacy

- The mod reads and writes only inside its own `Output` folder. It does not read, list or write anything else on your computer.
- No network access. It does not start other programs. The report and the Output folder open only when you click their buttons.
- It records only what explains performance: frame and thread times, memory, the loaded mods and their versions, the game's graphics settings and the camera position. No CPU or GPU model, screen resolution, operating system, user name, computer name, file paths or save names.

## Cost

With per-mod timing on, the mod adds well under 0.15 ms per frame while recording, and nothing when it is not recording. Its own spikes (setting up the timing) are labelled MH-PA and kept apart from gameplay spikes.

## Good to know

- Only gameplay spikes matter for mods. Loading, saving and world teardown always hitch.
- Per-mod times are upper bounds: a game method that a mod patches is timed as a whole and listed under every mod that patches it.
- Rendering work a mod adds (models, textures, shaders) does not show up as mod time. To test it, record two sessions on the same save and view, one with the mod and one without, restarting the game in between, and compare them.

## Requirements

- Railroader 0.6.3.
- "Allow DLL Mods" switched on in the game's mod settings.

## Installation

Unzip so that the folder `MH-PerformanceAnalyzer` sits in your Railroader `Mods` folder, start the game and tick it in the game's mod list, then restart. The game log line "MH Performance Analyzer loaded" confirms it.

## Removing the mod

Delete the folder. It changes nothing in your saves. Your recorded sessions are inside the folder, so copy `Output` first if you want to keep them.

## Credits

Made by MuerteHorrible.

## Changes in 1.3.0

- New: the report flags whole-game stalls (many unrelated mods slowed in the same frame) instead of blaming whichever mods happened to run.
- New: the settings also appear in the F9 Hub's Settings tab.
- Changed: Only these mods, Skip mods and Skip methods also apply to Relay scripts; setting names carry their units.
- Changed: index.html keeps per-method timing only for the newest session.
- Fix: the once-a-minute summary no longer counts against other mods; a failed folder rename at Stop still writes the reports; a failed benchmark start puts the camera back; repeated recorder errors stop recording properly.
- Updating from 1.2.0: unzip over the old MH-PerformanceAnalyzer folder in Mods; your settings and Output folder stay.

## Changes in 1.2.0

- New: settings.json is created with the default settings at the first start, and a new version adds its new settings to your file without changing the others.
- New: a settings.json that cannot be read is kept as settings.json.broken instead of being overwritten later.
- New: one line in the game log and console says whether your settings.json was created, used or could not be read.
- Changed: the Preferences > Mods card has the same layout as the other MH mods: buttons in rows, Benchmark and Recording settings groups, shorter names, defaults in the tooltips and a Defaults row with Reset.
- Updating from 1.1.1: unzip over the old MH-PerformanceAnalyzer folder in Mods. Your own files (the Output folder with settings.json and your sessions) are not in the zip and stay.

## Changes in 1.1.1

- Docs: the mod list description mentions the benchmark run.

## Changes in 1.1.0

- New: benchmark run. The camera follows the main line from Sylva towards Bryson at 108 km/h while recording, so every run sees the same scenery. Choose 5 km, 10 km or the whole 28 km.
- New: Session comparison lines up two benchmark runs of the same length by distance along the route.
- New: ai-report.md lists every loaded mod with its version, including mods that were not timed.
- Changed: tidier settings panel, with the explanations in tooltips.
- Changed: report layout and readability: the page fits the window, chart lines in colours checked for colour-blind readers, Summary tables sized to their contents, spikes grouped by mod on request.
- Docs: copyright line in the report, and a reminder above the AI prompt that an AI's answer is its own interpretation.

## Changes in 1.0.0

- New: first release.
