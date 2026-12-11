using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Cameras;
using HarmonyLib;
using Helpers;
using Map.Runtime;
using Model.Ops;
using Track;
using Track.Search;
using UI.Common;
using UnityEngine;

namespace MHPerformanceAnalyzer
{
    /// <summary>
    /// Benchmark run: the game's own fly camera follows the main line from Sylva to Bryson at a fixed speed and
    /// height while a recording runs, so every run sees the same scenery in the same order.
    ///
    /// It only moves the camera. It does not pause the game or change time, weather, trains or the save. The player
    /// gets the camera back at the end, and any movement or look input, a camera switch, the pause menu or Stop
    /// recording cancels the run straight away.
    /// </summary>
    internal static class Benchmark
    {
        public static readonly int[] Lengths = { 5, 10, 0 }; // km; 0 = the full route to Bryson
        public static string LengthLabel(int km) => km == 0 ? "Sylva to Bryson" : $"Sylva, first {km} km";
        private static string RouteNameFor(int km) => km == 0 ? "sylva-bryson" : $"sylva-{km}km";
        private static string routeName = "sylva-5km";
        private static float fullRouteM;
        private const string StartStop = "sylva";
        private const string EndStop = "bryson";

        public const float SpeedMps = 30f;     // 108 km/h
        private const float HeightM = 40f;      // above the track
        private const float LookAheadM = 200f;  // the camera looks at the track this far ahead
        private const float SampleM = 10f;      // spacing of the route points
        private const float Fov = 50f;
        private const float ReadySeconds = 3f;  // back in the game this long before the run starts
        private const float MinWaitSeconds = 12f; // covers the timing set-up and the late-mod rescan
        private const float SettleSeconds = 5f; // no tile loading near the camera for this long before moving
        private const float ReadyRadiusM = 1000f; // tiles still loading further away than this do not hold the start
        private const float MaxWaitSeconds = 30f;
        private const float HoldSeconds = 3f;

        public enum Phase { Idle, WaitingForGame, Loading, Running, Holding }

        public static Phase State { get; private set; } = Phase.Idle;
        public static string Status { get; private set; } = "";

        /// <summary>Route of the benchmark whose recording is open, or null. Written into session.json.</summary>
        public static string? SessionRoute { get; private set; }
        public static bool SessionCompleted { get; private set; }
        public static float RouteLengthM { get; private set; }
        public static string RouteName => routeName;

        private static Vector3[]? path;  // game coordinates, one point every SampleM along the track
        private static float[]? along;   // distance along the route of each point
        private static float distance;   // current distance along the route
        private static float phaseStart; // realtime the current phase started
        private static float readySince = -1f;
        private static float idleSince = -1f;
        private static float runStartTime; // Time.time when the camera started moving
        private static bool terrainTimedOut;
        private static float lastAngleX, lastAngleY;
        private static bool anglesSet;
        private static string? pendingCancel;

        private static CameraSelector.CameraIdentifier previousCamera;
        private static bool previousFlyHadPosition;
        private static FlyCameraPreset previousFlyPreset;
        private static GameObject? host;
        private static string userLabel = "";

        // Private fields of the game's fly camera, read and written only while a run drives it.
        private static AccessTools.FieldRef<FlyCameraController, Vector3>? fPosition;
        private static AccessTools.FieldRef<FlyCameraController, float>? fAngleX;
        private static AccessTools.FieldRef<FlyCameraController, float>? fAngleY;
        private static AccessTools.FieldRef<FlyCameraController, Vector3>? fVelocity;
        private static AccessTools.FieldRef<FlyCameraController, FlyCameraMode>? fMode;
        private static PropertyInfo? pFlyCamera;
        private static MethodInfo? mSelectCamera;
        private static MethodInfo? mUpdateCameraPosition;
        private static MethodInfo? mFlyFrom;

        public static bool IsActive => State != Phase.Idle;

        /// <summary>Distance along the route for frames.csv, or "" when no run is moving.</summary>
        public static string RouteMetersCsv => State == Phase.Running || State == Phase.Holding ? Text.F(distance, "0") : "";

        public static void Reset()
        {
            State = Phase.Idle;
            Status = "";
            SessionRoute = null;
            path = null;
            along = null;
            host = null;
        }

