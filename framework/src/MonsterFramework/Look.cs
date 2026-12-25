using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEngine;

namespace MonsterFramework
{
    /// <summary>How a monster's glow (an emissive map, from MonsterBundleBuilder) is drawn. The game's build only carries the
    /// shader versions its own materials use, so a glow map with an unusual mix of features can be drawn as if the map weren't
    /// there: the whole model glows in one flat colour (white, at the glow's full strength). Auto keeps the glow only when one
    /// of the game's own materials glows with the same features, and otherwise turns it off (a mod's light still works).</summary>
    public enum GlowMode
    {
        /// <summary>Keep the glow map when the game is known to draw it, else turn it off.</summary>
        Auto,
        /// <summary>Always keep the glow map.</summary>
        Map,
        /// <summary>No glow from the model.</summary>
        Off
    }

    /// <summary>Checks each monster type's glow once, at its first spawn (by then the game's own materials are loaded), and
    /// writes what its materials use to the log.</summary>
    internal static class Look
    {
        const string GlowKw = "_EMISSIVE_COLOR_MAP";
        static readonly int glowMap = Shader.PropertyToID("_EmissiveColorMap");
        /// <summary>Keywords that change no texture lookups: a game material that has these as well still proves the glow works.</summary>
        static readonly HashSet<string> harmless = new HashSet<string>
        { "_NORMALMAP_TANGENT_SPACE", "_DISABLE_SSR", "_DISABLE_SSR_TRANSPARENT", "_DISABLE_DECALS", "_ENABLE_FOG_ON_TRANSPARENT" };
        static readonly HashSet<MonsterType> done = new HashSet<MonsterType>();
        /// <summary>One mix of keywords the game's own glowing materials use, and how many of them use it.</summary>
        sealed class GlowSet
        {
            internal HashSet<string> Keywords;
            internal string Text;
            internal int Materials;
        }
        static List<GlowSet> gameGlows;
        static int gameGlowMaterials;

        internal static IEnumerable<Material> Materials(EnemyAI m) => Materials(m != null ? m.transform : null);

        /// <summary>The materials under a monster's (or its prefab's) Visual.</summary>
        internal static IEnumerable<Material> Materials(Transform root)
        {
            var vis = root != null ? root.Find("Visual") : null;
            if (vis == null) yield break;
            var seen = new HashSet<Material>();
            foreach (var r in vis.GetComponentsInChildren<Renderer>(true))
                foreach (var mat in r.sharedMaterials)
                    if (mat != null && seen.Add(mat)) yield return mat;
        }

        /// <summary>The keyword mixes of the game's own glowing HDRP/Lit materials (not ours), read once. Each mix is kept
        /// once, however many materials share it: a big pack has thousands of glowing materials and a handful of mixes.</summary>
        static List<GlowSet> GameGlows()
        {
            if (gameGlows != null) return gameGlows;
            var ours = new HashSet<Material>(MonsterType.Remade);
            var sets = new Dictionary<string, GlowSet>();
            gameGlows = new List<GlowSet>();
            foreach (var m in Resources.FindObjectsOfTypeAll<Material>())
            {
                if (m == null || ours.Contains(m) || m.shader == null || m.shader.name != "HDRP/Lit" || !m.IsKeywordEnabled(GlowKw)) continue;
                var keywords = m.shaderKeywords;
                Array.Sort(keywords, StringComparer.Ordinal);
                string text = string.Join(" ", keywords);
                if (!sets.TryGetValue(text, out var set))
                {
                    sets[text] = set = new GlowSet { Keywords = new HashSet<string>(keywords), Text = text };
                    gameGlows.Add(set);
                }
                set.Materials++;
                gameGlowMaterials++;
            }
            return gameGlows;
        }

        /// <summary>A game material's keywords that hold all of ours, with nothing else but harmless ones; null if none.</summary>
        static HashSet<string> Match(HashSet<string> ours)
        {
            HashSet<string> best = null;
            foreach (var set in GameGlows())
            {
                var g = set.Keywords;
                if (!ours.IsSubsetOf(g) || !g.All(k => ours.Contains(k) || harmless.Contains(k))) continue;
                if (best == null || g.Count < best.Count) best = g;
            }
            return best;
        }

        /// <summary>At a type's first spawn (every computer, before its mechanic starts): keeps, adjusts or turns off its glow.</summary>
        internal static void FirstSpawn(MonsterAI ai) => Check(ai.Type, ai.transform);

