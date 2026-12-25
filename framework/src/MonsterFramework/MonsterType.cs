using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using BepInEx;
using BepInEx.Configuration;
using LethalLib.Modules;
using UnityEngine;
using UnityEngine.AI;

namespace MonsterFramework
{
    /// <summary>One registered monster: its spec, its settings, the game's EnemyType and the network prefab built for it.</summary>
    public class MonsterType
    {
        static AudioClip silence;
        /// <summary>A silent 1-sample clip for the game's sound fields it plays without checking for null.</summary>
        internal static AudioClip Silence => silence != null ? silence : (silence = AudioClip.Create("MonsterFramework_silence", 1, 1, 44100, false));

        internal static readonly List<MonsterType> All = new List<MonsterType>();

        /// <summary>What its mod asked for.</summary>
        public MonsterSpec Spec { get; private set; }
        /// <summary>The game's own record of this monster (name, power level, prefab).</summary>
        public EnemyType EnemyType { get; private set; }
        /// <summary>The network prefab the game spawns.</summary>
        public GameObject Prefab { get; private set; }
        /// <summary>Its name, as in the spec.</summary>
        public string Name => Spec.Name;
        /// <summary>The plugin that registered it.</summary>
        public BaseUnityPlugin Owner { get; private set; }

        internal ConfigEntry<bool> Enabled;
        internal ConfigEntry<int> Health, Damage, MaxCount;
        internal ConfigEntry<float> Speed, PowerLevel, SoundVolume;
        internal ConfigEntry<string> Spawns;
        internal ConfigEntry<GlowMode> Glow;
        internal string Key;          // normalised name
        internal Transform Visual;    // the model holder inside the prefab
        internal SoundSet Sounds;     // its sounds by event, numbered the same on every computer
        internal bool KeepLoaded;     // Api.Keep: no mod may free its textures
        TypeAssets assets;

        /// <summary>Its materials and textures, for the memory part of the API; read from the prefab the first time it's asked
        /// for. Null for a type that was never built (turned off in the settings).</summary>
        internal TypeAssets Assets => assets ?? (Prefab != null ? assets = new TypeAssets(this) : null);

        /// <summary>A mod has asked for its materials or textures, so it may have freed some.</summary>
        internal bool AssetsAsked => assets != null;

        /// <summary>A material stopped using one of its textures for good: no type puts it back.</summary>
        internal static void Forget(Material mat, int map) { foreach (var t in All) t.assets?.Drop(mat, map); }

        /// <summary>Brings back any of its textures that a mod freed (<see cref="Api.EnsureLoaded"/>); says so in the log.</summary>
        internal int EnsureLoaded()
        {
            int filled = Assets?.Reload() ?? 0;
            if (filled > 0) Plugin.Log.LogInfo($"{Name}: {filled} texture{(filled == 1 ? "" : "s")} had been freed and {(filled == 1 ? "was" : "were")} loaded again");
            return filled;
        }