        /// <summary>The player clicked Run benchmark. The run starts once they are back in the game.</summary>
        public static void Request()
        {
            if (IsActive)
            {
                return;
            }
            if (Recording.IsRecording)
            {
                Status = "Stop the current recording first.";
                return;
            }
            if (!Recording.WorldLoaded)
            {
                Status = "Load a game first.";
                return;
            }
            if (!ResolveGameMembers())
            {
                Status = "Benchmark runs are not supported in this game version.";
                return;
            }
            if (!BuildRoute(out string problem))
            {
                Status = problem;
                return;
            }
            int km = Recording.Settings.benchmarkKm;
            routeName = RouteNameFor(km);
            RouteLengthM = km == 0 ? fullRouteM : Mathf.Min(km * 1000f, fullRouteM);
            State = Phase.WaitingForGame;
            readySince = -1f;
            phaseStart = Time.realtimeSinceStartup;
            Status = $"Ready: close the menu. The run starts {ReadySeconds:0} s after you are back in the game ({LengthLabel(km)}, {RouteLengthM / 1000f:0.0} km, about {Math.Max(1, Mathf.RoundToInt(RouteLengthM / SpeedMps / 60f))} min).";
            host = new GameObject("MHPerformanceAnalyzerBenchmark");
            UnityEngine.Object.DontDestroyOnLoad(host);
            host.AddComponent<BenchmarkHost>();
        }

        /// <summary>Stops the run and gives the camera back. The recording is kept, labelled as cancelled.</summary>
        public static void Cancel(string reason)
        {
            if (!IsActive)
            {
                return;
            }
            if (State == Phase.WaitingForGame)
            {
                State = Phase.Idle;
                Status = "Benchmark not started (" + reason + ").";
                DestroyHost();
                return;
            }
            Finish(false, reason);
        }

        public static void OnWorldUnload() => Cancel("the world unloaded");

        // ---------- every frame, from BenchmarkHost ----------

        internal static void Tick()
        {
            try
            {
                switch (State)
                {
                    case Phase.WaitingForGame:
                        TickWaiting();
                        break;
                    case Phase.Loading:
                    case Phase.Running:
                    case Phase.Holding:
                        if (CheckCancel())
                        {
                            return;
                        }
                        TickRun();
                        break;
                }
            }
            catch (Exception ex)
            {
                ModEntryPoint.Log?.Error(ex, "MH Performance Analyzer: benchmark run failed.");
                Finish(false, "an error");
            }
        }

        private static void TickWaiting()
        {
            bool inGame = global::UI.GameInput.MovementInputEnabled && !PauseMenu.IsPaused && Recording.WorldLoaded;
            float now = Time.realtimeSinceStartup;
            if (!inGame)
            {
                readySince = -1f;
                return;
            }
            if (readySince < 0f)
            {
                readySince = now;
            }
            if (now - readySince >= ReadySeconds)
            {
                Begin();
            }
        }

        private static void Begin()
        {
            if (Recording.IsRecording)
            {
                // Started from the card while the run waited (MH-498): leave that recording as the player's own.
                Finish(false, "a recording was started while the run was waiting");
                return;
            }
            var selector = CameraSelector.shared;
            var fly = FlyCamera();
            if (selector == null || fly == null || path == null)
            {
                Finish(false, "the camera is not available");
                return;
            }
            previousCamera = selector.CurrentCameraIdentifier;
            previousFlyHadPosition = fly.HasPosition;
            previousFlyPreset = fly.HasPosition ? fly.CapturePreset() : default;

            distance = 0f;
            Pose(0f, out Vector3 world, out float ax, out float ay);
            mFlyFrom!.Invoke(fly, new object[] { world, Quaternion.Euler(ax, ay, 0f), Fov });
            selector.SelectFlyCamera(false);
            lastAngleX = ax;
            lastAngleY = ay;
            anglesSet = true;
            pendingCancel = null;

            // Recording first (its timing set-up and rescan fall into the wait), then the camera patch under the
            // recording's own Harmony id, so per-mod timing skips it and Stop removes it with everything else.
            userLabel = Recording.Settings.sessionLabel.Trim();
            Recording.Settings.sessionLabel = Label("benchmark " + RouteName);
            SessionRoute = RouteName;
            SessionCompleted = false;
            Recording.Start();
            if (!Recording.IsRecording)
            {
                // The camera is already taken (MH-498): Loading makes Finish give it back, and the player's label returns.
                Recording.Settings.sessionLabel = userLabel;
                SessionRoute = null;
                State = Phase.Loading;
                Finish(false, "the recording did not start");
                return;
            }
            new Harmony(Instrumenter.OwnHarmonyId).Patch(mUpdateCameraPosition,
                prefix: new HarmonyMethod(typeof(Benchmark).GetMethod(nameof(CameraPrefix), BindingFlags.Static | BindingFlags.NonPublic)));

            State = Phase.Loading;
            phaseStart = Time.realtimeSinceStartup;
            idleSince = -1f;
            terrainTimedOut = false;
            Status = "Waiting for the scenery at Sylva to load...";
            Say("Benchmark: waiting for the scenery at Sylva to load (up to 30 s).");
            ModEntryPoint.Log?.Info($"MH Performance Analyzer: benchmark {RouteName} started ({RouteLengthM:0} m).");
        }

