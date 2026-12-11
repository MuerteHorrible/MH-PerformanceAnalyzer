using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using TMPro;
using UI.Builder;
using UI.PreferencesWindow;
using UnityEngine;
using UnityEngine.UI;

namespace MHPerformanceAnalyzer
{
    /// <summary>
    /// The MH Performance Analyzer section in Preferences > Mods: recording ON/OFF, the session label, links to the reports,
    /// and every setting. Uses the shared Mods tab convention (started by ashenmare's mods): each taking part mod
    /// adds its draw method to a list in AppDomain data under SlotKey and patches PreferencesBuilder.BuildTabs; only
    /// the mod first in the list adds the tab, which then draws every mod's section.
    /// This patch is the only one Performance Analyzer keeps while it is not recording.
    /// </summary>
    internal static class SettingsPanel
    {
        private const string HarmonyId = "mh.performance-analyzer.settings";
        private const string SlotKey = "ashenmare.preferences-mods.v1";
        private const string TabId = "ashenmare.mods";
        // F9 hub v2 addendum (MH-316): the card's rows also show as a Settings tab in MH Hub. No hub tab, no shortcut.
        private const string HubSettingsKey = "mh.hub.v2.settings";
        private const string HubId = "mh/performance-analyzer", HubTitle = "Performance Analyzer";
        private static readonly Action<UIPanelBuilder> HubDraw = Content;

        private static Harmony? harmony;
        private static Action<UIPanelBuilder>? mine;
        private static readonly UIState<bool> Expanded = new UIState<bool>(false);
        private static bool loggedError;

        public static void Register()
        {
            try
            {
                MethodInfo? target = AccessTools.Method(typeof(PreferencesBuilder), "BuildTabs", new[] { typeof(UITabbedPanelBuilder) });
                if (target == null)
                {
                    ModEntryPoint.Log?.Info("MH Performance Analyzer: Preferences > Mods section unavailable (game changed?).");
                    return;
                }
                harmony = new Harmony(HarmonyId);
                harmony.Patch(target, postfix: new HarmonyMethod(typeof(SettingsPanel), nameof(BuildTabsPostfix)));
                Unregister();
                mine = Draw;
                var list = Slot(create: true)!;
                lock (list)
                {
                    list.Add(mine);
                }
                RegisterHub();
            }
            catch (Exception ex)
            {
                ModEntryPoint.Log?.Error(ex, "MH Performance Analyzer: could not add the Preferences > Mods section.");
            }
        }

        private static void RegisterHub()
        {
            try
            {
                AppDomain domain = AppDomain.CurrentDomain;
                if (!(domain.GetData(HubSettingsKey) is List<(string, string, int, Action<UIPanelBuilder>)> settings))
                {
                    settings = new List<(string, string, int, Action<UIPanelBuilder>)>();
                    domain.SetData(HubSettingsKey, settings);
                }
                lock (settings)
                {
                    settings.RemoveAll(t => t.Item1 == HubId);
                    settings.Add((HubId, HubTitle, 0, HubDraw));
                }
            }
            catch (Exception ex)
            {
                ModEntryPoint.Log?.Error(ex, "MH Performance Analyzer: could not add the MH Hub Settings tab.");
            }
        }

        public static void Unregister()
        {
            try
            {
                if (AppDomain.CurrentDomain.GetData(HubSettingsKey) is List<(string, string, int, Action<UIPanelBuilder>)> settings)
                {
                    lock (settings)
                    {
                        settings.RemoveAll(t => t.Item1 == HubId);
                    }
                }
            }
            catch (Exception)
            {
            }
            try
            {
                var list = Slot(create: false);
                if (list != null && mine != null)
                {
                    lock (list)
                    {
                        list.Remove(mine);
                    }
                }
            }
            catch (Exception)
            {
            }
            mine = null;
        }

        public static void Remove()
        {
            Unregister();
            harmony?.UnpatchAll(HarmonyId);
            harmony = null;
        }

        private static List<Action<UIPanelBuilder>>? Slot(bool create)
        {
            AppDomain domain = AppDomain.CurrentDomain;
            var list = domain.GetData(SlotKey) as List<Action<UIPanelBuilder>>;
            if (list == null && create)
            {
                list = new List<Action<UIPanelBuilder>>();
                domain.SetData(SlotKey, list);
            }
            return list;
        }