        internal static string Norm(string s) => s == null ? "" : new string(s.Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();

        internal static MonsterType Create(BaseUnityPlugin owner, MonsterSpec spec)
        {
            if (spec == null || string.IsNullOrWhiteSpace(spec.Name)) { Plugin.Log.LogError("A monster without a name can't be added"); return null; }
            if (All.Any(t => t.Key == Norm(spec.Name))) { Plugin.Log.LogError($"There's already a monster called {spec.Name}"); return null; }
            if (spec.Mechanic != null && !typeof(MonsterMechanic).IsAssignableFrom(spec.Mechanic)) { Plugin.Log.LogError($"{spec.Name}: its Mechanic isn't a MonsterMechanic"); return null; }
            var t = new MonsterType { Spec = spec, Owner = owner, Key = Norm(spec.Name) };
            t.BindSettings();
            t.Sounds = new SoundSet(spec);
            All.Add(t);
            if (!t.Enabled.Value) { Plugin.Log.LogInfo($"{spec.Name} is turned off in the settings"); return t; }
            t.Build();
            t.RegisterSpawns();
            if (spec.Prey) Prey.AddNamedHunters(spec.HuntedBy);
            Hooks.Registered(t);
            Plugin.Log.LogInfo($"{spec.Name} added (from {owner?.Info?.Metadata?.Name ?? "?"}): {t.Health.Value} health, {t.Damage.Value} damage, spawns {t.Spawns.Value}, sounds: {t.Sounds.Describe()}");
            return t;
        }

        void BindSettings()
        {
            var cfg = Plugin.Instance.Config;
            string s = "Monster - " + Spec.Name;
            Enabled = cfg.Bind(s, "Enabled", true, $"{Spec.Name} spawns at all. Needs a restart.");
            Health = cfg.Bind(s, "Health", Spec.Health, new ConfigDescription($"Hits to kill a {Spec.Name} with a shovel. The host's setting counts.", new AcceptableValueRange<int>(1, 1000)));
            Damage = cfg.Bind(s, "Damage", Spec.Damage, new ConfigDescription($"Damage per hit on a player (100 = a full-health player).", new AcceptableValueRange<int>(0, 200)));
            Speed = cfg.Bind(s, "SpeedMultiplier", 1f, new ConfigDescription("Walking and chasing speed, times this.", new AcceptableValueRange<float>(0.2f, 3f)));
            Spawns = cfg.Bind(s, "Spawns", Spec.Spawns, "Where and how often it spawns: moon = weight, separated by commas (All, Vanilla, Modded, or a moon's name). Needs a restart.");
            MaxCount = cfg.Bind(s, "MaxCount", Spec.MaxCount, new ConfigDescription("At most this many at once. Needs a restart.", new AcceptableValueRange<int>(0, 50)));
            PowerLevel = cfg.Bind(s, "PowerLevel", Spec.PowerLevel, new ConfigDescription("How much of a moon's monster budget it uses. Needs a restart.", new AcceptableValueRange<float>(0f, 10f)));
            Glow = cfg.Bind(s, "Glow", Spec.Glow, $"The {Spec.Name}'s glow from its model. Auto keeps it only when the game is known to draw it (otherwise the whole model can glow white); Map always keeps it; Off turns it off. Needs a restart.");
            SoundVolume = cfg.Bind(s, "SoundVolume", Mathf.Clamp(Spec.SoundVolume, 0f, 2f), new ConfigDescription($"How loud the {Spec.Name}'s sounds are on this computer (1 = as recorded, 0 = silent).", new AcceptableValueRange<float>(0f, 2f)));
            LethalConfigSupport.TryRegister(cfg, Plugin.Description, Plugin.Log, s + "/Health", s + "/Damage", s + "/SpeedMultiplier", s + "/SoundVolume");
        }

        void Build()
        {
            var e = ScriptableObject.CreateInstance<EnemyType>();
            e.name = "MonsterFramework_" + Key;
            e.enemyName = Spec.Name;
            e.isOutsideEnemy = Spec.Where != Where.Inside;
            e.isDaytimeEnemy = Spec.Where == Where.Daytime;
            e.PowerLevel = PowerLevel.Value;
            e.MaxCount = MaxCount.Value;
            e.numberSpawned = 0;
            e.probabilityCurve = AnimationCurve.Constant(0f, 1f, 1f);
            e.useNumberSpawnedFalloff = false;
            e.spawnInGroupsOf = 1;
            e.canDie = true;
            e.canBeStunned = true;
            e.canBeDestroyed = true;
            e.destroyOnDeath = false;
            e.doorSpeedMultiplier = 1f;
            e.stunTimeMultiplier = 1f;
            e.stunGameDifficultyMultiplier = 0f;
            e.loudnessMultiplier = 1f;
            e.SizeLimit = NavSizeLimit.NoLimit;
            e.hitBodySFX = null;   // the framework plays its hurt sounds itself (variants, volume setting)
            e.deathSFX = Silence;   // the game's death code plays this without a null check (Virox run 3: 77 "null AudioClip" warnings); the framework plays its own die sound
            EnemyType = e;

            var p = LethalLib.Modules.NetworkPrefabs.CreateNetworkPrefab("MonsterFramework_" + Key);
            int enemies = LayerMask.NameToLayer("Enemies");
            if (enemies >= 0) p.layer = enemies;
            p.tag = "Enemy";
            var agent = p.AddComponent<NavMeshAgent>();
            agent.speed = Spec.Speed; agent.angularSpeed = 400f; agent.acceleration = 14f; agent.stoppingDistance = 0f;
            agent.radius = 0.5f; agent.height = 2f; agent.obstacleAvoidanceType = ObstacleAvoidanceType.LowQualityObstacleAvoidance;

            var visual = new GameObject("Visual");
            visual.transform.SetParent(p.transform, false);
            Visual = visual.transform;

            var hit = new GameObject("Collision");
            hit.transform.SetParent(p.transform, false);
            if (enemies >= 0) hit.layer = enemies;
            hit.tag = "Enemy";
            var box = hit.AddComponent<BoxCollider>(); box.isTrigger = true; box.size = new Vector3(1f, 1.8f, 1f); box.center = new Vector3(0f, 0.9f, 0f);
            var rb = hit.AddComponent<Rigidbody>(); rb.isKinematic = true; rb.useGravity = false;
            var detect = hit.AddComponent<EnemyAICollisionDetect>();

            var scan = new GameObject("ScanNode");
            scan.transform.SetParent(p.transform, false);
            int scanLayer = LayerMask.NameToLayer("ScanNode"); if (scanLayer >= 0) scan.layer = scanLayer;
            var sc = scan.AddComponent<BoxCollider>(); sc.isTrigger = true; sc.size = Vector3.one; sc.center = new Vector3(0f, 1f, 0f);
            var node = scan.AddComponent<ScanNodeProperties>();
            node.headerText = Spec.Name; node.subText = ""; node.nodeType = 1; node.minRange = 1; node.maxRange = 30; node.requiresLineOfSight = true; node.creatureScanID = -1;

            var eye = new GameObject("Eye");
            eye.transform.SetParent(p.transform, false);
            eye.transform.localPosition = new Vector3(0f, 1.4f, 0.2f);

            float range = Mathf.Clamp(Spec.SoundRange, 5f, 120f);
            var sfx = p.AddComponent<AudioSource>(); sfx.playOnAwake = false; sfx.spatialBlend = 1f; sfx.rolloffMode = AudioRolloffMode.Linear; sfx.maxDistance = range;
            var voiceGo = new GameObject("Voice"); voiceGo.transform.SetParent(p.transform, false);
            var voice = voiceGo.AddComponent<AudioSource>(); voice.playOnAwake = false; voice.spatialBlend = 1f; voice.rolloffMode = AudioRolloffMode.Linear; voice.maxDistance = range * 1.3f;

            var ai = p.AddComponent<MonsterAI>();
            ai.enemyType = e;
            ai.eye = eye.transform;
            ai.creatureSFX = sfx; ai.creatureVoice = voice;
            ai.dieSFX = Silence;   // played by the framework (see MonsterAI.KillEnemy); silent, not null, for the game's unchecked PlayOneShot
            ai.AIIntervalTime = 0.2f;
            ai.updatePositionThreshold = 0.25f;
            ai.syncMovementSpeed = 0.22f;
            ai.exitVentAnimationTime = 0.5f;
            ai.enemyHP = Health.Value;
            ai.enemyBehaviourStates = new[] { new EnemyBehaviourState { name = "Roam" }, new EnemyBehaviourState { name = "Chase" }, new EnemyBehaviourState { name = "Flee" } };
            detect.mainScript = ai;
            e.enemyPrefab = p;
            Prefab = p;
            if (Spec.Model != null) SetModel(Spec.Model);
        }

        /// <summary>Puts a model in the monster (the spec's, or one made later, before the monster first spawns). The collider,
        /// scan box, eye and navigation size follow the model's size.</summary>
        public void SetModel(GameObject model)
        {
            if (Visual == null || model == null) return;
            assets = null;   // read again from the new model when next asked for
            for (int i = Visual.childCount - 1; i >= 0; i--) UnityEngine.Object.Destroy(Visual.GetChild(i).gameObject);
            var m = UnityEngine.Object.Instantiate(model, Visual, false);
            m.name = "Model";
            m.SetActive(true);   // a model kept switched off as a template would otherwise stay invisible
            m.transform.localPosition = Vector3.zero; m.transform.localRotation = Quaternion.identity; m.transform.localScale = Vector3.one * Spec.ModelScale;
            // a model brings no scripts of its own: its animator (if any) and colliders would fight the framework
            foreach (var a in m.GetComponentsInChildren<Animator>(true)) UnityEngine.Object.Destroy(a);
            foreach (var c in m.GetComponentsInChildren<Collider>(true)) UnityEngine.Object.Destroy(c);
            // the rig at 1:1 scale with its bones in their bind pose (Rig.cs); ToBindPose only when a mesh isn't readable
            var upright = Rig.Normalise(m, Spec.Name) ?? ToBindPose(m);
            m.transform.localRotation = Quaternion.Euler(0f, Spec.ModelTurn, 0f) * upright;
            Remake(m, Spec);
            if (Spec.ModelSize > 0f)
            {
                var b0 = Bounds(m); float longest = Mathf.Max(b0.size.x, Mathf.Max(b0.size.y, b0.size.z));
                if (longest > 1e-4f) { m.transform.localScale *= Spec.ModelSize / longest; Plugin.Log.LogInfo($"{Spec.Name}: scaled by {Spec.ModelSize / longest:G4} so its longest side is {Spec.ModelSize} m (ModelSize)"); }
            }
            int enemies = LayerMask.NameToLayer("Enemies");
            foreach (var t in m.GetComponentsInChildren<Transform>(true)) if (enemies >= 0) t.gameObject.layer = enemies;
            var b = Bounds(m);
            // a model whose head is at the back was made facing the other way (Blender and Unity disagree on forward): turn it
            var head = Motion.FindHead(m.transform);
            if (Spec.ModelTurn == 0f && head != null && Visual.InverseTransformPoint(head.position).z - b.center.z < -0.1f * Mathf.Max(b.size.x, b.size.z))
            {
                m.transform.localRotation = Quaternion.Euler(0f, 180f, 0f) * upright;
                b = Bounds(m);
                Plugin.Log.LogInfo($"{Spec.Name}: its head ({head.name}) was at the back, so the model was turned around");
            }
            if (Mathf.Max(b.size.x, Mathf.Max(b.size.y, b.size.z)) < 0.3f)
                Plugin.Log.LogWarning($"{Spec.Name}: the model is drawn only {b.size} m big: give it a bigger ModelScale, or ModelSize = its size in metres");
            float h = Mathf.Max(0.3f, b.size.y), w = Mathf.Max(0.3f, Mathf.Max(b.size.x, b.size.z));
            m.transform.localPosition = new Vector3(-b.center.x, -b.min.y, -b.center.z);
            var box = Prefab.transform.Find("Collision").GetComponent<BoxCollider>();
            box.size = new Vector3(Mathf.Max(0.6f, b.size.x), h, Mathf.Max(0.6f, b.size.z)); box.center = new Vector3(0f, h / 2f, 0f);
            var scan = Prefab.transform.Find("ScanNode");
            scan.localPosition = new Vector3(0f, h * 0.6f, 0f);
            Prefab.transform.Find("Eye").localPosition = new Vector3(0f, h * 0.85f, w * 0.3f);
            var agent = Prefab.GetComponent<NavMeshAgent>();
            agent.radius = Mathf.Clamp(w * 0.4f, 0.3f, 1.5f); agent.height = Mathf.Clamp(h, 0.5f, 4f);
            Size = b.size;
        }

        static readonly Dictionary<Material, Material> remade = new Dictionary<Material, Material>();
        /// <summary>The framework's remade materials (so the glow check can tell them from the game's own).</summary>
        internal static IEnumerable<Material> Remade => remade.Values;

        /// <summary>A material built into a bundle carries a copy of the shader that this game build may not draw (it shows
        /// magenta), so every material is made again on the game's own HDRP/Lit, keeping its textures, colour and finish.</summary>
        static void Remake(GameObject m, MonsterSpec spec)
        {
            var lit = Shader.Find("HDRP/Lit");
            if (lit == null) { Plugin.Log.LogWarning("The game's HDRP/Lit shader wasn't found: models keep their own materials"); return; }
            foreach (var r in m.GetComponentsInChildren<Renderer>(true))
            {
                var mats = r.sharedMaterials;
                for (int i = 0; i < mats.Length; i++)
                {
                    var src = mats[i];
                    if (src == null) continue;
                    if (!remade.TryGetValue(src, out var mat))
                    {
                        mat = new Material(lit) { name = src.name };
                        // the bundle's material had its keywords set by HDRP's own editor code (MonsterBundleBuilder); a material
                        // made here starts with none, and a mix the game's build doesn't carry is drawn wrongly (a glow map
                        // ignored, so the whole model glows), so its keywords come along too
                        try { mat.shaderKeywords = src.shaderKeywords; } catch (Exception x) { Plugin.Log.LogDebug($"keywords of {src.name}: {x.Message}"); }
                        foreach (var t in new[] { "_BaseColorMap", "_NormalMap", "_MaskMap", "_EmissiveColorMap" })
                            if (src.HasProperty(t) && src.GetTexture(t) != null) mat.SetTexture(t, src.GetTexture(t));
                        if (src.HasProperty("_MainTex") && src.GetTexture("_MainTex") != null && mat.GetTexture("_BaseColorMap") == null) mat.SetTexture("_BaseColorMap", src.GetTexture("_MainTex"));
                        if (src.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", src.GetColor("_BaseColor"));
                        foreach (var f in new[] { "_Metallic", "_Smoothness", "_NormalScale" }) if (src.HasProperty(f)) mat.SetFloat(f, src.GetFloat(f));
                        if (mat.GetTexture("_NormalMap") != null) { mat.EnableKeyword("_NORMALMAP"); if (!src.IsKeywordEnabled("_NORMALMAP_OBJECT_SPACE")) mat.EnableKeyword("_NORMALMAP_TANGENT_SPACE"); }
                        if (mat.GetTexture("_MaskMap") != null) mat.EnableKeyword("_MASKMAP");
                        // a glow (built by MonsterBundleBuilder from an emissive map or the texture's bright parts) keeps its
                        // colour, strength and how much the camera's exposure dims it; without these it would barely show
                        foreach (var f in new[] { "_EmissiveExposureWeight", "_UseEmissiveIntensity", "_EmissiveIntensity", "_EmissiveIntensityUnit", "_AlbedoAffectEmissive" })
                            if (src.HasProperty(f)) mat.SetFloat(f, src.GetFloat(f));
                        if (src.HasProperty("_EmissiveColorLDR")) mat.SetColor("_EmissiveColorLDR", src.GetColor("_EmissiveColorLDR"));
                        if (mat.GetTexture("_EmissiveColorMap") != null)
                        {
                            mat.EnableKeyword("_EMISSIVE_COLOR_MAP");
                            var glow = src.HasProperty("_EmissiveColor") ? src.GetColor("_EmissiveColor") : Color.black;
                            mat.SetColor("_EmissiveColor", glow.maxColorComponent > 0.001f ? glow : Color.white);
                        }
                        if (spec.DoubleSided) DoubleSide(mat);
                        // a hidden material's name is matched whole or at its end, case ignored ("material0" is "Monster_M02material0" but
                        // not "Monster_M01MainMaterial001": a match anywhere hid the prowler's body in render run 15)
                        bool hide = spec.HiddenMaterials != null && spec.HiddenMaterials.Any(h => !string.IsNullOrEmpty(h) && src.name.EndsWith(h.Trim(), StringComparison.OrdinalIgnoreCase));
                        var (open, cut) = hide ? (1f, 0.5f) : spec.AlphaClip ? SeeThrough(mat.GetTexture("_BaseColorMap")) : (0f, 0.5f);
                        if (hide || open >= 0.1f)
                        {
                            AlphaClipOn(mat, hide, cut);
                            Plugin.Log.LogInfo(hide ? $"{spec.Name}: material {src.name} hidden (HiddenMaterials)" : $"{spec.Name}: material {src.name} is cut out where its picture is see-through ({open:P0} of it, alpha under {cut:0.00})");
                        }
                        // metal and smoothness capped only when the monster asks (a mask map's values are scaled by the remap
                        // ranges); left alone by default, as capping every model washed out the right ones (render run 12)
                        float maxMetal = Mathf.Clamp01(spec.MaxMetal), maxSmooth = Mathf.Clamp01(spec.MaxSmoothness);
                        if (maxMetal < 1f)
                        {
                            mat.SetFloat("_MetallicRemapMin", 0f); mat.SetFloat("_MetallicRemapMax", maxMetal);
                            if (mat.GetTexture("_MaskMap") == null) mat.SetFloat("_Metallic", Mathf.Min(mat.GetFloat("_Metallic"), maxMetal));
                        }
                        if (maxSmooth < 1f)
                        {
                            mat.SetFloat("_SmoothnessRemapMin", 0f); mat.SetFloat("_SmoothnessRemapMax", maxSmooth);
                            if (mat.GetTexture("_MaskMap") == null) mat.SetFloat("_Smoothness", Mathf.Min(mat.GetFloat("_Smoothness"), maxSmooth));
                        }
                        remade[src] = mat;
                    }
                    mats[i] = mat;
                }
                r.sharedMaterials = mats;
            }
        }

        static readonly Dictionary<Texture, (float share, float cut)> seeThrough = new Dictionary<Texture, (float, float)>();
        /// <summary>The share of a picture that is see-through, read on the graphics card (bundle pictures aren't readable),
        /// and the alpha it is cut at: a half, or a third of the picture's highest alpha when that is low (the grimhound's
        /// hair, alpha at most 0.45 and cut at 0.15 in its file, was cut away whole at a half in render run 15).</summary>
        static (float share, float cut) SeeThrough(Texture t)
        {
            if (t == null) return (0f, 0.5f);
            if (seeThrough.TryGetValue(t, out var v)) return v;
            v = (0f, 0.5f);
            var rt = RenderTexture.GetTemporary(64, 64, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
            var was = RenderTexture.active;
            try
            {
                Graphics.Blit(t, rt);
                RenderTexture.active = rt;
                var read = new Texture2D(64, 64, TextureFormat.RGBA32, false, true);
                read.ReadPixels(new Rect(0, 0, 64, 64), 0, 0); read.Apply();
                var px = read.GetPixels32(); int under = 0, top = 0;
                foreach (var c in px) top = Math.Max(top, c.a);
                float cut = Mathf.Min(0.5f, top / 255f / 3f);
                foreach (var c in px) if (c.a / 255f < cut) under++;
                v = ((float)under / px.Length, cut);
                UnityEngine.Object.Destroy(read);
            }
            catch (Exception x) { Plugin.Log.LogDebug($"reading the alpha of {t.name}: {x.Message}"); }
            finally { RenderTexture.active = was; RenderTexture.ReleaseTemporary(rt); }
            seeThrough[t] = v;
            return v;
        }

        /// <summary>Cuts an HDRP/Lit material out where its base alpha is under a half (as the game's own alpha-tested
        /// materials do); hidden: cut out everywhere.</summary>
        static void AlphaClipOn(Material mat, bool hidden, float cut)
        {
            mat.SetFloat("_AlphaCutoffEnable", 1f);
            mat.SetFloat("_AlphaCutoff", cut);
            if (mat.HasProperty("_AlphaCutoffShadow")) mat.SetFloat("_AlphaCutoffShadow", cut);
            mat.EnableKeyword("_ALPHATEST_ON");
            mat.renderQueue = 2450;
            // the game's build carries alpha-tested HDRP/Lit with double sides and a normal map (its leaves), or with a mask
            // map one-sided (the hoarding bug), but not all three: the mask map goes (cut-out cards are cloth, hair, feathers)
            if (mat.IsKeywordEnabled("_DOUBLESIDED_ON") && mat.GetTexture("_MaskMap") != null) { mat.SetTexture("_MaskMap", null); mat.DisableKeyword("_MASKMAP"); mat.SetFloat("_Metallic", 0f); mat.SetFloat("_Smoothness", Mathf.Min(mat.GetFloat("_Smoothness"), 0.3f)); }
            if (hidden) { var c = mat.GetColor("_BaseColor"); c.a = 0f; mat.SetColor("_BaseColor", c); }
        }

        /// <summary>Makes an HDRP/Lit material draw both sides, with the back's normals mirrored: the same settings as the
        /// game's own double-sided materials (BushWolfMat: _DOUBLESIDED_ON, cull off, normal mode 1, constants (1, 1, -1)).</summary>
        static void DoubleSide(Material mat)
        {
            mat.SetFloat("_DoubleSidedEnable", 1f);
            mat.SetFloat("_DoubleSidedNormalMode", 1f);
            mat.SetVector("_DoubleSidedConstants", new Vector4(1f, 1f, -1f, 0f));
            mat.SetFloat("_CullMode", 0f);
            mat.SetFloat("_CullModeForward", 0f);
            mat.EnableKeyword("_DOUBLESIDED_ON");
        }

        /// <summary>The model's size, in metres.</summary>
        public Vector3 Size { get; private set; }

        static Bounds Bounds(GameObject m)
        {
            var b = DrawnBounds(m, m.transform.parent.worldToLocalMatrix);
            return b.size != Vector3.zero ? b : new Bounds(new Vector3(0f, 0.9f, 0f), new Vector3(1f, 1.8f, 1f));
        }

        /// <summary>Puts every bone of the model's skinned meshes where the mesh's bind pose says it belongs, so the mesh is
        /// drawn the way it was modelled. The framework plays no clips, and a model converted from glTF can keep its bones in
        /// an animation's pose (render check run 4, 2026-12-11: meshes torn into spikes up to 10 m long). Parents go first;
        /// a bone used by several meshes takes the first one's bind pose. Returns the turn (in the model's own space, snapped
        /// to quarter turns) that points the skeleton (top bone to head) the way the file's own pose did: a bind pose made in
        /// Blender is often lying on its back (Z up) while the file's pose stood it up (render check run 5; turning by the top
        /// bone's own rotation instead tipped quadrupeds over in run 6). Identity when nothing moved.</summary>
        public static Quaternion ToBindPose(GameObject m)
        {
            var want = new Dictionary<Transform, Matrix4x4>();
            foreach (var sk in m.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (sk.sharedMesh == null) continue;
                var bones = sk.bones; var binds = sk.sharedMesh.bindposes;
                var at = sk.transform.localToWorldMatrix;
                for (int i = 0; i < bones.Length && i < binds.Length; i++)
                    if (bones[i] != null && !want.ContainsKey(bones[i])) want[bones[i]] = at * binds[i].inverse;
            }
            if (want.Count == 0) return Quaternion.identity;
            // parents before children: sort by depth
            int Depth(Transform t) { int d = 0; while (t != null) { d++; t = t.parent; } return d; }
            var top = want.Keys.OrderBy(Depth).First();
            var space = m.transform.worldToLocalMatrix;
            var stored = want.Keys.ToDictionary(t => t, t => space.MultiplyPoint3x4(t.position));
            foreach (var kv in want.OrderBy(k => Depth(k.Key)))
            {
                var t = kv.Key;
                var local = (t.parent != null ? t.parent.worldToLocalMatrix : Matrix4x4.identity) * kv.Value;
                var pos = (Vector3)local.GetColumn(3);
                var sx = ((Vector3)local.GetColumn(0)).magnitude; var sy = ((Vector3)local.GetColumn(1)).magnitude; var sz = ((Vector3)local.GetColumn(2)).magnitude;
                if (sx < 1e-8f || sy < 1e-8f || sz < 1e-8f) continue;
                if (local.determinant < 0f) sx = -sx;
                var rot = Quaternion.LookRotation((Vector3)local.GetColumn(2) / sz, (Vector3)local.GetColumn(1) / sy);
                t.localPosition = pos; t.localRotation = rot; t.localScale = new Vector3(sx, sy, sz);
            }
            // which way the skeleton runs (top bone to head, else to the bone farthest from it) in the file's pose and now
            var head = Motion.FindHead(m.transform);
            var refBone = head != null && stored.ContainsKey(head) ? head : stored.Keys.OrderByDescending(t => (stored[t] - stored[top]).sqrMagnitude).First();
            var was = stored[refBone] - stored[top];
            var now = space.MultiplyPoint3x4(refBone.position) - space.MultiplyPoint3x4(top.position);
            if (refBone == top || was.sqrMagnitude < 1e-10f || now.sqrMagnitude < 1e-10f) return Quaternion.identity;
            var turn = Quaternion.FromToRotation(now, was);
            Vector3 Snap(Vector3 v)
            {
                var a = new Vector3(Mathf.Abs(v.x), Mathf.Abs(v.y), Mathf.Abs(v.z));
                return a.x >= a.y && a.x >= a.z ? new Vector3(Mathf.Sign(v.x), 0, 0) : a.y >= a.z ? new Vector3(0, Mathf.Sign(v.y), 0) : new Vector3(0, 0, Mathf.Sign(v.z));
            }
            var f = Snap(turn * Vector3.forward); var u = Snap(turn * Vector3.up);
            if (Mathf.Abs(Vector3.Dot(f, u)) > 0.5f) return Quaternion.identity;
            return Quaternion.LookRotation(f, u);
        }

        /// <summary>Where a model's meshes are really drawn, in the space <paramref name="toSpace"/> maps world points into (zero
        /// size if it has none). A skinned mesh is measured as its bones pose it now (SkinnedMeshRenderer.BakeMesh), not by its
        /// mesh's own bounds: the framework plays no clips, so the bones keep the pose the file left them in, and in models
        /// converted from glTF that pose can be far from the bind pose (render check run 3, 2026-12-11: drawn up to 70 m from
        /// where the mesh bounds said, lying down, or under the floor).</summary>
        public static Bounds DrawnBounds(GameObject m, Matrix4x4 toSpace)
        {
            bool any = false; var b = new Bounds();
            void Add(Bounds mb, Matrix4x4 to)
            {
                for (int i = 0; i < 8; i++)
                {
                    var c = mb.center + Vector3.Scale(mb.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                    var w = to.MultiplyPoint3x4(c);
                    if (!any) { b = new Bounds(w, Vector3.zero); any = true; } else b.Encapsulate(w);
                }
            }
            foreach (var r in m.GetComponentsInChildren<Renderer>(true))
            {
                if (!r.enabled) continue;   // a stray part Rig switched off isn't drawn, so it isn't measured
                if (r is SkinnedMeshRenderer sk)
                {
                    if (sk.sharedMesh == null) continue;
                    var baked = new Mesh();
                    try
                    {
                        sk.BakeMesh(baked, true);
                        baked.RecalculateBounds();
                        if (baked.vertexCount > 0) Add(baked.bounds, toSpace * sk.transform.localToWorldMatrix);
                        else Add(sk.sharedMesh.bounds, toSpace * sk.transform.localToWorldMatrix);
                    }
                    catch (Exception x)
                    {
                        Plugin.Log.LogDebug($"measuring {r.name} posed: {x.Message}");
                        Add(sk.sharedMesh.bounds, toSpace * sk.transform.localToWorldMatrix);
                    }
                    finally { UnityEngine.Object.Destroy(baked); }
                    // its culling box follows the pose too, or a mesh drawn away from its bind pose is culled while on screen
                    sk.updateWhenOffscreen = true;
                    // drawn with the four bone weights a vertex that BakeMesh measured with (the game's own setting is two)
                    sk.quality = SkinQuality.Bone4;
                }
                else
                {
                    var mesh = r.GetComponent<MeshFilter>()?.sharedMesh;
                    if (mesh != null) Add(mesh.bounds, toSpace * r.transform.localToWorldMatrix);
                }
            }
            return any ? b : new Bounds();
        }

        static bool namesChecked;
        /// <summary>Coroner, Extermination Crew, EverythingCanDie and the terminal all go by a monster's name, so a framework
        /// monster sharing one with any other monster (the Thumper's own name is "Crawler") gets that monster's settings and
        /// lines. Said once, as an error, when the first lobby loads.</summary>
        internal static void CheckNames()
        {
            if (namesChecked) return;
            namesChecked = true;
            var others = Resources.FindObjectsOfTypeAll<EnemyType>().Where(e => e != null && !All.Any(t => t.EnemyType == e)).ToList();
            foreach (var t in All.Where(t => t.EnemyType != null))
            {
                var clash = others.FirstOrDefault(e => Norm(e.enemyName) == t.Key);
                if (clash != null) Plugin.Log.LogError($"{t.Name} has the same name as another monster ({clash.enemyName}, {clash.name}): other mods will mix them up. Give it another name.");
            }
        }

        void RegisterSpawns()
        {
            var levels = new Dictionary<Levels.LevelTypes, int>();
            var custom = new Dictionary<string, int>();
            foreach (var part in Spawns.Value.Split(','))
            {
                var kv = part.Split('=');
                if (kv.Length != 2 || !int.TryParse(kv[1].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int w) || w <= 0) continue;
                string moon = kv[0].Trim();
                if (Enum.TryParse(moon, true, out Levels.LevelTypes lt) || Enum.TryParse(moon + "Level", true, out lt)) levels[lt] = w;
                else custom[moon] = w;
            }
            var spawn = Spec.Where == Where.Inside ? Enemies.SpawnType.Default : Spec.Where == Where.Daytime ? Enemies.SpawnType.Daytime : Enemies.SpawnType.Outside;
            var info = ScriptableObject.CreateInstance<TerminalNode>();
            info.name = "MonsterFramework_" + Key + "_Info";
            info.creatureName = Spec.Name;
            info.displayText = (Spec.Description ?? $"{Spec.Name}.\n\nNo more is known about it.") + "\n\n";
            info.clearPreviousText = true; info.maxCharactersToType = 25;
            var word = ScriptableObject.CreateInstance<TerminalKeyword>();
            word.name = "MonsterFramework_" + Key + "_Keyword";
            word.word = Spec.Name.ToLowerInvariant();
            Enemies.RegisterEnemy(EnemyType, spawn, levels, custom, info, word);
        }
    }
}
