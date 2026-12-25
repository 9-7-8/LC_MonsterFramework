using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering.HighDefinition;
using Object = UnityEngine.Object;

namespace MonsterFramework
{
    /// <summary>Gets each monster type ready before it can spawn, so its first spawn doesn't freeze the game.
    ///
    /// Why (play night 2026-12-18): the first Virox Drone of the session froze the game for 3 and 11 s, right after its
    /// "glow"/"look" lines. Two costs land on that first spawn, in the middle of play:
    /// - the glow check reads every material loaded in the game (Resources.FindObjectsOfTypeAll), and in a big pack that's
    ///   tens of thousands;
    /// - the monster's materials are made at run time on the game's HDRP/Lit with their own keyword mix (MonsterType.Remake,
    ///   then maybe changed by the glow check), so the first time one is drawn, the game has to get that shader version ready
    ///   for every pass HDRP draws it in (depth, colour, motion, shadows), and the graphics driver compiles each of them.
    ///
    /// The fix: when the moon has finished generating (RoundManager.FinishGeneratingLevel, on every computer, while the ship
    /// is still landing), each monster type that hasn't been warmed yet gets its glow check done then, and a copy of its model
    /// is drawn once, far below the map, by a small camera of its own into a tiny picture. Then the copy, camera and picture
    /// are thrown away. That moves both costs into the landing, once per game session. The first real spawn then logs how
    /// long its Start took and how long the next frame took, so a remaining stall shows in the log.</summary>
    internal static class Warmup
    {
        internal static ConfigEntry<bool> Enabled;
        static readonly HashSet<MonsterType> warmed = new HashSet<MonsterType>();
        static readonly HashSet<MonsterType> firstSpawnLogged = new HashSet<MonsterType>();
        static Runner runner;
        static readonly Vector3 Far = new Vector3(0f, -2400f, 0f);

        internal static void Bind(ConfigFile cfg)
        {
            Enabled = cfg.Bind("General", "WarmUpWhileLanding", true,
                "Gets every monster built on the framework ready while the ship lands (its glow check, and its model drawn once out of sight), so the first one to spawn doesn't freeze the game for a few seconds. Each computer does its own. Off: the old way (everything at the first spawn).");
        }

        internal static void Patch(Harmony h)
        {
            var m = AccessTools.Method(typeof(RoundManager), "FinishGeneratingLevel");
            if (m == null) { Plugin.Log.LogWarning("Warm-up: RoundManager.FinishGeneratingLevel wasn't found, so monsters get ready at their first spawn (as before)"); return; }
            h.Patch(m, postfix: new HarmonyMethod(typeof(Warmup), nameof(LevelReady)));
        }

        // RoundManager.FinishGeneratingLevel: the moon is built and the ship is still coming down, so a short freeze isn't felt.
        static void LevelReady()
        {
            try
            {
                if (!Enabled.Value) return;
                var todo = new List<MonsterType>();
                foreach (var t in MonsterType.All) if (t?.Prefab != null && !warmed.Contains(t)) todo.Add(t);
                if (todo.Count == 0) return;
                Run().StartCoroutine(WarmAll(todo));
            }
            catch (Exception x) { Plugin.Log.LogWarning("Warm-up couldn't start (monsters get ready at their first spawn, as before): " + x); }
        }

        static Runner Run()
        {
            if (runner == null)
            {
                var go = new GameObject("MonsterFramework.Warmup") { hideFlags = HideFlags.HideAndDontSave };
                Object.DontDestroyOnLoad(go);
                runner = go.AddComponent<Runner>();
            }
            return runner;
        }