        private static void BuildTabsPostfix(UITabbedPanelBuilder builder)
        {
            try
            {
                var list = Slot(create: false);
                if (list == null || mine == null)
                {
                    return;
                }
                lock (list)
                {
                    if (list.Count == 0 || !ReferenceEquals(list[0], mine))
                    {
                        return; // Another mod is first and adds the tab.
                    }
                }
                builder.AddTab("Mods", TabId, DrawTab);
            }
            catch (Exception ex)
            {
                LogOnce(ex, "Could not add the Mods tab to Preferences.");
            }
        }

        private static void DrawTab(UIPanelBuilder builder)
        {
            builder.VScrollView(scroll =>
            {
                scroll.AddLabel("<style=Footnote>Settings for the mods you have that offer them, saved in each mod's folder on this computer.</style>");
                var list = Slot(create: false);
                if (list == null)
                {
                    return;
                }
                Action<UIPanelBuilder>[] sections;
                lock (list)
                {
                    sections = list.ToArray();
                }
                foreach (var section in sections)
                {
                    try
                    {
                        section(scroll);
                    }
                    catch (Exception ex)
                    {
                        LogOnce(ex, "A mod's settings section failed to draw.");
                    }
                }
            });
        }

        private static void Draw(UIPanelBuilder builder)
        {
            try
            {
                builder.AddExpandable("MH Performance Analyzer", Expanded, Content, ExpandableStyle.SectionHeader);
            }
            catch (Exception ex)
            {
                LogOnce(ex, "Could not draw the MH Performance Analyzer settings.");
            }
        }