        private static void TickRun()
        {
            float now = Time.realtimeSinceStartup;
            switch (State)
            {
                case Phase.Loading:
                {
                    // Nearest tile still queued or building around the camera (float.MaxValue when none).
                    bool idle = MapManager.Instance == null || MapManager.Instance.ClosestPendingTileDistance > ReadyRadiusM;
                    if (!idle)
                    {
                        idleSince = -1f;
                    }
                    else if (idleSince < 0f)
                    {
                        idleSince = now;
                    }
                    float waited = now - phaseStart;
                    bool settled = idleSince >= 0f && now - idleSince >= SettleSeconds;
                    if ((waited >= MinWaitSeconds && settled) || waited >= MaxWaitSeconds)
                    {
                        terrainTimedOut = !settled;
                        State = Phase.Running;
                        runStartTime = Time.time;
                        phaseStart = now;
                        Status = $"Running: {LengthLabel(Recording.Settings.benchmarkKm)}. Move the camera or press Esc to cancel.";
                        Say($"Benchmark running: {RouteLengthM / 1000f:0.0} km, about {Math.Max(1, Mathf.RoundToInt(RouteLengthM / SpeedMps / 60f))} min. Move the camera or press Esc to cancel.");
                    }
                    break;
                }
                case Phase.Running:
                    Status = $"Running: {distance / 1000f:0.0} of {RouteLengthM / 1000f:0.0} km. Move the camera or press Esc to cancel.";
                    if (distance >= RouteLengthM)
                    {
                        State = Phase.Holding;
                        phaseStart = now;
                    }
                    break;
                case Phase.Holding:
                    if (now - phaseStart >= HoldSeconds)
                    {
                        Finish(true, "");
                    }
                    break;
            }
        }

        private static bool CheckCancel()
        {
            if (pendingCancel != null)
            {
                Finish(false, pendingCancel);
                return true;
            }
            if (!Recording.IsRecording)
            {
                Finish(false, "recording was stopped");
                return true;
            }
            var selector = CameraSelector.shared;
            if (selector == null || selector.CurrentCameraIdentifier != CameraSelector.CameraIdentifier.Fly)
            {
                Finish(false, "the camera was switched");
                return true;
            }
            if (PauseMenu.IsPaused) // Esc opens the pause menu
            {
                Finish(false, "Esc or the pause menu");
                return true;
            }
            return false;
        }

        // ---------- the camera, every physics step while a run drives it ----------

