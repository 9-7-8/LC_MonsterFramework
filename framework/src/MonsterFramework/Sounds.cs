using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEngine;

namespace MonsterFramework
{
    /// <summary>A monster's own sounds, by event. The framework plays the standard events by itself (on every computer, from
    /// the monster, in 3D): <see cref="Idle"/> now and then while it's alive, <see cref="Move"/> as a loop while it moves
    /// (footsteps, a hover hum; louder the faster it goes), <see cref="Notice"/> when it starts chasing, <see cref="Attack"/>
    /// when it hits, <see cref="Hurt"/> when it's hit, <see cref="Stun"/> when it's stunned, <see cref="Die"/> when it dies
    /// (the situations most of the game's own monsters have sounds for). Any other name is
    /// the monster's own, played when its mechanic calls <see cref="MonsterAI.PlaySound"/>. An event can have several clips
    /// (idle_1, idle_2 …): one is picked at random each time, the same one on every computer.</summary>
    public static class MonsterSounds
    {
        /// <summary>The standard event names, which are also the sound files' names in the bundle.</summary>
        public const string Idle = "idle", Move = "move", Notice = "notice", Attack = "attack", Hurt = "hurt", Stun = "stun", Die = "die";

        /// <summary>Older names for the standard events (the first version's Roar/Hurt/Die/Attack files).</summary>
        static readonly Dictionary<string, string> aliases = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        { { "roar", Notice }, { "spot", Notice }, { "alert", Notice }, { "hit", Hurt }, { "death", Die }, { "dead", Die }, { "ambient", Idle },
          { "aggro", Notice }, { "angry", Notice }, { "footsteps", Move }, { "walk", Move }, { "hover", Move }, { "loop", Move }, { "stunned", Stun } };

        static readonly Regex numbered = new Regex(@"^(.*?)[\s_\-\.]*\d+$");

        /// <summary>The event a clip's name stands for: lower case, numbers at the end dropped ("Idle_02" → "idle"), old names
        /// turned into the standard ones ("roar" → "notice").</summary>
        public static string EventOf(string clipName)
        {
            string n = (clipName ?? "").Trim().ToLowerInvariant();
            var m = numbered.Match(n);
            if (m.Success && m.Groups[1].Value.Length > 0) n = m.Groups[1].Value;
            return aliases.TryGetValue(n, out var a) ? a : n;
        }

        /// <summary>Every sound in the bundle, grouped by event from its file name (see <see cref="EventOf"/>). Put it in
        /// <see cref="MonsterSpec.Sounds"/>.</summary>
        public static Dictionary<string, AudioClip[]> FromBundle(AssetBundle bundle)
        {
            var d = new Dictionary<string, AudioClip[]>(StringComparer.OrdinalIgnoreCase);
            if (bundle == null) return d;
            foreach (var g in bundle.LoadAllAssets<AudioClip>().Where(c => c != null).GroupBy(c => EventOf(c.name)))
                d[g.Key] = g.OrderBy(c => c.name, StringComparer.OrdinalIgnoreCase).ToArray();
            return d;
        }
    }

    /// <summary>One monster type's sounds, with a fixed number for each event (the same on every computer, since every
    /// computer has the same mod) so a sound can be named in a network message by two small numbers.</summary>
    internal class SoundSet
    {
        internal readonly string[] Events;
        internal readonly AudioClip[][] Clips;
        readonly Dictionary<string, int> index = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        internal SoundSet(MonsterSpec spec)
        {
            var all = new Dictionary<string, List<AudioClip>>(StringComparer.OrdinalIgnoreCase);
            void Add(string evt, IEnumerable<AudioClip> clips)
            {
                if (string.IsNullOrWhiteSpace(evt) || clips == null) return;
                evt = MonsterSounds.EventOf(evt);
                if (!all.TryGetValue(evt, out var l)) all[evt] = l = new List<AudioClip>();
                foreach (var c in clips) if (c != null && !l.Contains(c)) l.Add(c);
            }
            if (spec.Sounds != null) foreach (var kv in spec.Sounds) Add(kv.Key, kv.Value);
#pragma warning disable CS0618
            Add(MonsterSounds.Notice, new[] { spec.Roar }); Add(MonsterSounds.Hurt, new[] { spec.Hurt });
            Add(MonsterSounds.Die, new[] { spec.Die }); Add(MonsterSounds.Attack, new[] { spec.Attack });
#pragma warning restore CS0618
            Events = all.Where(kv => kv.Value.Count > 0).Select(kv => kv.Key).OrderBy(k => k, StringComparer.Ordinal).ToArray();
            Clips = Events.Select(e => all[e].ToArray()).ToArray();
            for (int i = 0; i < Events.Length; i++) index[Events[i]] = i;
        }

        internal int IndexOf(string evt) => evt != null && index.TryGetValue(MonsterSounds.EventOf(evt), out int i) ? i : -1;
        internal bool Has(string evt) => IndexOf(evt) >= 0;
        internal int Count(int evt) => evt >= 0 && evt < Clips.Length ? Clips[evt].Length : 0;
        internal AudioClip Clip(int evt, int clip) => Count(evt) > 0 ? Clips[evt][Mathf.Abs(clip) % Clips[evt].Length] : null;
        internal string Describe() => Events.Length == 0 ? "no sounds" : string.Join(", ", Events.Select((e, i) => $"{e} ×{Clips[i].Length}"));
    }
}