        static IEnumerator WarmAll(List<MonsterType> todo)
        {
            foreach (var t in todo)
            {
                if (t == null || !warmed.Add(t)) continue;
                long glowMs = -1, drawMs = -1;
                var sw = Stopwatch.StartNew();
                try { Look.Check(t, t.Prefab.transform); glowMs = sw.ElapsedMilliseconds; }
                catch (Exception x) { Plugin.Log.LogWarning($"Warm-up: {t.Name}'s glow check failed (it runs again at its first spawn): {x.Message}"); }
                sw.Restart();
                try { Draw(t); drawMs = sw.ElapsedMilliseconds; }
                catch (Exception x) { Plugin.Log.LogWarning($"Warm-up: {t.Name}'s model couldn't be drawn ahead (its first spawn may stall): {x.Message}"); }
                // the driver's work can land on the frames after the draw: measure them too
                float worst = 0f;
                for (int i = 0; i < 3; i++) { yield return null; worst = Mathf.Max(worst, Time.unscaledDeltaTime); }
                Plugin.Log.LogInfo($"Warm-up: {t.Name} ready before it can spawn (glow check {glowMs} ms, first draw {drawMs} ms, slowest frame after it {worst * 1000f:0} ms)");
            }
        }

        /// <summary>Draws a copy of the type's model once, far below the map, with a camera of its own, then throws it all away.</summary>
        static void Draw(MonsterType t)
        {
            var visual = t.Prefab.transform.Find("Visual");
            if (visual == null) return;
            GameObject copy = null, camGo = null;
            RenderTexture rt = null;
            try
            {
                copy = Object.Instantiate(visual.gameObject);
                copy.name = "MonsterFramework.Warmup." + t.Key;
                foreach (var tr in copy.GetComponentsInChildren<Transform>(true)) tr.gameObject.hideFlags = HideFlags.None;
                copy.transform.SetPositionAndRotation(Far, Quaternion.identity);
                copy.SetActive(true);
                var bounds = new Bounds(Far, Vector3.one);
                bool any = false;
                foreach (var r in copy.GetComponentsInChildren<Renderer>(true))
                {
                    r.enabled = true;
                    if (r is SkinnedMeshRenderer s) s.updateWhenOffscreen = true;
                    if (!any) { bounds = r.bounds; any = true; } else bounds.Encapsulate(r.bounds);
                }
                if (!any) return;
                float size = Mathf.Max(1f, bounds.extents.magnitude);
                rt = new RenderTexture(128, 128, 24) { name = "MonsterFramework.Warmup" };
                rt.Create();
                camGo = new GameObject("MonsterFramework.WarmupCamera") { hideFlags = HideFlags.HideAndDontSave };
                var cam = camGo.AddComponent<Camera>();
                cam.enabled = false;
                cam.targetTexture = rt;
                cam.fieldOfView = 60f;
                cam.nearClipPlane = 0.1f;
                cam.farClipPlane = size * 6f;
                camGo.AddComponent<HDAdditionalCameraData>();
                camGo.transform.position = bounds.center + new Vector3(0f, size * 0.5f, -size * 2.5f);
                camGo.transform.LookAt(bounds.center);
                cam.Render();
            }
            finally
            {
                if (camGo != null) Object.Destroy(camGo);
                if (copy != null) Object.Destroy(copy);
                if (rt != null) { rt.Release(); Object.Destroy(rt); }
            }
        }

        /// <summary>For the first spawn of each type this session: how long its Start took, and the frame after it.</summary>
        internal static void FirstSpawnTimed(MonsterType t, long startMs, long glowMs, long mechanicMs)
        {
            if (t == null || !firstSpawnLogged.Add(t)) return;
            string ahead = warmed.Contains(t) ? "warmed while landing" : "NOT warmed ahead";
            try { Run().StartCoroutine(NextFrame(t, startMs, glowMs, mechanicMs, ahead)); }
            catch (Exception) { Plugin.Log.LogInfo($"First {t.Name} this session ({ahead}): Start took {startMs} ms (glow check {glowMs} ms, mechanic {mechanicMs} ms)"); }
        }

        static IEnumerator NextFrame(MonsterType t, long startMs, long glowMs, long mechanicMs, string ahead)
        {
            float worst = 0f;
            for (int i = 0; i < 3; i++) { yield return null; worst = Mathf.Max(worst, Time.unscaledDeltaTime); }
            Plugin.Log.LogInfo($"First {t.Name} this session ({ahead}): Start took {startMs} ms (glow check {glowMs} ms, mechanic {mechanicMs} ms), slowest of the next 3 frames {worst * 1000f:0} ms");
        }

        class Runner : MonoBehaviour { }
    }
}
