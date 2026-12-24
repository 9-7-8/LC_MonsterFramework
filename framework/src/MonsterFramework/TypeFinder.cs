using System;
using System.Collections.Generic;

namespace MonsterFramework
{
    /// <summary>A type by its full name, from any loaded mod, without AccessTools.TypeByName: that one lists every type of every loaded
    /// assembly on each call (and logs each assembly it can't read), which took seconds per call in a pack of 260 mods (measured 2026-12-19:
    /// a monster's first spawn froze the game for 21 s). This asks each assembly for the one name, and remembers the answer; a type that
    /// wasn't found is only looked for again once another assembly has loaded.</summary>
    internal static class TypeFinder
    {
        static readonly Dictionary<string, Type> found = new Dictionary<string, Type>();
        static readonly Dictionary<string, int> missing = new Dictionary<string, int>();

        internal static Type Find(string fullName)
        {
            if (string.IsNullOrEmpty(fullName)) return null;
            lock (found)
            {
                if (found.TryGetValue(fullName, out var known)) return known;
                var all = AppDomain.CurrentDomain.GetAssemblies();
                if (missing.TryGetValue(fullName, out var count) && count == all.Length) return null;
                foreach (var assembly in all)
                {
                    Type t = null;
                    try { t = assembly.GetType(fullName, false); }
                    catch (Exception) { /* this assembly can't load it (a missing dependency): the same as not having it */ }
                    if (t != null) { missing.Remove(fullName); return found[fullName] = t; }
                }
                missing[fullName] = all.Length;
                return null;
            }
        }
    }
}
