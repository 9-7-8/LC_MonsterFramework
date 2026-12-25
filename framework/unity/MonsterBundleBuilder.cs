// Builds one monster's asset bundle for Monster Framework: its rigged model (no animations needed) as the prefab "Monster",
// every material made HDRP/Lit with the model's own textures (and its glow: an emissive map, or with glow.txt the texture's
// bright parts), and any sounds (named roar, hurt, die, attack, or anything
// else for the monster's own mechanic). Copied into Company R&D's Unity project (Assets/MonsterFramework/Editor) by
// tools/build_monster.sh, which also copies the monster's model folder to Assets/MonsterFramework/Monster and runs:
// Unity.exe -batchmode -projectPath <project> -executeMethod MonsterBundleBuilder.Build -quit -logFile <log> -monsterBundle <name>
//   [-monsterTexture 2048]   (the largest side of any texture; 1024 without it)
//
// What is in the bundle, by the name it is loaded with: the prefab ("Monster") and each sound (its file name), as always,
// and since 0.1.23 every texture ("tex/<its name>"), material ("mat/<its name>") and mesh ("mesh/<its name>"), so the
// framework or another mod can free one and load it again by name.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

public static class MonsterBundleBuilder
{
    const string Root = "Assets/MonsterFramework/Monster";
    const string Gen = "Assets/MonsterFramework/Generated";
    /// <summary>A sound longer than this many seconds stays compressed in memory (decompressed, a stereo minute is 10 MB).</summary>
    const float LongSound = 2f;
    static readonly int[] textureSizes = { 256, 512, 1024, 2048, 4096 };
    static readonly List<string> report = new List<string>();
    /// <summary>The largest side of any texture in the bundle: 1024, or what -monsterTexture says (a 2048 texture takes four
    /// times the memory, all session).</summary>
    static int maxTexture = 1024;
    // what goes into the bundle (asset paths) and the name each is loaded with
    static readonly List<string> assets = new List<string>(), addresses = new List<string>();

    public static void Build()
    {
        try { BuildInner(); }
        catch (Exception e) { Debug.LogError("MONSTER BUNDLE FAILED: " + e); EditorApplication.Exit(1); }
    }

    static string Arg(string name)
    {
        var a = Environment.GetCommandLineArgs();
        int i = Array.IndexOf(a, name);
        return i >= 0 && i + 1 < a.Length ? a[i + 1] : null;
    }

