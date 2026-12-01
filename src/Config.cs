using System;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Railroader.Modding;
using UnityEngine;

namespace MHPerformanceAnalyzer
{
    /// <summary>The player's settings, kept in Output\settings.json (created with the defaults at the first load).</summary>
    [Serializable]
    internal sealed class Config
    {
        public float spikeThresholdMs = 33.3f;
        public float spikeMultiplier = 3.0f;
        public float spikeCooldownMs = 500f;
        public bool perModTiming = true;
        public float memorySampleSeconds = 1f;
        public int keepSessions = 10;
        public int benchmarkKm = 5; // 5, 10 or 0 (the full route to Bryson)
        public string[] excludeOwners = new string[0];
        public string[] excludeMethods = new string[0];
        public string[] focusMods = new string[0];
        public int maxCallsPerFrame = 200;
        public string sessionLabel = "";

        public const string FileName = "settings.json";

        public const string BrokenName = FileName + ".broken";

        /// <summary>The load message, held for the game console until the first world load (the console exists only in a game).</summary>
        private static string? pendingConsoleLine;

        /// <summary>
        /// Reads Output\settings.json (the MH player-file standard, MH-77):
        /// missing = writes it with the defaults; readable = uses it, adds missing settings with their defaults and keeps
        /// unknown keys; unreadable = keeps it as settings.json.broken, uses the defaults and writes a fresh file.
        /// One line says which, to the game log now and to the game console at the first world load.
        /// </summary>
        public static Config Load(OutputStore store, IModLogger log)
        {
            var config = new Config();
            string message;
            bool broken = false;
            try
            {
                string? json = store.ReadText(FileName);
                if (json == null)
                {
                    config.Clamp();
                    TryWrite(store, config, null, log);
                    message = "MH Performance Analyzer: created settings.json with the default settings.";
                }
                else
                {
                    JObject existing;
                    try
                    {
                        existing = JObject.Parse(json);
                        JsonUtility.FromJsonOverwrite(json, config);
                    }
                    catch (Exception)
                    {
                        broken = true;
                        config = new Config();
                        config.Clamp();
                        try { store.CopyFile(FileName, BrokenName); } catch (Exception ex) { log.Error(ex, "MH Performance Analyzer: could not keep settings.json.broken."); }
                        TryWrite(store, config, null, log);
                        message = "MH Performance Analyzer: settings.json could not be read; it was kept as settings.json.broken and the default settings are used.";
                        goto done;
                    }
                    config.Clamp();
                    int added = 0;
                    foreach (var prop in JObject.Parse(JsonUtility.ToJson(config)).Properties())
                    {
                        if (existing.Property(prop.Name) == null) added++;
                    }
                    if (added > 0) TryWrite(store, config, existing, log);
                    message = added == 0
                        ? "MH Performance Analyzer: using your settings.json."
                        : $"MH Performance Analyzer: using your settings.json ({added} new setting{(added == 1 ? "" : "s")} added with {(added == 1 ? "its default" : "their defaults")}).";
                }
            }
            catch (Exception ex)
            {
                // Output folder unusable: run on the defaults without writing.
                log.Error(ex, "MH Performance Analyzer: settings.json could not be handled, using the default settings.");
                config = new Config();
                config.Clamp();
                return config;
            }
        done:
            if (broken) log.Warning(message); else log.Info(message);
            pendingConsoleLine = message;
            return config;
        }

        /// <summary>Writes the held load message to the game console once per game start (called at world load).</summary>
        public static void FlushConsoleLine()
        {
            string? line = pendingConsoleLine;
            if (line == null) return;
            pendingConsoleLine = null;
            try { global::Console.Log(line); } catch { /* no console: the log line is enough */ }
        }

        private static void TryWrite(OutputStore store, Config config, JObject? existing, IModLogger log)
        {
            try { store.WriteText(FileName, config.ToMergedJson(existing)); }
            catch (Exception ex) { log.Error(ex, "MH Performance Analyzer: could not write settings.json."); }
        }

        /// <summary>This config as JSON, keeping any keys of <paramref name="existing"/> that this version does not know.</summary>
        private string ToMergedJson(JObject? existing)
        {
            var ours = JObject.Parse(JsonUtility.ToJson(this));
            if (existing != null)
            {
                foreach (var prop in existing.Properties())
                {
                    if (ours.Property(prop.Name) == null) ours.Add(prop.Name, prop.Value.DeepClone());
                }
            }
            return ours.ToString(Formatting.Indented);
        }

        /// <summary>A separate copy, so changes made in the settings window apply from the next Start.</summary>
        public Config Copy()
        {
            var c = JsonUtility.FromJson<Config>(JsonUtility.ToJson(this));
            c.Clamp();
            return c;
        }

        /// <summary>Writes Output\settings.json when the player changes a setting, keeping keys this version does not know.</summary>
        public void Save(OutputStore store)
        {
            Clamp();
            JObject? existing = null;
            try
            {
                string? json = store.ReadText(FileName);
                if (json != null) existing = JObject.Parse(json);
            }
            catch (Exception)
            {
                existing = null; // unreadable now: nothing to keep
            }
            store.WriteText(FileName, ToMergedJson(existing));
        }

        private void Clamp()
        {
            spikeThresholdMs = Mathf.Max(1f, spikeThresholdMs);
            spikeMultiplier = Mathf.Max(1f, spikeMultiplier);
            spikeCooldownMs = Mathf.Max(0f, spikeCooldownMs);
            memorySampleSeconds = Mathf.Clamp(memorySampleSeconds, 0.25f, 60f);
            keepSessions = Math.Max(1, keepSessions);
            if (benchmarkKm != 5 && benchmarkKm != 10 && benchmarkKm != 0) benchmarkKm = 5;
            maxCallsPerFrame = Math.Max(1, maxCallsPerFrame);
            excludeOwners ??= new string[0];
            excludeMethods ??= new string[0];
            focusMods ??= new string[0];
            sessionLabel ??= "";
        }
    }
}