        /// <summary>The glow check, once per type: at its first spawn, or earlier from <see cref="Warmup"/> on the type's prefab
        /// (a spawned copy shares the prefab's materials, so the result is the same).</summary>
        internal static void Check(MonsterType t, Transform root)
        {
            if (t == null || !done.Add(t)) return;
            var mode = t.Glow?.Value ?? GlowMode.Auto;
            foreach (var mat in Materials(root).ToList())
            {
                if (!mat.HasProperty("_EmissiveColorMap") || mat.GetTexture("_EmissiveColorMap") == null) continue;
                string result;
                if (mode == GlowMode.Map) result = "kept (Glow = Map)";
                else if (mode == GlowMode.Off) { TurnOff(mat); result = "turned off (Glow = Off)"; }
                else
                {
                    var ours = new HashSet<string>(mat.shaderKeywords);
                    var match = Match(ours);
                    var noMask = new HashSet<string>(ours.Where(k => k != "_MASKMAP"));
                    HashSet<string> match2 = match == null && ours.Contains("_MASKMAP") ? Match(noMask) : null;
                    if (match != null) { mat.shaderKeywords = match.ToArray(); result = "kept: the game has a glowing material with the same features"; }
                    else if (match2 != null) { mat.shaderKeywords = match2.ToArray(); result = "kept without its metal map: the game draws a glow map only that way"; }
                    else { TurnOff(mat); result = $"turned off: none of the game's {gameGlowMaterials} glowing materials has the same features, so the game may not draw it (set Glow = Map to try anyway)"; }
                }
                Plugin.Log.LogInfo($"{t.Name}'s glow on {mat.name}: {result}");
            }
            Plugin.Log.LogInfo($"{t.Name}'s look: {Describe(root)}");
        }

        static void TurnOff(Material mat)
        {
            mat.DisableKeyword(GlowKw);
            mat.SetTexture(glowMap, null);
            MonsterType.Forget(mat, glowMap);   // a mod bringing freed textures back (Api.EnsureLoaded) leaves this one out
            mat.SetColor("_EmissiveColor", Color.black);
            // _EmissiveColorLDR stays: it's the glow's colour, which a mod's light can still use
        }

        /// <summary>Each material: its shader, keywords, glow map, glow colour and strength settings.</summary>
        internal static string Describe(EnemyAI m) => Describe(m != null ? m.transform : null);

        internal static string Describe(Transform root)
        {
            var sb = new StringBuilder();
            foreach (var mat in Materials(root))
            {
                if (sb.Length > 0) sb.Append(" | ");
                sb.Append(mat.name).Append(": shader ").Append(mat.shader != null ? mat.shader.name : "none");
                sb.Append(", keywords [").Append(string.Join(" ", mat.shaderKeywords)).Append(']');
                Texture map = mat.HasProperty("_EmissiveColorMap") ? mat.GetTexture("_EmissiveColorMap") : null;
                sb.Append(", glow map ").Append(map != null ? map.name : "none");
                if (mat.HasProperty("_EmissiveColor")) sb.Append(", _EmissiveColor ").Append(mat.GetColor("_EmissiveColor"));
                if (mat.HasProperty("_EmissiveColorLDR")) sb.Append(", LDR ").Append(mat.GetColor("_EmissiveColorLDR"));
                foreach (var f in new[] { "_UseEmissiveIntensity", "_EmissiveExposureWeight" })
                    if (mat.HasProperty(f)) sb.Append(", ").Append(f).Append(' ').Append(mat.GetFloat(f).ToString("0.##"));
            }
            var common = GameGlows().OrderByDescending(g => g.Materials).Take(3).Select(g => $"[{g.Text}] ×{g.Materials}");
            sb.Append(" | the game's glowing HDRP/Lit materials: ").Append(gameGlowMaterials);
            sb.Append(" (most common: ").Append(string.Join(", ", common)).Append(')');
            return sb.ToString();
        }

        /// <summary>The middle of the model as drawn (its renderers' bounds), or the monster's position.</summary>
        internal static Vector3 Center(EnemyAI m)
        {
            if (m == null) return Vector3.zero;
            var vis = m.transform.Find("Visual");
            var rs = vis != null ? vis.GetComponentsInChildren<Renderer>() : new Renderer[0];
            if (rs.Length == 0) return m.transform.position;
            var b = rs[0].bounds;
            foreach (var r in rs) b.Encapsulate(r.bounds);
            return b.center;
        }
    }
}