        /// <summary>
        /// Prefix on the fly camera's private UpdateCameraPosition: puts the route position and angles into the
        /// camera's own fields; the game then moves the camera smoothly as usual. Player input cancels the run.
        /// </summary>
        private static void CameraPrefix(FlyCameraController __instance)
        {
            if (State != Phase.Loading && State != Phase.Running && State != Phase.Holding)
            {
                return;
            }
            try
            {
                Vector3 velocity = fVelocity!(__instance);
                float ax = fAngleX!(__instance), ay = fAngleY!(__instance);
                if (pendingCancel != null)
                {
                    return;
                }
                if (velocity.sqrMagnitude > 0.01f || (anglesSet && (Mathf.Abs(ax - lastAngleX) > 0.01f || Mathf.Abs(Mathf.DeltaAngle(ay, lastAngleY)) > 0.01f)))
                {
                    // Finished from the next frame's Tick, not from inside the camera's own step.
                    pendingCancel = "the camera was moved";
                    return;
                }
                if (State == Phase.Running)
                {
                    distance = Mathf.Min((Time.time - runStartTime) * SpeedMps, RouteLengthM);
                }
                Pose(distance, out Vector3 world, out float nx, out float ny);
                fMode!(__instance) = FlyCameraMode.Free;
                fPosition!(__instance) = world;
                fAngleX!(__instance) = nx;
                fAngleY!(__instance) = ny;
                fVelocity!(__instance) = Vector3.zero;
                lastAngleX = nx;
                lastAngleY = ny;
                anglesSet = true;
            }
            catch (Exception ex)
            {
                ModEntryPoint.Log?.Error(ex, "MH Performance Analyzer: benchmark camera step failed.");
                pendingCancel = "an error";
            }
        }

        /// <summary>Camera position (world coordinates) and angles at a distance along the route.</summary>
        private static void Pose(float d, out Vector3 world, out float angleX, out float angleY)
        {
            Vector3 p = PointAt(d);
            Vector3 target;
            // Look-ahead uses the whole route, so a short run still looks at the real track beyond its end.
            if (d + LookAheadM <= fullRouteM)
            {
                target = PointAt(d + LookAheadM);
            }
            else
            {
                Vector3 last = PointAt(fullRouteM);
                Vector3 dir = last - PointAt(Mathf.Max(0f, fullRouteM - 50f));
                dir.y = 0f;
                target = last + (dir.sqrMagnitude > 0.01f ? dir.normalized : Vector3.forward) * (d + LookAheadM - fullRouteM);
            }
            Vector3 cam = p + Vector3.up * HeightM;
            Vector3 look = target - cam;
            float flat = new Vector2(look.x, look.z).magnitude;
            angleY = Mathf.Atan2(look.x, look.z) * Mathf.Rad2Deg;
            angleX = Mathf.Atan2(-look.y, Mathf.Max(flat, 0.01f)) * Mathf.Rad2Deg;
            world = WorldTransformer.GameToWorld(cam);
        }

        private static Vector3 PointAt(float d)
        {
            var pts = path!;
            var dist = along!;
            if (d <= 0f)
            {
                return pts[0];
            }
            if (d >= dist[dist.Length - 1])
            {
                return pts[pts.Length - 1];
            }
            int i = Array.BinarySearch(dist, d);
            if (i >= 0)
            {
                return pts[i];
            }
            i = ~i;
            float t = (d - dist[i - 1]) / Mathf.Max(dist[i] - dist[i - 1], 0.001f);
            return Vector3.Lerp(pts[i - 1], pts[i], t);
        }

        // ---------- end of a run ----------

        private static void Finish(bool completed, string reason)
        {
            if (State == Phase.Idle)
            {
                return;
            }
            var wasState = State;
            State = Phase.Idle;
            pendingCancel = null;
            SessionCompleted = completed;
            try
            {
                if (wasState != Phase.WaitingForGame && Recording.IsRecording)
                {
                    if (!completed)
                    {
                        Recording.Settings.sessionLabel = Label("benchmark cancelled");
                    }
                    Recording.Stop(); // also removes the camera patch
                }
            }
            catch (Exception ex)
            {
                ModEntryPoint.Log?.Error(ex, "MH Performance Analyzer: benchmark recording did not stop cleanly.");
            }
            finally
            {
                try
                {
                    new Harmony(Instrumenter.OwnHarmonyId).Unpatch(mUpdateCameraPosition, HarmonyPatchType.Prefix, Instrumenter.OwnHarmonyId);
                }
                catch (Exception)
                {
                    // Already removed by Stop.
                }
                RestoreCamera(wasState);
                SessionRoute = null;
                anglesSet = false;
                DestroyHost();
            }
            if (completed)
            {
                Status = $"Last run completed: {RouteLengthM / 1000f:0.0} km{(terrainTimedOut ? ", the scenery was still loading at the start" : "")}. Open the report to see it.";
                Say("Benchmark completed. Open the report in Preferences > Mods > MH Performance Analyzer.");
                ModEntryPoint.Log?.Info($"MH Performance Analyzer: benchmark {RouteName} completed.");
            }
            else
            {
                Status = "Last run cancelled: " + reason + ".";
                if (wasState != Phase.WaitingForGame)
                {
                    Say("Benchmark cancelled: " + reason + ".");
                }
                ModEntryPoint.Log?.Info("MH Performance Analyzer: benchmark cancelled (" + reason + ").");
            }
        }