        private static void Content(UIPanelBuilder b)
        {
            Config s = Recording.Settings;
            const string apply = " Used from the next Start.";

            // Recording: status, the actions and the label for the next session. The card is the mod's only window.
            b.AddLabel(() => "<style=Footnote>" + Recording.StatusText() + "</style>", UIPanelBuilder.Frequency.Periodic);
            PrefsUi.Button(b, "Recording", Recording.IsRecording ? "Stop recording" : "Start recording", () =>
            {
                if (Recording.IsRecording) Recording.Stop(); else Recording.Start();
                b.Rebuild();
            }, "Starts or stops a recording session. Stopping writes the session and updates the report.");
            PrefsUi.Button(b, "Report", "Open report", () => Recording.OpenReport(),
                "Opens the newest report in your browser. It works offline.");
            PrefsUi.Button(b, "Output folder", "Open folder", () => Recording.OpenOutputFolder(),
                "Opens the Output folder, which holds the sessions, the report and settings.json.");
            PrefsUi.Text(b, "Session label", s.sessionLabel, text =>
            {
                s.sessionLabel = text.Trim();
                Recording.SaveSettings();
            }, "optional, for example Seasons off", 60,
                "Added to the session's folder name when recording stops, so you can find it again. Labelled sessions are never deleted automatically. Default: empty.");

            // Benchmark run.
            PrefsUi.Group(b, "Benchmark");
            int lengthIndex = Math.Max(0, Array.IndexOf(Benchmark.Lengths, s.benchmarkKm));
            PrefsUi.Choice(b, "Length", new List<string> { "5 km", "10 km", "Full route, 28 km" }, lengthIndex, i =>
            {
                s.benchmarkKm = Benchmark.Lengths[Math.Max(0, Math.Min(i, Benchmark.Lengths.Length - 1))];
                Recording.SaveSettings();
                b.Rebuild();
            }, "The camera flies from Sylva towards Bryson at 108 km/h, 40 m above the track: 5 km takes about 3 min, 10 km about 6 min, the full route to Bryson about 16 min. Runs of the same length compare fairly; longer runs are more reliable. Default: 5 km.");
            PrefsUi.Button(b, "Run", Benchmark.IsActive ? "Cancel benchmark" : "Run benchmark", () =>
            {
                if (Benchmark.IsActive) Benchmark.Cancel("cancelled from the settings"); else Benchmark.Request();
                b.Rebuild();
            }, "Starts once you close the menus and records while it flies. Moving the camera, switching camera or pressing Esc cancels it and gives the camera back.");
            b.AddLabel(() => "<style=Footnote>" + (Benchmark.Status.Length > 0 ? Benchmark.Status : "No benchmark run yet.") + "</style>", UIPanelBuilder.Frequency.Periodic);

            // Recording settings.
            PrefsUi.Group(b, "Recording settings");
            PrefsUi.Toggle(b, "Per-mod timing", () => s.perModTiming, x => { s.perModTiming = x; Recording.SaveSettings(); },
                "Times other mods' code on the main thread. Off: frame times only." + apply + " Default: on.");
            TextList(b, "Only these mods", s.focusMods, x => s.focusMods = x, "empty: every mod",
                "Only these mods are timed, Relay scripts included: mod ids, comma separated. Empty times every mod." + apply + " Default: empty.");
            TextList(b, "Skip mods", s.excludeOwners, x => s.excludeOwners = x, "for example mh/lights",
                "Mods never timed, Relay scripts included: mod ids or Harmony ids, comma separated." + apply + " Default: none.");
            TextList(b, "Skip methods", s.excludeMethods, x => s.excludeMethods = x, "for example Namespace.Type.Method",
                "Methods never timed: Namespace.Type.Method, or a Relay script such as rex/seasons:Main.rl, comma separated." + apply + " Default: none.");
            Slider(b, "Calls per frame", () => s.maxCallsPerFrame, x => s.maxCallsPerFrame = Mathf.RoundToInt(x), 10f, 10f, 2000f, v => $"{v:0}",
                "A method called more often than this per frame stops being timed, to keep the cost low." + apply + " Default: 200 calls.");
            Slider(b, "Spike threshold (ms)", () => s.spikeThresholdMs, x => s.spikeThresholdMs = x, 0.1f, 10f, 100f, v => $"{v:0.0}",
                "A frame longer than this is a spike (one frame at 30 fps is 33.3 ms)." + apply + " Default: 33.3 ms.");
            Slider(b, "Spike multiplier", () => s.spikeMultiplier, x => s.spikeMultiplier = x, 0.5f, 1.5f, 10f, v => $"x {v:0.0}",
                "Or longer than this times the recent median frame, whichever is larger." + apply + " Default: x 3.0.");
            Slider(b, "Spike cooldown (ms)", () => s.spikeCooldownMs, x => s.spikeCooldownMs = x, 50f, 100f, 3000f, v => $"{v:0}",
                "Slow frames within this time count as one hitch." + apply + " Default: 500 ms.");
            Slider(b, "Memory sample (s)", () => s.memorySampleSeconds, x => s.memorySampleSeconds = x, 0.25f, 0.25f, 10f, v => $"{v:0.00}",
                "How often memory is read." + apply + " Default: 1 s.");
            Slider(b, "Sessions to keep", () => s.keepSessions, x => s.keepSessions = Mathf.RoundToInt(x), 1f, 1f, 100f, v => $"{v:0}",
                "Older unlabelled sessions are deleted when a new one starts. Labelled sessions are always kept. Default: 10 sessions.");
            PrefsUi.Note(b, "Recording settings are used from the next Start.");

            PrefsUi.End(b, () => Recording.ResetSettings(), "MH Performance Analyzer");
        }

        private static void Slider(UIPanelBuilder b, string label, Func<float> get, Action<float> set, float step, float min, float max, Func<float, string> text, string tip)
        {
            PrefsUi.Slider(b, label, get, text, set, x => { set(x); Recording.SaveSettings(); }, step, min, max, tip);
        }

        private static void TextList(UIPanelBuilder b, string label, string[] current, Action<string[]> set, string placeholder, string tip)
        {
            PrefsUi.Text(b, label, string.Join(", ", current), text =>
            {
                set(text.Split(',').Select(x => x.Trim()).Where(x => x.Length > 0).Distinct().ToArray());
                Recording.SaveSettings();
            }, placeholder, 400, tip);
        }

        private static void LogOnce(Exception ex, string message)
        {
            if (!loggedError)
            {
                loggedError = true;
                ModEntryPoint.Log?.Error(ex, "MH Performance Analyzer: " + message);
            }
        }
    }
}