    static void BuildInner()
    {
        string bundle = (Arg("-monsterBundle") ?? throw new Exception("no -monsterBundle")).ToLowerInvariant();
        string size = Arg("-monsterTexture");
        if (size != null && (!int.TryParse(size, out maxTexture) || !textureSizes.Contains(maxTexture)))
            throw new Exception("-monsterTexture must be one of " + string.Join(", ", textureSizes) + ", not " + size);
        report.Add($"textures: at most {maxTexture} px");
        AssetDatabase.Refresh();
        if (Directory.Exists(Gen)) AssetDatabase.DeleteAsset(Gen);
        Directory.CreateDirectory(Gen);
        AssetDatabase.Refresh();
        var lit = Shader.Find("HDRP/Lit") ?? throw new Exception("HDRP/Lit shader not found");
        ReadGlowSettings();

        var pngs = Directory.GetFiles(Root, "*.*", SearchOption.AllDirectories)
            .Where(f => f.EndsWith(".png", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".tga", StringComparison.OrdinalIgnoreCase))
            .Select(f => f.Replace('\\', '/')).ToList();
        foreach (var p in pngs)
        {
            var ti = (TextureImporter)AssetImporter.GetAtPath(p);
            ti.textureType = p.ToLowerInvariant().Contains("normal") ? TextureImporterType.NormalMap : TextureImporterType.Default;
            if (IsMetalMap(p)) ti.sRGBTexture = false;   // metal/roughness values are data, not colours
            ti.maxTextureSize = maxTexture; ti.SaveAndReimport();
        }

        var fbx = Directory.GetFiles(Root, "*.fbx", SearchOption.AllDirectories).Select(f => f.Replace('\\', '/')).FirstOrDefault()
            ?? throw new Exception("no .fbx in the model folder");
        var mi = (ModelImporter)AssetImporter.GetAtPath(fbx);
        mi.animationType = ModelImporterAnimationType.Generic;   // keeps the skin and bones; the framework removes the Animator
        mi.importAnimation = false;
        mi.isReadable = true;                                     // Extermination Crew bakes the dead pose into a body
        mi.materialImportMode = ModelImporterMaterialImportMode.ImportStandard;
        mi.SaveAndReimport();
        report.Add("model: " + Path.GetFileName(fbx));

        var src = AssetDatabase.LoadAssetAtPath<GameObject>(fbx);
        var inst = (GameObject)PrefabUtility.InstantiatePrefab(src);
        PrefabUtility.UnpackPrefabInstance(inst, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
        foreach (var a in inst.GetComponentsInChildren<Animator>(true)) UnityEngine.Object.DestroyImmediate(a);

        // one HDRP/Lit material per material on the model, with its texture: the material's own, else a picture named like
        // the material, else the only picture in the folder
        // with several materials, a picture named for one material is never put on another
        oneMaterial = inst.GetComponentsInChildren<Renderer>(true).SelectMany(r => r.sharedMaterials).Where(m => m != null).Select(m => m.name).Distinct().Count() <= 1;
        var made = new Dictionary<string, Material>();
        foreach (var r in inst.GetComponentsInChildren<Renderer>(true))
        {
            var mats = r.sharedMaterials;
            for (int i = 0; i < mats.Length; i++)
            {
                var m = mats[i];
                string key = m != null ? m.name : "Default";
                if (!made.TryGetValue(key, out var hd))
                {
                    Texture tex = null; Color col = Color.white;
                    if (m != null)
                    {
                        foreach (var prop in new[] { "_BaseColorMap", "_MainTex", "_BaseMap" }) if (m.HasProperty(prop) && m.GetTexture(prop) != null) { tex = m.GetTexture(prop); break; }
                        foreach (var prop in new[] { "_BaseColor", "_Color" }) if (m.HasProperty(prop)) { col = m.GetColor(prop); break; }
                    }
                    if (tex == null)
                    {
                        var named = pngs.FirstOrDefault(p => string.Equals(Path.GetFileNameWithoutExtension(p), key, StringComparison.OrdinalIgnoreCase))
                            ?? (pngs.Count(IsColourMap) == 1 ? pngs.First(IsColourMap) : null);
                        if (named != null) tex = AssetDatabase.LoadAssetAtPath<Texture2D>(named);
                    }
                    hd = new Material(lit) { name = "Monster_" + key };
                    if (tex != null) { hd.SetTexture("_BaseColorMap", tex); col = Color.white; }
                    hd.SetColor("_BaseColor", col);
                    // the normal map named after this material first (models with several materials), else the only one
                    var normals = pngs.Where(p => p.ToLowerInvariant().Contains("normal")).ToList();
                    var normal = normals.FirstOrDefault(p => Path.GetFileNameWithoutExtension(p).ToLowerInvariant().Contains(key.ToLowerInvariant()))
                        ?? (normals.Count == 1 ? normals[0] : null);
                    if (normal != null) { hd.SetTexture("_NormalMap", AssetDatabase.LoadAssetAtPath<Texture2D>(normal)); hd.EnableKeyword("_NORMALMAP"); }
                    hd.SetFloat("_Metallic", 0f); hd.SetFloat("_Smoothness", 0.3f);
                    string maskFrom = Mask(hd, m, key, tex, pngs);
                    string glowFrom = Glow(hd, m, key, tex, pngs);
                    try { UnityEditor.Rendering.HighDefinition.HDShaderUtils.ResetMaterialKeywords(hd); } catch { }
                    AssetDatabase.CreateAsset(hd, $"{Gen}/Monster_{Safe(key)}.mat");
                    made[key] = hd;
                    report.Add($"material {key}: {(tex != null ? "texture " + tex.name : "colour only")}{(maskFrom != null ? ", metal/smoothness from " + maskFrom : "")}{(glowFrom != null ? ", glow from " + glowFrom : "")}");
                }
                mats[i] = made[key];
            }
            r.sharedMaterials = mats;
            if (r is SkinnedMeshRenderer sk) sk.updateWhenOffscreen = true;   // the framework moves bones the renderer doesn't know about
        }
        // each mesh as an asset of its own (a copy of the model file's, so the file itself stays out of the bundle)
        var meshes = new Dictionary<Mesh, Mesh>();
        foreach (var sk in inst.GetComponentsInChildren<SkinnedMeshRenderer>(true)) if (sk.sharedMesh != null) sk.sharedMesh = OwnMesh(sk.sharedMesh, meshes);
        foreach (var mf in inst.GetComponentsInChildren<MeshFilter>(true)) if (mf.sharedMesh != null) mf.sharedMesh = OwnMesh(mf.sharedMesh, meshes);
        inst.name = "Monster";
        PrefabUtility.SaveAsPrefabAsset(inst, $"{Gen}/Monster.prefab");
        UnityEngine.Object.DestroyImmediate(inst);

        // the prefab and the sounds keep the names they always had (their paths: Unity also finds them by file name)
        assets.Clear(); addresses.Clear();
        Name($"{Gen}/Monster.prefab", $"{Gen}/Monster.prefab");
        foreach (var s in Directory.GetFiles(Root, "*.*", SearchOption.AllDirectories)
                     .Where(f => new[] { ".wav", ".ogg", ".mp3" }.Contains(Path.GetExtension(f).ToLowerInvariant())).Select(f => f.Replace('\\', '/')))
        {
            var clip = AssetDatabase.LoadAssetAtPath<AudioClip>(s);
            float seconds = clip != null ? clip.length : 0f;
            var ai = (AudioImporter)AssetImporter.GetAtPath(s);
            var set = ai.defaultSampleSettings;
            set.loadType = seconds > LongSound ? AudioClipLoadType.CompressedInMemory : AudioClipLoadType.DecompressOnLoad;
            ai.defaultSampleSettings = set; ai.SaveAndReimport();
            Name(s, s);
            report.Add($"sound: {Path.GetFileNameWithoutExtension(s)} ({seconds:0.0} s, {(seconds > LongSound ? "compressed in memory" : "decompressed on load")})");
        }
        foreach (var mesh in meshes.Values) Name(AssetDatabase.GetAssetPath(mesh), "mesh/" + mesh.name);
        foreach (var hd in made.Values)
        {
            Name(AssetDatabase.GetAssetPath(hd), "mat/" + hd.name);
            foreach (var prop in hd.GetTexturePropertyNames())
            {
                var tex = hd.GetTexture(prop);
                if (tex == null) continue;
                // a picture inside the model file can't be named without putting the whole file in the bundle
                if (AssetDatabase.IsMainAsset(tex)) Name(AssetDatabase.GetAssetPath(tex), "tex/" + tex.name);
                else report.Add($"texture {tex.name} is inside the model file: it gets no name of its own (save it as a picture next to the model)");
            }
        }
        var outDir = "MonsterBuild";
        if (Directory.Exists(outDir)) Directory.Delete(outDir, true);
        Directory.CreateDirectory(outDir);
        var build = new[] { new AssetBundleBuild { assetBundleName = bundle, assetNames = assets.ToArray(), addressableNames = addresses.ToArray() } };
        var manifest = BuildPipeline.BuildAssetBundles(outDir, build, BuildAssetBundleOptions.ChunkBasedCompression, BuildTarget.StandaloneWindows64);
        if (manifest == null) throw new Exception("BuildAssetBundles returned null");
        File.WriteAllLines(Path.Combine(outDir, "build-report.txt"), report);
        Debug.Log("MONSTER BUNDLE OK " + bundle);
    }

    /// <summary>Puts an asset in the bundle under the name it is loaded with. Names differ in more than upper and lower case:
    /// a second asset that would take a name already used goes in unnamed (it is still there for whatever uses it).</summary>
    static void Name(string path, string address)
    {
        if (assets.Contains(path)) return;
        if (addresses.Contains(address, StringComparer.OrdinalIgnoreCase)) { report.Add($"{path} gets no name of its own: {address} is already taken (give one of the two another name)"); return; }
        assets.Add(path); addresses.Add(address);
        if (address != path) report.Add($"named {address}");
    }

    /// <summary>The copy of a mesh that goes into the bundle: the same mesh in every way (still readable, for the
    /// framework's rig rebuild and Extermination Crew's bodies), saved as an asset of its own.</summary>
    static Mesh OwnMesh(Mesh mesh, Dictionary<Mesh, Mesh> done)
    {
        if (done.TryGetValue(mesh, out var own)) return own;
        own = UnityEngine.Object.Instantiate(mesh);
        own.name = mesh.name;
        AssetDatabase.CreateAsset(own, $"{Gen}/Mesh{done.Count}_{Safe(mesh.name)}.asset");
        return done[mesh] = own;
    }

    // ---------------- glow ----------------
    // glow.txt in the model folder (optional), lines of key = value:
    //   from = auto | map | bright   (auto: an emissive map if there is one, else the texture's bright parts)
    //   brightness = 0.75            (bright: how bright a pixel must be, 0 to 1)
    //   saturation = 0.3             (bright: how strongly coloured, 0 to 1; 0 lets white parts glow too)
    //   strength = 12                (how strongly it glows; the game's own setting can change it later)
    //   exposure = 0.25              (0 = glows the same in the dark and in daylight, 1 = dimmed like everything else)
    // Without glow.txt, only a model with an emissive map glows (strength 12).
    static bool oneMaterial = true;
    static readonly Dictionary<string, string> glow = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    static bool glowFile;

    static void ReadGlowSettings()
    {
        glow.Clear();
        var path = Path.Combine(Root, "glow.txt");
        glowFile = File.Exists(path);
        if (!glowFile) return;
        foreach (var line in File.ReadAllLines(path))
        {
            int eq = line.IndexOf('=');
            if (eq > 0 && !line.TrimStart().StartsWith("#")) glow[line.Substring(0, eq).Trim()] = line.Substring(eq + 1).Trim();
        }
        report.Add("glow.txt: " + string.Join(", ", glow.Select(kv => kv.Key + " = " + kv.Value)));
    }

    static float G(string key, float def) => glow.TryGetValue(key, out var v) && float.TryParse(v, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float f) ? f : def;

    /// <summary>Gives the HDRP material its glow, if the model has one. Returns where the glow came from, or null.</summary>
    static string Glow(Material hd, Material src, string key, Texture baseTex, List<string> pngs)
    {
        string from = glow.TryGetValue("from", out var f) ? f.ToLowerInvariant() : "auto";
        Texture map = null; Color tint = Color.white; string where = null;
        if (from != "bright")
        {
            if (src != null)
                foreach (var prop in new[] { "_EmissiveColorMap", "_EmissionMap" })
                    if (src.HasProperty(prop) && src.GetTexture(prop) != null) { map = src.GetTexture(prop); where = "the model's emissive map " + map.name; break; }
            if (map == null)
            {
                // a picture named like an emissive map, the one named after this material or its texture first
                var cands = pngs.Where(p => { var n = Path.GetFileNameWithoutExtension(p).ToLowerInvariant(); return n.Contains("emiss") || n.Contains("emission") || n.Contains("glow"); }).ToList();
                string stem = baseTex != null ? baseTex.name.ToLowerInvariant().Split('_')[0] : "";
                var pick = cands.FirstOrDefault(p => Path.GetFileNameWithoutExtension(p).ToLowerInvariant().Contains(key.ToLowerInvariant()))
                    ?? (stem.Length > 0 ? cands.FirstOrDefault(p => Path.GetFileNameWithoutExtension(p).ToLowerInvariant().StartsWith(stem)) : null)
                    ?? (cands.Count == 1 && oneMaterial ? cands[0] : null);
                if (pick != null) { map = AssetDatabase.LoadAssetAtPath<Texture2D>(pick); where = "the picture " + Path.GetFileName(pick); }
            }
            if (map != null && src != null && src.HasProperty("_EmissionColor") && src.GetColor("_EmissionColor").maxColorComponent > 0.01f) tint = src.GetColor("_EmissionColor");
        }
        if (map == null && glowFile && from != "map" && baseTex != null)
        {
            map = BrightParts(baseTex, key, G("brightness", 0.75f), G("saturation", 0.3f));
            if (map != null) where = $"the bright parts of {baseTex.name}";
        }
        if (map == null) return null;
        float strength = Mathf.Max(0f, G("strength", 12f));
        hd.SetTexture("_EmissiveColorMap", map);
        hd.EnableKeyword("_EMISSIVE_COLOR_MAP");
        // the colour the light gives off: the map's own average glow colour, tinted, at full brightness
        var avg = AverageGlow(map) * tint;
        if (avg.maxColorComponent < 0.001f) avg = Color.white;
        var ldr = avg / avg.maxColorComponent; ldr.a = 1f;
        hd.SetFloat("_UseEmissiveIntensity", 0f);
        hd.SetColor("_EmissiveColorLDR", ldr);
        // the map holds the colours; the colour here only sets how strong it is (white × strength), so the map's own
        // colours show. The light colour is kept apart in _EmissiveColorLDR for the mod to read.
        hd.SetColor("_EmissiveColor", Color.white * strength);
        hd.SetFloat("_EmissiveExposureWeight", Mathf.Clamp01(G("exposure", 0.25f)));
        return where;
    }

    /// <summary>A picture that could be the colour texture: not a normal, metal/roughness or glow map.</summary>
    static bool IsColourMap(string path)
    {
        var n = Path.GetFileNameWithoutExtension(path).ToLowerInvariant();
        return !n.Contains("normal") && !IsMetalMap(path) && !n.Contains("emiss") && !n.Contains("glow");
    }

    static bool IsMetalMap(string path)
    {
        var n = Path.GetFileNameWithoutExtension(path).ToLowerInvariant();
        return !n.Contains("normal") && (n.Contains("metal") || n.Contains("rough") || n == "orm" || n.EndsWith("_orm"));
    }

    /// <summary>Metal and smoothness: HDRP/Lit reads them from a mask map (R metal, G occlusion, B detail, A smoothness). Made
    /// from the model material's own metallic map (Unity's layout: R metal, A smoothness), or else a picture named like a
    /// metal/roughness map. Such a picture from a glTF/GLB model is packed the glTF way (G roughness, B metal); a grey picture
    /// is metal only. glow.txt can say which: mask=gltf, mask=unity or mask=grey (or mask=off).</summary>
    static string Mask(Material hd, Material src, string key, Texture baseTex, List<string> pngs)
    {
        string how = glow.TryGetValue("mask", out var mk) ? mk.ToLowerInvariant() : "auto";
        if (how == "off") return null;
        Texture map = null; string where = null; string layout = how;
        if (src != null)
            foreach (var prop in new[] { "_MaskMap", "_MetallicGlossMap" })
                if (src.HasProperty(prop) && src.GetTexture(prop) != null)
                {
                    if (prop == "_MaskMap") { hd.SetTexture("_MaskMap", src.GetTexture(prop)); hd.EnableKeyword("_MASKMAP"); return "the model's mask map"; }
                    map = src.GetTexture(prop); where = "the model's metallic map " + map.name; if (layout == "auto") layout = "unity"; break;
                }
        if (map == null)
        {
            var cands = pngs.Where(IsMetalMap).ToList();
            string stem = baseTex != null ? baseTex.name.ToLowerInvariant().Split('_')[0] : "";
            var pick = cands.FirstOrDefault(p => Path.GetFileNameWithoutExtension(p).ToLowerInvariant().Contains(key.ToLowerInvariant()))
                ?? (stem.Length > 0 ? cands.FirstOrDefault(p => Path.GetFileNameWithoutExtension(p).ToLowerInvariant().StartsWith(stem)) : null)
                ?? (cands.Count == 1 && oneMaterial ? cands[0] : null);
            if (pick == null) return null;
            map = AssetDatabase.LoadAssetAtPath<Texture2D>(pick); where = "the picture " + Path.GetFileName(pick);
        }
        var px = Read(map, maxTexture, out int w, out int h, linear: true);
        if (px == null) return null;
        if (layout == "auto")
        {
            // grey (all three channels alike) = metal only; otherwise the glTF packing
            int step = Mathf.Max(1, px.Length / 4096), grey = 0, n = 0;
            for (int i = 0; i < px.Length; i += step, n++) if (Mathf.Abs(px[i].r - px[i].g) < 0.03f && Mathf.Abs(px[i].g - px[i].b) < 0.03f) grey++;
            layout = grey > n * 0.95f ? "grey" : "gltf";
        }
        float baseSmooth = Mathf.Clamp01(G("smoothness", 0.3f));
        var outPx = new Color[px.Length];
        for (int i = 0; i < px.Length; i++)
        {
            var c = px[i];
            float metal, smooth;
            switch (layout)
            {
                case "unity": metal = c.r; smooth = c.a; break;
                case "grey": metal = c.r; smooth = baseSmooth; break;
                default: metal = c.b; smooth = 1f - c.g; break;   // glTF: G roughness, B metal
            }
            outPx[i] = new Color(metal, 1f, 0f, smooth);
        }
        var t = new Texture2D(w, h, TextureFormat.RGBA32, false, true);
        t.SetPixels(outPx); t.Apply();
        string path = $"{Gen}/{Safe(key)}_mask.png";
        File.WriteAllBytes(path, t.EncodeToPNG());
        UnityEngine.Object.DestroyImmediate(t);
        AssetDatabase.ImportAsset(path);
        var ti = (TextureImporter)AssetImporter.GetAtPath(path);
        ti.sRGBTexture = false; ti.mipmapEnabled = true; ti.maxTextureSize = maxTexture; ti.SaveAndReimport();
        hd.SetTexture("_MaskMap", AssetDatabase.LoadAssetAtPath<Texture2D>(path));
        hd.EnableKeyword("_MASKMAP");
        // with a mask map, HDRP/Lit scales its values by these ranges
        hd.SetFloat("_Metallic", 1f);
        hd.SetFloat("_SmoothnessRemapMin", 0f); hd.SetFloat("_SmoothnessRemapMax", 1f);
        hd.SetFloat("_AORemapMin", 0f); hd.SetFloat("_AORemapMax", 1f);
        report.Add($"mask map for {key}: {layout} layout from {map.name}");
        return where + $" ({layout})";
    }

    /// <summary>A glow map made from a texture: its bright, coloured pixels keep their colour, the rest goes black.</summary>
    static Texture2D BrightParts(Texture src, string key, float minV, float minS)
    {
        var px = Read(src, maxTexture, out int w, out int h);
        if (px == null) return null;
        var outPx = new Color[px.Length];
        int lit = 0;
        for (int i = 0; i < px.Length; i++)
        {
            Color.RGBToHSV(px[i], out _, out float s, out float v);
            // a soft edge (0.08 wide) so the glow doesn't end in hard pixel steps
            float k = Mathf.Clamp01((v - minV) / 0.08f) * Mathf.Clamp01((s - minS) / 0.08f + (minS <= 0f ? 1f : 0f));
            outPx[i] = new Color(px[i].r * k, px[i].g * k, px[i].b * k, 1f);
            if (k > 0.5f) lit++;
        }
        report.Add($"glow from bright parts of {src.name}: {100f * lit / px.Length:0.0}% of the texture glows");
        if (lit == 0) return null;
        var t = new Texture2D(w, h, TextureFormat.RGBA32, false);
        t.SetPixels(outPx); t.Apply();
        string path = $"{Gen}/{Safe(key)}_glow.png";
        File.WriteAllBytes(path, t.EncodeToPNG());
        UnityEngine.Object.DestroyImmediate(t);
        AssetDatabase.ImportAsset(path);
        var ti = (TextureImporter)AssetImporter.GetAtPath(path);
        ti.sRGBTexture = true; ti.mipmapEnabled = true; ti.maxTextureSize = maxTexture; ti.SaveAndReimport();
        return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
    }

    static Color AverageGlow(Texture map)
    {
        var px = Read(map, 256, out _, out _);
        if (px == null) return Color.white;
        Color sum = Color.black; float wsum = 0f;
        foreach (var c in px) { float wgt = c.maxColorComponent; sum += c * wgt; wsum += wgt; }
        return wsum > 0f ? sum / wsum : Color.white;
    }

    /// <summary>A texture's pixels (it needn't be readable): drawn onto a temporary picture and read back, at most max wide.</summary>
    static Color[] Read(Texture src, int max, out int w, out int h, bool linear = false)
    {
        w = Mathf.Min(src.width, max); h = Mathf.Max(1, Mathf.RoundToInt(src.height * (w / (float)src.width)));
        var rt = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32, linear ? RenderTextureReadWrite.Linear : RenderTextureReadWrite.sRGB);
        var prev = RenderTexture.active;
        try
        {
            Graphics.Blit(src, rt);
            RenderTexture.active = rt;
            var t = new Texture2D(w, h, TextureFormat.RGBA32, false, linear);
            t.ReadPixels(new Rect(0, 0, w, h), 0, 0); t.Apply();
            var px = t.GetPixels();
            UnityEngine.Object.DestroyImmediate(t);
            return px;
        }
        catch (Exception e) { report.Add("couldn't read " + src.name + ": " + e.Message); return null; }
        finally { RenderTexture.active = prev; RenderTexture.ReleaseTemporary(rt); }
    }

    static string Safe(string s) => new string(s.Select(c => char.IsLetterOrDigit(c) ? c : '_').ToArray());
}