        private static void RestoreCamera(Phase wasState)
        {
            if (wasState == Phase.WaitingForGame)
            {
                return;
            }
            try
            {
                var selector = CameraSelector.shared;
                var fly = FlyCamera();
                if (fly != null)
                {
                    fVelocity!(fly) = Vector3.zero;
                    if (previousFlyHadPosition)
                    {
                        fly.ApplyPreset(previousFlyPreset, false);
                    }
                }
                if (selector != null && previousCamera != CameraSelector.CameraIdentifier.Fly && selector.CurrentCameraIdentifier == CameraSelector.CameraIdentifier.Fly)
                {
                    mSelectCamera?.Invoke(selector, new object[] { previousCamera });
                }
            }
            catch (Exception ex)
            {
                ModEntryPoint.Log?.Error(ex, "MH Performance Analyzer: could not give the camera back.");
            }
        }

        private static void DestroyHost()
        {
            if (host != null)
            {
                UnityEngine.Object.Destroy(host);
                host = null;
            }
        }

        /// <summary>The game's own short on-screen message, so the player sees what the run is doing.</summary>
        private static void Say(string text)
        {
            try
            {
                Toast.Present(text, ToastPosition.Bottom);
            }
            catch (Exception)
            {
                // A missing message is not worth stopping the run for.
            }
        }

        private static string Label(string prefix) => userLabel.Length > 0 ? prefix + " " + userLabel : prefix;

        // ---------- set-up ----------

        private static FlyCameraController? FlyCamera() =>
            CameraSelector.shared == null ? null : pFlyCamera?.GetValue(CameraSelector.shared) as FlyCameraController;

        private static bool ResolveGameMembers()
        {
            try
            {
                fPosition ??= AccessTools.FieldRefAccess<FlyCameraController, Vector3>("_position");
                fAngleX ??= AccessTools.FieldRefAccess<FlyCameraController, float>("_angleX");
                fAngleY ??= AccessTools.FieldRefAccess<FlyCameraController, float>("_angleY");
                fVelocity ??= AccessTools.FieldRefAccess<FlyCameraController, Vector3>("_movementVelocity");
                fMode ??= AccessTools.FieldRefAccess<FlyCameraController, FlyCameraMode>("_mode");
                pFlyCamera ??= AccessTools.Property(typeof(CameraSelector), "flyCamera");
                mSelectCamera ??= AccessTools.Method(typeof(CameraSelector), "SelectCamera", new[] { typeof(CameraSelector.CameraIdentifier) });
                mUpdateCameraPosition ??= AccessTools.Method(typeof(FlyCameraController), "UpdateCameraPosition");
                mFlyFrom ??= AccessTools.Method(typeof(FlyCameraController), "FlyFrom", new[] { typeof(Vector3), typeof(Quaternion), typeof(float) });
                return pFlyCamera != null && mSelectCamera != null && mUpdateCameraPosition != null && mFlyFrom != null && FlyCamera() != null;
            }
            catch (Exception ex)
            {
                ModEntryPoint.Log?.Error(ex, "MH Performance Analyzer: benchmark could not find the game's fly camera.");
                return false;
            }
        }

