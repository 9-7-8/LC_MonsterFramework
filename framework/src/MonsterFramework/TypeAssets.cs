using System.Collections.Generic;
using UnityEngine;

namespace MonsterFramework
{
    /// <summary>What a monster type keeps in memory for its look: the materials it is drawn with and the textures in them,
    /// each texture with the name it has in the monster's asset bundle ("tex/&lt;name&gt;", in bundles built since 0.1.23).
    /// With the names, a texture that another mod freed while the monster wasn't around (Resources.UnloadAsset) can be
    /// loaded again and put back: Unity doesn't do that by itself, and the monster would be drawn black.
    /// Made the first time someone asks (see <see cref="Api.TexturesOf"/>), so it costs nothing at start-up and nothing in
    /// a pack where no mod asks.</summary>
    internal sealed class TypeAssets
    {
        /// <summary>The texture slots the framework fills (MonsterType.Remake).</summary>
        static readonly int[] maps =
        {
            Shader.PropertyToID("_BaseColorMap"), Shader.PropertyToID("_NormalMap"),
            Shader.PropertyToID("_MaskMap"), Shader.PropertyToID("_EmissiveColorMap"),
        };

        struct Slot
        {
            internal Material Material;
            internal int Map;
            internal Texture Texture;
            internal string Address;
        }

        internal readonly List<Material> Materials = new List<Material>();
        readonly List<Slot> slots = new List<Slot>();
        /// <summary>The open bundle every one of the textures can be loaded from by name; null if there is none.</summary>
        readonly AssetBundle bundle;

        internal TypeAssets(MonsterType type)
        {
            foreach (var mat in Look.Materials(type.Prefab.transform))
            {
                Materials.Add(mat);
                foreach (int map in maps)
                {
                    var tex = mat.HasTexture(map) ? mat.GetTexture(map) : null;
                    if (tex != null) slots.Add(new Slot { Material = mat, Map = map, Texture = tex, Address = "tex/" + tex.name });
                }
            }
            bundle = FindBundle();
        }

        /// <summary>The textures can be freed and brought back: every one of them is in an open bundle under its name.</summary>
        internal bool Reloadable => bundle != null;

        internal List<Texture> Textures()
        {
            var list = new List<Texture>();
            foreach (var s in slots) if (!list.Contains(s.Texture)) list.Add(s.Texture);
            return list;
        }

        /// <summary>The loaded bundle that holds all of the textures under their names. Loading a texture that is in
        /// memory gives back the same object, which is how a bundle of another monster with a like-named texture is told apart.</summary>
        AssetBundle FindBundle()
        {
            if (slots.Count == 0) return null;
            foreach (var b in AssetBundle.GetAllLoadedAssetBundles())
            {
                if (b == null || b.isStreamedSceneAssetBundle) continue;
                bool all = true;
                foreach (var s in slots)
                    if (!b.Contains(s.Address) || b.LoadAsset<Texture>(s.Address) != s.Texture) { all = false; break; }
                if (all) return b;
            }
            return null;
        }

        /// <summary>Loads every texture by its name and puts those that came back as a new object (they had been freed) into
        /// their materials. A texture still in memory is the same object as before and nothing changes. Returns how many
        /// slots were filled again.</summary>
        internal int Reload()
        {
            if (bundle == null) return 0;
            int filled = 0;
            for (int i = 0; i < slots.Count; i++)
            {
                var s = slots[i];
                if (s.Material == null) continue;
                var tex = bundle.LoadAsset<Texture>(s.Address);
                if (tex == null || ReferenceEquals(tex, s.Texture)) continue;
                s.Material.SetTexture(s.Map, tex);
                s.Texture = tex;
                slots[i] = s;
                filled++;
            }
            return filled;
        }

        /// <summary>A material gave up one of its textures for good (its glow was turned off): it isn't put back.</summary>
        internal void Drop(Material mat, int map) => slots.RemoveAll(s => s.Material == mat && s.Map == map);
    }
}
