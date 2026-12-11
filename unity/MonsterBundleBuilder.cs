// Builds one monster's asset bundle for Monster Framework: its rigged model (no animations needed) as the prefab "Monster",
// every material made HDRP/Lit with the model's own textures, and any sounds (named roar, hurt, die, attack, or anything
// else for the monster's own mechanic). Copied into Company R&D's Unity project (Assets/MonsterFramework/Editor) by
// tools/build_monster.sh, which also copies the monster's model folder to Assets/MonsterFramework/Monster and runs:
// Unity.exe -batchmode -projectPath <project> -executeMethod MonsterBundleBuilder.Build -quit -logFile <log> -monsterBundle <name>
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
    static readonly List<string> report = new List<string>();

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
        AssetDatabase.Refresh();
        if (Directory.Exists(Gen)) AssetDatabase.DeleteAsset(Gen);
        Directory.CreateDirectory(Gen);
        AssetDatabase.Refresh();
        var lit = Shader.Find("HDRP/Lit") ?? throw new Exception("HDRP/Lit shader not found");

        var pngs = Directory.GetFiles(Root, "*.*", SearchOption.AllDirectories)
            .Where(f => f.EndsWith(".png", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".tga", StringComparison.OrdinalIgnoreCase))
            .Select(f => f.Replace('\\', '/')).ToList();
        foreach (var p in pngs)
        {
            var ti = (TextureImporter)AssetImporter.GetAtPath(p);
            ti.textureType = p.ToLowerInvariant().Contains("normal") ? TextureImporterType.NormalMap : TextureImporterType.Default;
            ti.maxTextureSize = 2048; ti.SaveAndReimport();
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
                            ?? (pngs.Count(p => !p.ToLowerInvariant().Contains("normal")) == 1 ? pngs.First(p => !p.ToLowerInvariant().Contains("normal")) : null);
                        if (named != null) tex = AssetDatabase.LoadAssetAtPath<Texture2D>(named);
                    }
                    hd = new Material(lit) { name = "Monster_" + key };
                    if (tex != null) { hd.SetTexture("_BaseColorMap", tex); col = Color.white; }
                    hd.SetColor("_BaseColor", col);
                    var normal = pngs.FirstOrDefault(p => p.ToLowerInvariant().Contains("normal"));
                    if (normal != null) { hd.SetTexture("_NormalMap", AssetDatabase.LoadAssetAtPath<Texture2D>(normal)); hd.EnableKeyword("_NORMALMAP"); }
                    hd.SetFloat("_Metallic", 0f); hd.SetFloat("_Smoothness", 0.3f);
                    try { UnityEditor.Rendering.HighDefinition.HDShaderUtils.ResetMaterialKeywords(hd); } catch { }
                    AssetDatabase.CreateAsset(hd, $"{Gen}/Monster_{Safe(key)}.mat");
                    made[key] = hd;
                    report.Add($"material {key}: {(tex != null ? "texture " + tex.name : "colour only")}");
                }
                mats[i] = made[key];
            }
            r.sharedMaterials = mats;
            if (r is SkinnedMeshRenderer sk) sk.updateWhenOffscreen = true;   // the framework moves bones the renderer doesn't know about
        }
        inst.name = "Monster";
        PrefabUtility.SaveAsPrefabAsset(inst, $"{Gen}/Monster.prefab");
        UnityEngine.Object.DestroyImmediate(inst);

        var names = new List<string> { $"{Gen}/Monster.prefab" };
        foreach (var s in Directory.GetFiles(Root, "*.*", SearchOption.AllDirectories)
                     .Where(f => new[] { ".wav", ".ogg", ".mp3" }.Contains(Path.GetExtension(f).ToLowerInvariant())).Select(f => f.Replace('\\', '/')))
        {
            var ai = (AudioImporter)AssetImporter.GetAtPath(s);
            var set = ai.defaultSampleSettings; set.loadType = AudioClipLoadType.DecompressOnLoad; ai.defaultSampleSettings = set; ai.SaveAndReimport();
            names.Add(s);
            report.Add("sound: " + Path.GetFileNameWithoutExtension(s));
        }
        var outDir = "MonsterBuild";
        if (Directory.Exists(outDir)) Directory.Delete(outDir, true);
        Directory.CreateDirectory(outDir);
        var build = new[] { new AssetBundleBuild { assetBundleName = bundle, assetNames = names.ToArray() } };
        var manifest = BuildPipeline.BuildAssetBundles(outDir, build, BuildAssetBundleOptions.ChunkBasedCompression, BuildTarget.StandaloneWindows64);
        if (manifest == null) throw new Exception("BuildAssetBundles returned null");
        File.WriteAllLines(Path.Combine(outDir, "build-report.txt"), report);
        Debug.Log("MONSTER BUNDLE OK " + bundle);
    }

    static string Safe(string s) => new string(s.Select(c => char.IsLetterOrDigit(c) ? c : '_').ToArray());
}