        /// <summary>The main line from Sylva's platform to Bryson's, as points every SampleM metres (game coordinates). Built once; a run uses the first part of it.</summary>
        private static bool BuildRoute(out string problem)
        {
            problem = "";
            if (path != null)
            {
                return true;
            }
            var from = FindStop(StartStop);
            var to = FindStop(EndStop);
            if (from == null || to == null)
            {
                problem = "This map has no Sylva or Bryson station, so the benchmark route is not available.";
                return false;
            }
            var graph = TrainController.Shared?.Graph;
            if (graph == null)
            {
                problem = "The track is not loaded yet.";
                return false;
            }
            Location? a = from.TrackSpans.Select(s => s.lower).FirstOrDefault(l => l.HasValue);
            Location? b = to.TrackSpans.Select(s => s.lower).FirstOrDefault(l => l.HasValue);
            if (!a.HasValue || !b.HasValue)
            {
                problem = "The Sylva or Bryson platform has no track.";
                return false;
            }

            List<TrackNode>? best = null;
            foreach (var start in new[] { a.Value, a.Value.Flipped() })
            {
                foreach (var end in new[] { b.Value, b.Value.Flipped() })
                {
                    var nodes = RouteNodes(graph, start, end);
                    if (nodes != null && nodes.Count >= 2 && (best == null || nodes.Count < best.Count))
                    {
                        best = nodes;
                    }
                }
            }
            if (best == null)
            {
                problem = "No track route was found from Sylva to Bryson.";
                return false;
            }

            var pts = new List<Vector3>();
            var dist = new List<float>();
            float total = 0f;
            for (int i = 0; i < best.Count - 1; i++)
            {
                var seg = graph.SegmentsConnectedTo(best[i]).FirstOrDefault(s => s.Contains(best[i + 1]));
                if (seg == null)
                {
                    continue;
                }
                var endFrom = seg.EndForNode(best[i]);
                float len = seg.GetLength();
                for (float d = 0f; ; d = Mathf.Min(d + SampleM, len))
                {
                    seg.GetPositionRotationAtDistance(d, endFrom, PositionAccuracy.Standard, out Vector3 pos, out _);
                    if (pts.Count == 0)
                    {
                        pts.Add(pos);
                        dist.Add(0f);
                    }
                    else
                    {
                        float step = Vector3.Distance(pts[pts.Count - 1], pos);
                        if (step > 0.5f)
                        {
                            total += step;
                            pts.Add(pos);
                            dist.Add(total);
                        }
                    }
                    if (d >= len)
                    {
                        break;
                    }
                }
            }
            if (pts.Count < 2 || total < 500f)
            {
                problem = "The Sylva to Bryson route came out too short.";
                return false;
            }
            path = pts.ToArray();
            along = dist.ToArray();
            fullRouteM = total;
            return true;
        }

        private static List<TrackNode>? RouteNodes(IGraphView graph, Location start, Location end)
        {
            var steps = new List<RouteSearch.Step>();
            if (!graph.FindRoute(start, end, HeuristicCosts.Zero, steps, out _, maxIterations: 200000) || steps.Count == 0)
            {
                return null;
            }
            var nodes = new List<TrackNode>();
            foreach (var step in steps)
            {
                TrackNode? node = step.Node ?? NodeAtEnd(step.Location);
                if (node != null && (nodes.Count == 0 || nodes[nodes.Count - 1] != node))
                {
                    nodes.Add(node);
                }
            }
            return nodes;
        }

        private static TrackNode? NodeAtEnd(Location loc)
        {
            if (loc.segment == null)
            {
                return null;
            }
            if (loc.distance < 0.001f)
            {
                return loc.segment.NodeForEnd(loc.end);
            }
            if (Mathf.Abs(loc.distance - loc.segment.GetLength()) < 0.001f)
            {
                return loc.segment.NodeForEnd(loc.end == TrackSegment.End.A ? TrackSegment.End.B : TrackSegment.End.A);
            }
            return null;
        }

        private static PassengerStop? FindStop(string id)
        {
            var all = PassengerStop.FindAll().ToList();
            return all.FirstOrDefault(s => string.Equals(s.identifier, id, StringComparison.OrdinalIgnoreCase))
                ?? all.FirstOrDefault(s => s.identifier != null && s.identifier.IndexOf(id, StringComparison.OrdinalIgnoreCase) >= 0);
        }
    }

    /// <summary>Lives only while a benchmark is requested or running.</summary>
    internal sealed class BenchmarkHost : MonoBehaviour
    {
        private void Update() => Benchmark.Tick();
    }
}
