using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BepInEx;
using GameNetcodeStuff;
using HarmonyLib;
using UnityEngine;
using Object = UnityEngine.Object;

namespace MonsterFramework
{
    /// <summary>Debug builds only (never in a release). Registers two stand-in monsters made of plain shapes (no natural spawns),
    /// and with --mf-test, once the ship has landed (Modpack Builder's smoke test): spawning, the model, chasing, hitting a
    /// player, the shared damage system and its events, fleeing, dying, the mechanic's calls, live settings, Coroner's line
    /// and Extermination Crew's count, tier and body. LAN (--mb-lan-host / --mb-lan-join): the joiner sees the monster move,
    /// hurts it, and sees it die. The player can't be hurt. Lines "MF FACT/PASS/FAIL"; pictures BepInEx/mf-N-*.png.</summary>
    internal static class SelfTest
    {
        static string[] Args => Environment.GetCommandLineArgs();
        static bool Has(string a) => Args.Contains(a);
        static int passes, fails, warns, skips, pictures;
        static bool guard;
        internal static MonsterType Hunter, Skittish;
        static int spawned, hurt, killed, hitPlayer, mechSpawn, mechHurt, mechDeath, lastHitDamage;

        internal static void Start(GameObject host)
        {
            if (!Has("--mf-test")) return;
            Hunter = Api.Register(Plugin.Instance, new MonsterSpec
            {
                Name = "Test Stalker",
                Model = StandIn(new Color(0.55f, 0.1f, 0.1f)),
                Health = 4,
                Damage = 25,
                Spawns = "",
                Behaviour = HuntStyle.Hunter,
                Mechanic = typeof(TestMechanic),
                PowerLevel = 2f,
                DeathLine = "Was caught by the test stalker.",
                Description = "A test monster.",
            });
            Skittish = Api.Register(Plugin.Instance, new MonsterSpec
            {
                Name = "Test Skulker",
                Model = StandIn(new Color(0.15f, 0.35f, 0.15f)),
                ModelScale = 0.7f,
                Health = 3,
                Damage = 10,
                Spawns = "",
                Behaviour = HuntStyle.Skittish,
                DropTier = 3,
            });
            Api.MonsterSpawned += m => spawned++;
            Api.MonsterHurt += (m, d, by) => hurt++;
            Api.MonsterKilled += m => killed++;
            Api.PlayerHit += (m, p, d) => { hitPlayer++; lastHitDamage = d; };
            host.AddComponent<Runner>();
            var h = new Harmony(Plugin.Guid + ".test");
            h.Patch(AccessTools.Method(typeof(PlayerControllerB), nameof(PlayerControllerB.DamagePlayer)), prefix: new HarmonyMethod(typeof(SelfTest), nameof(NoHurt)) { priority = Priority.First });
            h.Patch(AccessTools.Method(typeof(PlayerControllerB), nameof(PlayerControllerB.KillPlayer)), prefix: new HarmonyMethod(typeof(SelfTest), nameof(NoHurt)) { priority = Priority.First });
            Fact("test = on");
        }

        class TestMechanic : MonsterMechanic
        {
            public override void OnSpawn() => mechSpawn++;
            public override void OnHurt(int damage, PlayerControllerB by) => mechHurt++;
            public override void OnDeath() => mechDeath++;
        }

        /// <summary>A stand-in "rigged" model: a body, two legs and a head bone, made of the game's plain shapes.</summary>
        static GameObject StandIn(Color c)
        {
            var root = new GameObject("StandIn"); root.SetActive(false); Object.DontDestroyOnLoad(root);
            var lit = Shader.Find("HDRP/Lit");
            var mat = lit != null ? new Material(lit) : null;
            if (mat != null) { mat.SetColor("_BaseColor", c); mat.color = c; }
            GameObject Part(PrimitiveType t, string name, Transform parent, Vector3 pos, Vector3 scale)
            {
                var g = GameObject.CreatePrimitive(t); g.name = name;
                g.transform.SetParent(parent, false); g.transform.localPosition = pos; g.transform.localScale = scale;
                if (mat != null) g.GetComponent<Renderer>().sharedMaterial = mat;
                return g;
            }
            var hips = new GameObject("Hips").transform; hips.SetParent(root.transform, false); hips.localPosition = new Vector3(0f, 0.8f, 0f);
            Part(PrimitiveType.Capsule, "Body", hips, new Vector3(0f, 0.35f, 0f), new Vector3(0.7f, 0.55f, 0.7f));
            Part(PrimitiveType.Cube, "LegL", hips, new Vector3(-0.2f, -0.4f, 0f), new Vector3(0.18f, 0.8f, 0.18f));
            Part(PrimitiveType.Cube, "LegR", hips, new Vector3(0.2f, -0.4f, 0f), new Vector3(0.18f, 0.8f, 0.18f));
            var head = new GameObject("Head").transform; head.SetParent(hips, false); head.localPosition = new Vector3(0f, 0.95f, 0f);
            Part(PrimitiveType.Sphere, "Skull", head, new Vector3(0f, 0.15f, 0.05f), new Vector3(0.45f, 0.4f, 0.5f));
            Part(PrimitiveType.Cube, "Snout", head, new Vector3(0f, 0.1f, 0.3f), new Vector3(0.2f, 0.15f, 0.3f));
            return root;
        }

        static bool NoHurt() => !guard;
        static void Fact(string s) => Plugin.Log.LogInfo("MF FACT " + s);
        static void Check(bool ok, string name, string detail = "")
        {
            if (ok) passes++; else fails++;
            Plugin.Log.LogInfo($"MF {(ok ? "PASS" : "FAIL")} {name}{(detail != "" ? " (" + detail + ")" : "")}");
            Tally();
        }
        static void Tally() => File.WriteAllText(Path.Combine(Paths.BepInExRootPath, "mf-selftest.txt"), $"passed {passes}\nfailed {fails}\nwarnings {warns}\nskipped {skips}\n");
        /// <summary>A check that can't be judged here (another mod's setting rules it out): neither a pass nor a fail.</summary>
        static void Skip(string name, string why)
        {
            skips++;
            Plugin.Log.LogInfo($"MF SKIP {name} ({why})");
            Tally();
        }
        /// <summary>A check that passed, but only just: counted as a pass and listed as a warning.</summary>
        static void Warn(string name, string detail = "")
        {
            passes++; warns++;
            Plugin.Log.LogInfo($"MF WARN {name}{(detail != "" ? " (" + detail + ")" : "")}");
            Tally();
        }

        class Runner : MonoBehaviour
        {
            bool started;
            static PlayerControllerB Me => StartOfRound.Instance.localPlayerController;

            void Update()
            {
                var sor = StartOfRound.Instance;
                if (started || sor == null || sor.localPlayerController == null || !sor.shipHasLanded || RoundManager.Instance == null || !RoundManager.Instance.dungeonCompletedGenerating) return;
                started = true; guard = true;
                StartCoroutine(Has("--mb-lan-join") ? Joiner() : Moon(Has("--mb-lan-host")));
            }

            IEnumerator Picture(string name)
            {
                yield return new WaitForEndOfFrame();
                var path = Path.Combine(Paths.BepInExRootPath, $"mf-{++pictures}-{name}.png");
                ScreenCapture.CaptureScreenshot(path);
                Fact("picture = " + Path.GetFileName(path));
                yield return new WaitForSeconds(0.3f);
            }

            static IEnumerator Until(Func<bool> f, float secs) { for (float end = Time.time + secs; Time.time < end && !f();) yield return null; }

            /// <summary>How the last <see cref="Spawn"/> brought its monster out: "a vent" or why not.</summary>
            static string spawnedHow = "";

            /// <summary>Spawns a monster <paramref name="ahead"/> m in front of the player. With Extermination Crew it comes out of
            /// one of the moon's vents, the way the game spawns a monster inside (RoundManager.SpawnEnemyFromVent: since 0.4.44 EC
            /// counts only vent spawns), and is moved to that spot before its first frame, so it starts there like a direct spawn.
            /// The monster is put on the moon's inside list for that one call only.</summary>
            static MonsterAI Spawn(MonsterType t, float ahead)
            {
                var at = Me.transform.position + Me.transform.forward * ahead;
                if (UnityEngine.AI.NavMesh.SamplePosition(at, out var hit, 6f, UnityEngine.AI.NavMesh.AllAreas)) at = hit.position;
                var rm = RoundManager.Instance;
                spawnedHow = "spawned directly";
                if (Hooks.HunterPresent && rm.IsServer)
                {
                    MonsterAI viaVent = null;
                    try { viaVent = FromVent(rm, t, at); } catch (Exception x) { spawnedHow = $"a vent spawn failed ({x.GetType().Name}: {x.Message}), spawned directly"; }
                    if (viaVent != null) return viaVent;
                }
                var r = rm.SpawnEnemyGameObject(at, 0f, -1, t.EnemyType);
                return r.TryGet(out var no) ? no.GetComponent<MonsterAI>() : null;
            }

            static MonsterAI FromVent(RoundManager rm, MonsterType t, Vector3 at)
            {
                var vent = rm.allEnemyVents?.FirstOrDefault(v => v != null && v.floorNode != null && !v.occupied);
                if (vent == null) { spawnedHow = "no free vent on this moon, spawned directly"; return null; }
                var list = rm.currentLevel.Enemies;
                var entry = new SpawnableEnemyWithRarity(t.EnemyType, 0);
                var keepType = vent.enemyType; int keepIndex = vent.enemyTypeIndex, before = rm.SpawnedEnemies.Count;
                list.Add(entry);
                try
                {
                    vent.enemyType = t.EnemyType; vent.enemyTypeIndex = list.Count - 1;
                    rm.SpawnEnemyFromVent(vent);
                }
                finally { list.Remove(entry); vent.enemyType = keepType; vent.enemyTypeIndex = keepIndex; vent.occupied = false; }
                var m = rm.SpawnedEnemies.Skip(before).OfType<MonsterAI>().FirstOrDefault(e => e != null && e.enemyType == t.EnemyType);
                if (m == null) { spawnedHow = "the vent spawned nothing, spawned directly"; return null; }
                var agent = m.GetComponent<UnityEngine.AI.NavMeshAgent>();
                if (agent != null && agent.enabled && agent.isOnNavMesh) agent.Warp(at);
                m.transform.position = at;
                m.serverPosition = at;
                spawnedHow = "a vent";
                return m;
            }

            /// <summary>Extermination Crew's count, judged by its own settings: a monster that didn't come out of a vent doesn't
            /// count when its Counting/VentSpawnsOnly is on, so that check is skipped then, not failed. Anything EC can't answer
            /// (an older or newer version) is a skip too: EC never fails the run.</summary>
            static void CheckEcCounts(EnemyAI e, string name)
            {
                if (!Hooks.HunterPresent) { Fact($"Extermination Crew isn't installed: \"{name}\" skipped"); return; }
                bool counts; bool? fromVent = null; object ventOnly = null;
                try { counts = Hooks.HunterCounts(e); fromVent = Hooks.HunterFromVent(e); ventOnly = Hooks.HunterSetting("Counting", "VentSpawnsOnly"); }
                catch (Exception x) { Skip(name, $"Extermination Crew {Hooks.HunterVersion} couldn't be asked: {x.GetType().Name} {x.Message}"); return; }
                string d = $"EC {Hooks.HunterVersion}, it came out of {spawnedHow}, from a vent (EC): {(fromVent.HasValue ? fromVent.Value.ToString() : "unknown")}, VentSpawnsOnly {ventOnly ?? "none"}";
                if (counts) Check(true, name, d);
                else if (ventOnly is bool vo && vo && fromVent != true) Skip(name, "EC counts only monsters from a vent, and this one isn't; " + d);
                else Check(false, name, d);
            }

            /// <summary>Whether Extermination Crew should leave a body for this monster, by its own settings now (Bodies/KillsLeaveBodies,
            /// Bodies/NoBody); null when it can't be read (then a body is expected, as before).</summary>
            static bool ExpectBody(string monster, out string why)
            {
                var on = Hooks.HunterSetting("Bodies", "KillsLeaveBodies");
                var none = Hooks.HunterSetting("Bodies", "NoBody") as string;
                if (on is bool b && !b) { why = "EC's KillsLeaveBodies is off: no body expected"; return false; }
                if (none != null && none.Split(',').Any(n => n.Trim().Length > 0 && MonsterType.Norm(n.Trim()) == MonsterType.Norm(monster))) { why = "it's on EC's NoBody list: no body expected"; return false; }
                why = on == null ? "EC's KillsLeaveBodies not found: a body expected" : "EC's KillsLeaveBodies is on";
                return true;
            }

            static void GoInside(int skip)
            {
                var entrance = RoundManager.FindMainEntrancePosition(true, false);
                var node = RoundManager.Instance.insideAINodes.Where(n => n != null).OrderBy(n => Vector3.Distance(n.transform.position, entrance)).Skip(skip).FirstOrDefault();
                if (node == null) { Fact("no inside node to stand on"); return; }
                Me.TeleportPlayer(node.transform.position); Me.isInsideFactory = true;
            }

            /// <summary>Outside, on the open outside node nearest the main entrance (nothing solid within a few metres above
            /// it), for monsters that fly outside.</summary>
            static void GoOutside()
            {
                var entrance = RoundManager.FindMainEntrancePosition(true, true);
                var mask = StartOfRound.Instance.collidersAndRoomMaskAndDefault;
                var node = RoundManager.Instance.outsideAINodes.Where(n => n != null)
                    .OrderBy(n => Physics.CheckSphere(n.transform.position + Vector3.up * 4f, 3.5f, mask, QueryTriggerInteraction.Ignore) ? 1 : 0)
                    .ThenBy(n => Vector3.Distance(n.transform.position, entrance)).FirstOrDefault();
                if (node == null) { Fact("no outside node to stand on"); return; }
                Me.TeleportPlayer(node.transform.position); Me.isInsideFactory = false;
            }

            /// <summary>Somewhere open about <paramref name="dist"/> m from the player, in sight, with room for a flier
            /// <paramref name="room"/> m across hanging <paramref name="up"/> m over the ground there; the player faces it.</summary>
            static Vector3? OpenAir(float dist, float up, float room)
            {
                var mask = StartOfRound.Instance.collidersAndRoomMaskAndDefault;
                var eye = Me.gameplayCamera.transform.position;
                foreach (var d in new[] { dist, dist * 0.75f, dist * 1.3f })
                    for (int i = 0; i < 16; i++)
                    {
                        var want = Me.transform.position + Quaternion.Euler(0f, i * 22.5f, 0f) * Me.transform.forward * d;
                        if (!UnityEngine.AI.NavMesh.SamplePosition(want, out var nh, 2f, UnityEngine.AI.NavMesh.AllAreas)) continue;
                        var at = nh.position + Vector3.up * up;
                        if (Physics.CheckSphere(at, room * 0.5f, mask, QueryTriggerInteraction.Ignore)) continue;
                        if (Physics.Linecast(eye, at, mask, QueryTriggerInteraction.Ignore)) continue;
                        Face(at);
                        return at;
                    }
                return null;
            }

            /// <summary>Looks at the middle of a monster's model, wherever it ended up (a dead model can lie well off its spot).</summary>
            static IEnumerator LookAtModel(EnemyAI e)
            {
                var c = Api.ModelCenter(e);
                var floor = e.transform.position.y;
                yield return LookFrom(new Vector3(c.x, floor, c.z), Mathf.Max(0.1f, c.y - floor));
            }

            /// <summary>Stands about <paramref name="dist"/> m from a spot (closer if nothing is open that far), on the side
            /// it's open towards, with the helmet light on, and looks at it.</summary>
            static IEnumerator LookFrom(Vector3 spot, float up, float dist = 3f, Vector3 broad = default)
            {
                Vector3 best = spot + Vector3.back * dist; float bestScore = -1f;
                foreach (var d in new[] { dist, dist * 0.75f, dist * 0.5f })
                {
                    for (int i = 0; i < 12; i++)
                    {
                        var want = spot + Quaternion.Euler(0f, i * 30f, 0f) * Vector3.forward * d;
                        if (!UnityEngine.AI.NavMesh.SamplePosition(want, out var nh, 1f, UnityEngine.AI.NavMesh.AllAreas)) continue;
                        if (Physics.Linecast(nh.position + Vector3.up * 1.6f, spot + Vector3.up * up, StartOfRound.Instance.collidersAndRoomMaskAndDefault)) continue;
                        float score = Vector3.Distance(nh.position, spot);
                        // a flat model (a T-pose, spread wings, a thin long body) seen edge-on is a sliver (render run 13: the
                        // titans, the hell demon, the empire dragon): from the side it shows most of itself, where there's room
                        if (broad != default)
                        {
                            var dir = nh.position - spot; dir.y = 0f;
                            if (dir.sqrMagnitude > 1e-4f) { dir.Normalize(); score *= 0.25f + Mathf.Abs(dir.z) * broad.x + Mathf.Abs(dir.x) * broad.z; }
                        }
                        if (score > bestScore) { bestScore = score; best = nh.position; }
                    }
                    if (bestScore > 0f) break;
                }
                Me.TeleportPlayer(best);
                Lamp();
                yield return new WaitForSeconds(0.4f);
                Face(spot + Vector3.up * up);
                yield return new WaitForSeconds(0.2f);
            }

            static GameObject lamp;
            /// <summary>A copy of the helmet light on the camera, for pictures (switching the real one on without a
            /// flashlight makes the game's LateUpdate throw every frame).</summary>
            static void Lamp()
            {
                if (lamp != null || Me.helmetLight == null) return;
                lamp = Object.Instantiate(Me.helmetLight.gameObject, Me.gameplayCamera.transform, false);
                lamp.name = "MF test lamp";
                lamp.transform.localPosition = Vector3.zero; lamp.transform.localRotation = Quaternion.identity;
                lamp.SetActive(true); lamp.GetComponent<Light>().enabled = true;
            }

            static void Face(Vector3 at)
            {
                var to = at - Me.gameplayCamera.transform.position;
                if (new Vector2(to.x, to.z).sqrMagnitude > 0.0001f) Me.transform.rotation = Quaternion.LookRotation(new Vector3(to.x, 0f, to.z));
                float pitch = Mathf.Clamp(Mathf.Atan2(-to.y, new Vector2(to.x, to.z).magnitude) * Mathf.Rad2Deg, -80f, 80f);
                // the game sets the camera's pitch from cameraUp every frame (PlayerControllerB.CalculateNormalLookingInput),
                // so a pitch set on the camera alone was gone by the picture: every shot was level (render run 8)
                Me.cameraUp = pitch;
                Me.gameplayCamera.transform.localRotation = Quaternion.Euler(pitch, 0f, 0f);
            }

            /// <summary>Where a model is really drawn, in world space: every skinned vertex as its bones pose it now (BakeMesh)
            /// and every plain mesh's vertices (zero size if none). <paramref name="parts"/> gets each renderer's own box and,
            /// for a skinned one, the size of its bind-pose mesh. <paramref name="triVerts"/> and <paramref name="tris"/> get every
            /// vertex in world space and the triangles between them (indices into triVerts), where the mesh's triangles can be read.</summary>
            static Bounds Drawn(Transform model, List<(Renderer r, Bounds baked, float bind)> parts = null, List<Vector3> points = null, List<Vector3> triVerts = null, List<int> tris = null)
            {
                bool any = false; var all = new Bounds();
                foreach (var r in model.GetComponentsInChildren<Renderer>())
                {
                    if (!r.enabled) continue;
                    Vector3[] v = null; int[] tri = null; float bind = 0f; var to = r.transform.localToWorldMatrix;
                    if (r is SkinnedMeshRenderer sk && sk.sharedMesh != null)
                    {
                        var baked = new Mesh();
                        try { sk.BakeMesh(baked, true); v = baked.vertices; if (tris != null) tri = baked.triangles; } catch (Exception x) { Fact($"baking {r.name}: {x.Message}"); }
                        Object.Destroy(baked);
                        bind = to.MultiplyVector(sk.sharedMesh.bounds.size).magnitude;
                    }
                    else if (!(r is SkinnedMeshRenderer))
                    {
                        var mesh = r.GetComponent<MeshFilter>()?.sharedMesh;
                        if (mesh != null && mesh.isReadable) { v = mesh.vertices; if (tris != null) tri = mesh.triangles; }
                    }
                    if (v == null || v.Length == 0) continue;
                    var b = new Bounds(to.MultiplyPoint3x4(v[0]), Vector3.zero);
                    for (int i = 1; i < v.Length; i++) b.Encapsulate(to.MultiplyPoint3x4(v[i]));
                    if (points != null) { int step = Math.Max(1, v.Length / 8000); for (int i = 0; i < v.Length; i += step) points.Add(to.MultiplyPoint3x4(v[i])); }
                    if (tris != null && triVerts != null && tri != null && tri.Length >= 3)
                    {
                        int at = triVerts.Count;
                        for (int i = 0; i < v.Length; i++) triVerts.Add(to.MultiplyPoint3x4(v[i]));
                        for (int i = 0; i < tri.Length; i++) tris.Add(at + tri[i]);
                    }
                    parts?.Add((r, b, bind));
                    if (!any) { all = b; any = true; } else all.Encapsulate(b);
                }
                return all;
            }

            /// <summary>The checks run 8 lacked (270 of 271 passed while most models weren't drawn): the baked vertices make a
            /// solid shape on the monster's spot, and Unity's own box for each skinned part (worked out from the bone matrices
            /// it skins with on the graphics card) agrees with the baked vertices, with no part squashed to a point.</summary>
            static void CheckDrawn(MonsterType t, EnemyAI x, Transform xm)
            {
                var parts = new List<(Renderer r, Bounds baked, float bind)>();
                var b = Drawn(xm, parts);
                float big = Mathf.Max(b.size.x, Mathf.Max(b.size.y, b.size.z));
                Check(!float.IsNaN(big) && big >= 0.3f && big <= 8f && b.size.y >= 0.1f, $"{t.Name}: its drawn mesh is a solid, sensible size", $"baked vertices span {b.size}");
                var off = b.center - x.transform.position; float side = new Vector2(off.x, off.z).magnitude, bottom = b.min.y - x.transform.position.y;
                // a flier pitches (up to 60 degrees) and banks (up to 35) about its spot, which is the bottom of its model at rest:
                // its ends can then hang half its length times sin 60 below the spot and its side swing out (the Goss Eel,
                // about 6 m long, 2.08 m below). A walker keeps the old limits
                bool flies = t.Spec.Flies;
                float len = Mathf.Max(t.Size.x, t.Size.z), tilt = flies ? 0.5f * len * 0.87f : 0f, sway = flies ? 0.5f * Mathf.Max(len, t.Size.y) * 0.58f : 0f;
                var vr = x.transform.Find("Visual")?.localEulerAngles ?? Vector3.zero;
                Check(side <= Mathf.Max(1f, 0.75f * Mathf.Max(b.size.x, b.size.z)) + sway && bottom > -0.6f - tilt && bottom < 1.5f + tilt, $"{t.Name}: its drawn mesh stands on the monster's spot",
                    $"centre {side:0.00} m to the side, bottom {bottom:0.00} m above its feet" + (flies ? $"; a flier, pitched {Mathf.DeltaAngle(0f, vr.x):0} and banked {Mathf.DeltaAngle(0f, vr.z):0} degrees, allowed {tilt:0.00} m more each way and {sway:0.00} m more to the side" : ""));
                CheckHitbox(t, x, xm);
                var bad = new List<string>(); int skinned = 0;
                foreach (var (r, baked, bind) in parts)
                {
                    if (!(r is SkinnedMeshRenderer)) continue;
                    skinned++;
                    var u = r.bounds;
                    float s = Mathf.Max(baked.size.magnitude, 0.05f), d = Vector3.Distance(u.center, baked.center);
                    float ratio = (u.size.magnitude + 0.01f) / (baked.size.magnitude + 0.01f);
                    if (d > 0.25f * s + 0.05f || ratio > 2.5f || ratio < 0.4f) bad.Add($"{r.name}: Unity's box {u.center} size {u.size}, baked {baked.center} size {baked.size}");
                    else if (bind > 0.05f && baked.size.magnitude < 0.2f * bind) bad.Add($"{r.name}: squashed to {baked.size.magnitude:0.000} m (bind pose {bind:0.00} m)");
                }
                Check(bad.Count == 0, $"{t.Name}: every skinned part is drawn where its bones say, none squashed", bad.Count == 0 ? $"{skinned} skinned parts" : string.Join("; ", bad.Take(3)) + (bad.Count > 3 ? $" (+{bad.Count - 3} more)" : ""));
                // each skinned part's drawn shape against its own mesh (its proportions, sorted, so a turn doesn't matter): in its
                // bind pose a part should keep its mesh's shape (render run 16: the ditch dog's body, 0.9 m tall in its file,
                // was drawn flat under its membranes)
                var reshaped = new List<string>(); var shapes = new List<string>();
                foreach (var (r, baked, bind) in parts)
                {
                    if (!(r is SkinnedMeshRenderer sk) || sk.sharedMesh == null) continue;
                    var ms = Vector3.Scale(sk.sharedMesh.bounds.size, sk.transform.lossyScale);
                    float[] Sorted(Vector3 v) { var a = new[] { Mathf.Abs(v.x), Mathf.Abs(v.y), Mathf.Abs(v.z) }; System.Array.Sort(a); return a; }
                    var sb = Sorted(baked.size); var sm = Sorted(ms);
                    if (sb[2] < 0.05f || sm[2] < 1e-5f) continue;
                    float worst = 0f;
                    for (int k = 0; k < 2; k++) worst = Mathf.Max(worst, Mathf.Abs(sb[k] / sb[2] - sm[k] / sm[2]));
                    string d = $"{r.name} drawn {baked.size.x:0.00} x {baked.size.y:0.00} x {baked.size.z:0.00}, its mesh {ms.x:0.00} x {ms.y:0.00} x {ms.z:0.00}";
                    shapes.Add(d);
                    if (worst > 0.25f) reshaped.Add(d);
                }
                if (shapes.Count > 0) Fact($"{t.Name}: part shapes: " + string.Join("; ", shapes.Take(8)));
                if (reshaped.Count > 0) Warn($"{t.Name}: every skinned part keeps its own mesh's proportions", string.Join("; ", reshaped.Take(4)));
                else Check(true, $"{t.Name}: every skinned part keeps its own mesh's proportions", $"{shapes.Count} parts");

                // no part strays from the bones it hangs on (render run 9: the lurker's 929-unit Object_15 under bones spanning
                // 3 units). Measured against the skeleton (the bones that move vertices), not against the part with most vertices:
                // that rule switched off the lurker's real body in run 10 and failed the Goss whale, the priest and the titan
                var wbones = new Dictionary<SkinnedMeshRenderer, List<Transform>>();
                foreach (var (r, _, _) in parts)
                    if (r is SkinnedMeshRenderer sk2 && sk2.sharedMesh != null && sk2.sharedMesh.isReadable)
                    {
                        var bs = sk2.bones; var own = new HashSet<Transform>();
                        foreach (var w in sk2.sharedMesh.boneWeights) { if (w.weight0 > 0f && w.boneIndex0 < bs.Length && bs[w.boneIndex0] != null) own.Add(bs[w.boneIndex0]); if (w.weight1 > 0f && w.boneIndex1 < bs.Length && bs[w.boneIndex1] != null) own.Add(bs[w.boneIndex1]); }
                        wbones[sk2] = own.ToList();
                    }
                var allBones = wbones.Values.SelectMany(l => l).Distinct().ToList();
                if (allBones.Count >= 2)
                {
                    var sb = new Bounds(allBones[0].position, Vector3.zero); foreach (var bt in allBones) sb.Encapsulate(bt.position);
                    float skel = Mathf.Max(sb.size.magnitude, 0.01f);
                    var strays = new List<string>();
                    foreach (var (r, baked, _) in parts)
                    {
                        if (!(r is SkinnedMeshRenderer sk3) || !wbones.TryGetValue(sk3, out var own) || own.Count == 0) continue;
                        var anchor = Vector3.zero; foreach (var bt in own) anchor += bt.position; anchor /= own.Count;
                        float away = (baked.center - anchor).magnitude, size = baked.size.magnitude;
                        if (size > 4f * skel || away > 2f * skel) strays.Add($"{r.name} {size:0.00} m, {away:0.00} m from its bones");
                    }
                    Check(strays.Count == 0, $"{t.Name}: no part strays from the bones it hangs on", strays.Count == 0 ? $"skeleton {skel:0.00} m, {wbones.Count} skinned parts" : string.Join("; ", strays.Take(3)));
                }
                // which way the faces are wound against their normals (a part wound inside out shows its far side only, dark
                // and see-through, unless its material is double-sided)
                var wound = new List<string>();
                foreach (var (r, _, _) in parts)
                {
                    if (!(r is SkinnedMeshRenderer sk4) || sk4.sharedMesh == null) continue;
                    var bm = new Mesh();
                    try
                    {
                        sk4.BakeMesh(bm, true);
                        var v = bm.vertices; var nrm = bm.normals; var tri = bm.triangles;
                        if (nrm.Length != v.Length || tri.Length == 0) continue;
                        int agree = 0, n = 0;
                        for (int k = 0; k + 2 < tri.Length; k += 3 * Math.Max(1, tri.Length / 6000))
                        {
                            var fn = Vector3.Cross(v[tri[k + 1]] - v[tri[k]], v[tri[k + 2]] - v[tri[k]]);
                            if (fn.sqrMagnitude < 1e-14f) continue;
                            n++; if (Vector3.Dot(fn, nrm[tri[k]] + nrm[tri[k + 1]] + nrm[tri[k + 2]]) > 0f) agree++;
                        }
                        if (n > 0) wound.Add($"{r.name} {agree * 100 / n}%");
                    }
                    catch (Exception ex) { wound.Add($"{r.name}: {ex.Message}"); }
                    finally { Object.Destroy(bm); }
                }
                if (wound.Count > 0) Fact($"{t.Name}: faces wound the way their normals point: " + string.Join(", ", wound) + $"; double-sided materials {t.Spec.DoubleSided}");
                // each skinned part's root bone against the part itself: the models missing from render run 12's pictures are the
                // ones whose source file turns its armature node away from its mesh node
                var roots = new List<string>();
                foreach (var sk in xm.GetComponentsInChildren<SkinnedMeshRenderer>())
                {
                    if (!sk.enabled || sk.sharedMesh == null) continue;
                    var rb = sk.rootBone;
                    if (rb == null) { roots.Add($"{sk.name}: none"); continue; }
                    roots.Add($"{sk.name}: {rb.name} ({Quaternion.Angle(sk.transform.rotation, rb.rotation):0} degrees turned, {Vector3.Distance(sk.transform.position, rb.position):0.00} m away, {(sk.bones.Contains(rb) ? "a bone" : "not a bone")})");
                }
                if (roots.Count > 0) Fact($"{t.Name}: root bones: " + string.Join(", ", roots.Take(8)));
            }

            /// <summary>The hitbox (the Collision box the game's hits and touches use) and the scan box against the drawn mesh with
            /// the model at rest (no pitch, bank, lean or bob): the framework sizes both from the model when it builds the prefab,
            /// so they should line up there; an offset at rest is a prefab fault, an offset only in flight is its pose.</summary>
            static void CheckHitbox(MonsterType t, EnemyAI x, Transform xm)
            {
                var vis = x.transform.Find("Visual"); var box = x.transform.Find("Collision")?.GetComponent<BoxCollider>();
                if (vis == null || box == null) { Fact($"{t.Name}: no Visual or Collision box to compare"); return; }
                var keepP = vis.localPosition; var keepR = vis.localRotation; var keepS = vis.localScale;
                Bounds rest;
                try { vis.localPosition = Vector3.zero; vis.localRotation = Quaternion.identity; vis.localScale = Vector3.one; rest = Drawn(xm); }
                finally { vis.localPosition = keepP; vis.localRotation = keepR; vis.localScale = keepS; }
                if (rest.size == Vector3.zero) { Fact($"{t.Name}: nothing drawn to compare its hitbox with"); return; }
                var hc = x.transform.TransformPoint(box.center); var hs = Vector3.Scale(box.size, x.transform.lossyScale);
                var rc = x.transform.InverseTransformPoint(rest.center) - box.center;
                float apart = Vector3.Distance(hc, rest.center), allow = 0.25f * rest.size.magnitude + 0.3f;
                var scan = x.transform.Find("ScanNode");
                float scanIn = scan != null ? scan.position.y - rest.min.y : float.NaN;
                bool ok = apart <= allow && hs.y >= 0.5f * rest.size.y && hs.y <= 2f * rest.size.y + 0.1f;
                Check(ok, $"{t.Name}: its hitbox lines up with its drawn mesh at rest",
                    $"hitbox centre {apart:0.00} m from the mesh's (allowed {allow:0.00}; off by {rc.x:0.00}, {rc.y:0.00}, {rc.z:0.00} in its own space), hitbox {hs.x:0.00} x {hs.y:0.00} x {hs.z:0.00}, mesh at rest {rest.size.x:0.00} x {rest.size.y:0.00} x {rest.size.z:0.00}, scan point {scanIn:0.00} m above its bottom");
                if (t.Spec.Flies)
                {
                    var now = Drawn(xm);
                    Fact($"{t.Name}: in its flying pose the drawn mesh's centre is {Vector3.Distance(hc, now.center):0.00} m from the hitbox's (the hitbox doesn't pitch or bank with the model)");
                }
            }

            /// <summary>What the graphics card really draws, read back from each skinned part's GPU vertex buffer
            /// (SkinnedMeshRenderer.GetVertexBuffer) and compared with BakeMesh, which every other check measures with. The
            /// buffer's space (root bone or renderer) isn't relied on: distances between pairs of vertices are compared, which no
            /// move or turn changes, so a part skinned differently (torn, squashed, pulled to its root bone) fails.</summary>
            static IEnumerator CheckGpu(MonsterType t, Transform xm)
            {
                var skins = xm.GetComponentsInChildren<SkinnedMeshRenderer>().Where(s => s.enabled && s.sharedMesh != null).ToList();
                if (skins.Count == 0) yield break;
                foreach (var sk in skins) sk.vertexBufferTarget |= GraphicsBuffer.Target.Raw;
                // first with the game's own skin quality (two bones a vertex), as evidence of what the framework's
                // four-bone setting changes; then as the framework leaves it
                var kept = skins.Select(sk => sk.quality).ToList();
                foreach (var sk in skins) sk.quality = SkinQuality.Auto;
                for (int i = 0; i < 3; i++) yield return new WaitForEndOfFrame();
                var bad0 = new List<string>(); var facts0 = new List<string>();
                int read0 = ReadBack(skins, bad0, facts0);
                Fact($"{t.Name} GPU read-back with the game's own skin quality ({QualitySettings.skinWeights}): {read0} parts read, {bad0.Count} drawn differently from the bake" + (bad0.Count > 0 ? ": " + string.Join("; ", bad0.Take(4)) : ""));
                for (int i = 0; i < skins.Count; i++) skins[i].quality = kept[i];
                for (int i = 0; i < 3; i++) yield return new WaitForEndOfFrame();
                var bad = new List<string>(); var facts = new List<string>();
                int read = ReadBack(skins, bad, facts);
                if (facts.Count > 0) Fact($"{t.Name} GPU read-back: " + string.Join("; ", facts));
                if (read == 0) { Check(false, $"{t.Name}: the graphics card draws the skinned parts as baked", "no GPU vertex buffer could be read"); yield break; }
                Check(bad.Count == 0, $"{t.Name}: the graphics card draws the skinned parts as baked", bad.Count == 0 ? $"{read} parts read back (quality {string.Join(",", kept.Distinct())})" : string.Join("; ", bad.Take(3)) + (bad.Count > 3 ? $" (+{bad.Count - 3} more)" : ""));
            }

            /// <summary>Reads each part's GPU vertex buffer and compares it with BakeMesh; returns how many could be read.</summary>
            static int ReadBack(List<SkinnedMeshRenderer> skins, List<string> bad, List<string> facts)
            {
                int read = 0;
                foreach (var sk in skins)
                {
                    int n = sk.sharedMesh.vertexCount;
                    Vector3[] gpu = null, bake = null;
                    try
                    {
                        using (var buf = sk.GetVertexBuffer())
                        {
                            if (buf == null) { facts.Add($"{sk.name}: no GPU buffer"); continue; }
                            long bytes = (long)buf.count * buf.stride;
                            int per = (int)(bytes / Math.Max(1, n));
                            if (n == 0 || per < 12 || per % 4 != 0) { facts.Add($"{sk.name}: buffer {buf.count} x {buf.stride} bytes for {n} vertices"); continue; }
                            var f = new float[bytes / 4];
                            buf.GetData(f);
                            gpu = new Vector3[n];
                            for (int i = 0; i < n; i++) { int o = i * per / 4; gpu[i] = new Vector3(f[o], f[o + 1], f[o + 2]); }
                        }
                        var baked = new Mesh();
                        sk.BakeMesh(baked, true);
                        bake = baked.vertices;
                        Object.Destroy(baked);
                    }
                    catch (Exception x) { facts.Add($"{sk.name}: {x.GetType().Name} {x.Message}"); continue; }
                    if (bake == null || bake.Length != n) { facts.Add($"{sk.name}: baked {bake?.Length ?? 0} of {n} vertices"); continue; }
                    read++;
                    // the bake is in the renderer's space; make both world-sized (the buffer is in the root bone's or the
                    // renderer's space, both at scale 1 after the rig rebuild)
                    var to = sk.transform.localToWorldMatrix;
                    for (int i = 0; i < n; i++) bake[i] = to.MultiplyVector(bake[i]);
                    var bb = new Bounds(bake[0], Vector3.zero); foreach (var v in bake) bb.Encapsulate(v);
                    var gb = new Bounds(gpu[0], Vector3.zero); foreach (var v in gpu) gb.Encapsulate(v);
                    float size = Mathf.Max(bb.size.magnitude, 0.01f);
                    int pairs = Math.Min(3000, n * 2), off = 0, nan = 0;
                    for (int k = 0; k < pairs; k++)
                    {
                        int i = (int)((k * 7919L) % n), j = (int)((k * 104729L + 31) % n);
                        if (float.IsNaN(gpu[i].x) || float.IsNaN(gpu[j].x)) { nan++; continue; }
                        float dg = (gpu[i] - gpu[j]).magnitude, db = (bake[i] - bake[j]).magnitude;
                        if (Mathf.Abs(dg - db) > 0.1f * db + 0.03f * size) off++;
                    }
                    float frac = (off + nan) / (float)Math.Max(1, pairs);
                    string d = $"{sk.name}: {frac:P0} of vertex pairs differ, GPU spans {gb.size.magnitude:0.00} m, bake {bb.size.magnitude:0.00} m";
                    if (frac > 0.05f) bad.Add(d); else facts.Add(d);
                }
                return read;
            }

            /// <summary>Is the camera aimed at the drawn mesh: its centre near the middle of the screen, most of its box in
            /// view, and no wall in between.</summary>
            static void CheckAim(string who, Bounds b, bool asCheck)
            {
                var cam = Me.gameplayCamera;
                var vp = cam.WorldToViewportPoint(b.center);
                int inView = 0;
                for (int i = 0; i < 8; i++)
                {
                    var p = cam.WorldToViewportPoint(b.center + Vector3.Scale(b.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1)));
                    if (p.z > 0f && p.x >= 0f && p.x <= 1f && p.y >= 0f && p.y <= 1f) inView++;
                }
                // render run 20: six clear views (a flat or low model, its centre at the floor) read "a wall in the way",
                // because the line hit the monster's own colliders or the floor under it. Only something between the camera
                // and the box counts: a hit before the line enters the box
                var from = cam.transform.position; var to = b.center - from;
                float enter = b.IntersectRay(new Ray(from, to.normalized), out float e) ? Mathf.Max(0f, e) : to.magnitude;
                bool blocked = enter > 0.05f && Physics.Raycast(from, to.normalized, enter - 0.05f, StartOfRound.Instance.collidersAndRoomMaskAndDefault, QueryTriggerInteraction.Ignore);
                bool ok = vp.z > 0.3f && Mathf.Abs(vp.x - 0.5f) < 0.2f && Mathf.Abs(vp.y - 0.5f) < 0.2f && inView >= 4 && !blocked;
                string d = $"centre at ({vp.x:0.00}, {vp.y:0.00}) of the screen, {vp.z:0.0} m away, {inView}/8 corners in view{(blocked ? ", a wall in the way" : "")}";
                if (asCheck) Check(ok, $"{who}: the picture is aimed at its drawn mesh", d); else Fact($"{who} picture aim: {d}");
            }

            /// <summary>Switches off the renderers of every other monster and of loose items near the shot (earlier test
            /// monsters and their bodies pile up on the same spot: one hid the spotmini in run 8). Returns them, to switch back.</summary>
            static List<Renderer> HideOthers(GameObject keep, Vector3 near)
            {
                var hidden = new List<Renderer>();
                void Off(Component c) { foreach (var r in c.GetComponentsInChildren<Renderer>()) if (r.enabled) { r.enabled = false; hidden.Add(r); } }
                foreach (var e in Object.FindObjectsOfType<EnemyAI>()) if (e != null && e.gameObject != keep) Off(e);
                foreach (var g in Object.FindObjectsOfType<GrabbableObject>())
                    if (g != null && g.gameObject != keep && !g.isHeld && Vector3.Distance(g.transform.position, near) < 12f) Off(g);
                return hidden;
            }

            /// <summary>A picture of one thing alone: others hidden, the camera far enough back for its drawn box to fit and
            /// aimed at that box's centre (not the monster's spot), then the aim checked.</summary>
            /// <summary>Places to take a portrait from, best first: on the navmesh in the same room (the walk there is little
            /// longer than the straight line), the camera not inside anything, a clear line to the box's centre and to at
            /// least six of its eight corners, the model's broad side towards the camera, and as near the distance that frames
            /// the box as there's room for (render run 14: portraits from other rooms, through walls and pipes).</summary>
            static List<Vector3> Views(Bounds b, float floor, float dist, bool strict = true)
            {
                var mask = StartOfRound.Instance.collidersAndRoomMaskAndDefault;
                var spot = new Vector3(b.center.x, floor, b.center.z);
                float eye = Me.gameplayCamera.transform.position.y - Me.transform.position.y;
                if (eye < 0.5f || eye > 2.5f) eye = 1.6f;
                float sx = b.size.x, sz = b.size.z, sm = Mathf.Max(1e-3f, Mathf.Max(sx, sz));
                var found = new List<(Vector3 at, float score)>();
                UnityEngine.AI.NavMesh.SamplePosition(spot, out var home, 3f, UnityEngine.AI.NavMesh.AllAreas);
                var path = new UnityEngine.AI.NavMeshPath();
                foreach (var d in new[] { dist, dist * 1.2f, dist * 0.8f, dist * 0.6f })
                    for (int i = 0; i < 16; i++)
                    {
                        var want = spot + Quaternion.Euler(0f, i * 22.5f, 0f) * Vector3.forward * d;
                        if (!UnityEngine.AI.NavMesh.SamplePosition(want, out var nh, 0.8f, UnityEngine.AI.NavMesh.AllAreas)) continue;
                        var at = nh.position; var cam = at + Vector3.up * eye;
                        if (Physics.CheckSphere(cam, 0.25f, mask, QueryTriggerInteraction.Ignore)) continue;
                        if (strict && home.hit)
                        {
                            if (!UnityEngine.AI.NavMesh.CalculatePath(at, home.position, UnityEngine.AI.NavMesh.AllAreas, path) || path.status != UnityEngine.AI.NavMeshPathStatus.PathComplete) continue;
                            float walk = 0f; for (int k = 1; k < path.corners.Length; k++) walk += Vector3.Distance(path.corners[k - 1], path.corners[k]);
                            if (walk > 1.4f * Vector3.Distance(at, home.position) + 1f) continue;
                        }
                        if (Physics.Linecast(cam, b.center, mask, QueryTriggerInteraction.Ignore)) continue;
                        int clear = 0;
                        for (int c = 0; c < 8; c++)
                        {
                            var corner = b.center + 0.85f * Vector3.Scale(b.extents, new Vector3((c & 1) == 0 ? -1 : 1, (c & 2) == 0 ? -1 : 1, (c & 4) == 0 ? -1 : 1));
                            if (!Physics.Linecast(cam, corner, mask, QueryTriggerInteraction.Ignore)) clear++;
                        }
                        // run 18's rules (loosening them in 0.1.11 let far places behind walls in: render run 19's orb and scaffold)
                        if (clear < (strict ? 6 : 3)) continue;
                        var dir = at - spot; dir.y = 0f;
                        float broad = dir.sqrMagnitude > 1e-4f ? (Mathf.Abs(dir.normalized.z) * sx + Mathf.Abs(dir.normalized.x) * sz) / sm : 0.5f;
                        float frame = Mathf.Clamp01(1f - Mathf.Abs(Vector3.Distance(at, spot) - dist) / dist);
                        found.Add((at, (0.3f + broad) * (0.3f + frame) * (clear / 8f)));
                    }
                return found.OrderByDescending(f => f.score).Select(f => f.at).ToList();
            }

            /// <summary>Is anything solid between the camera, where it really is now, and the box's centre.</summary>
            static bool WallInWay(Bounds b) => Physics.Linecast(Me.gameplayCamera.transform.position, b.center, StartOfRound.Instance.collidersAndRoomMaskAndDefault, QueryTriggerInteraction.Ignore);

            IEnumerator StandAt(Vector3 at, Vector3 look)
            {
                Me.TeleportPlayer(at);
                Lamp();
                yield return new WaitForSeconds(0.4f);
                Face(look);
                yield return new WaitForSeconds(0.2f);
            }

            IEnumerator Shot(GameObject keep, Transform model, string name, string who, bool asCheck)
            {
                var b = Drawn(model);
                if (b.size == Vector3.zero) b = new Bounds(keep.transform.position + Vector3.up * 0.5f, Vector3.one);
                var hidden = HideOthers(keep, b.center);
                // as close as frames the box from its broad side: its height in the screen's height, its width in the screen's
                // width, plus half its depth (the whole box's diagonal, at least 2.5 m, left the titans small in run 15)
                var c0 = Me.gameplayCamera;
                float vt = Mathf.Tan(Mathf.Max(10f, c0.fieldOfView * 0.5f) * Mathf.Deg2Rad), ht = vt * Mathf.Max(0.5f, c0.aspect);
                float wide = Mathf.Max(b.extents.x, b.extents.z), deep = Mathf.Min(b.extents.x, b.extents.z);
                // the camera's eye is about 1.6 m up and looks at the box's centre: the full height, with a margin, has to fit
                // above and below that line too (render run 16: the woman titan cut off at the bottom)
                // the floor is the ground the camera stands on: for a flier the ground under it, not its own height (0.1.20:
                // the Goss Eel's portrait places were looked for on a navmesh in mid-air, and none was found)
                float floor = keep.transform.position.y;
                if (keep.GetComponent<Flight>() != null) { float g = Flight.GroundBelow(new Vector3(b.center.x, b.min.y - 0.6f, b.center.z)); if (!float.IsNegativeInfinity(g) && g < floor) floor = g; }
                float eye = Mathf.Max(0f, floor + 1.6f - b.center.y);
                float dist = Mathf.Clamp(Mathf.Max((b.extents.y + eye * 0.5f) / vt, wide / ht) * 1.3f + deep, 1.8f, 8f);
                float oldDist = Mathf.Clamp(b.extents.magnitude / vt * 1.15f, 2.5f, 8f);   // 0.1.7's framing, the fallback
                // the monster is held still through the whole portrait: the places tried take seconds, and a stun of 4 s ran
                // out, so it walked off and the picture showed the empty spot (render run 16: the scaffold at 1%, the titan)
                var ai = keep.GetComponent<EnemyAI>();
                void Hold() { if (ai != null) ai.stunNormalizedTimer = Mathf.Max(ai.stunNormalizedTimer, 3f); }
                Hold();
                var views = Views(b, floor, dist);
                if (views.Count == 0)
                {
                    // nowhere meets every rule (a narrow or foggy spot, a body lying on the floor): fewer clear corners and any
                    // room will do, still judged on screen (render run 17: the lurker shot from wherever, in fog, at 7%)
                    views = Views(b, floor, dist, false);
                    if (views.Count > 0) Fact($"{who}: no place met every rule; {views.Count} with a clear line to its centre and three corners");
                }
                if (views.Count == 0)
                {
                    Fact($"{who}: no clear place in the same room to take its portrait from; from wherever there's a line to it");
                    yield return LookFrom(new Vector3(b.center.x, floor, b.center.z), Mathf.Max(0.1f, b.center.y - floor), dist);
                }
                else if (!asCheck) yield return StandAt(views[0], b.center);
                else
                {
                    // the best few places tried, each judged by how much of the model really shows on screen (pipes and
                    // railings without colliders block the view as much as walls)
                    Vector3 pick = views[0]; float best = -1f; var tried = new List<string>();
                    foreach (var at in views.Take(4))
                    {
                        Hold();
                        yield return StandAt(at, b.center);
                        if (WallInWay(b))
                        {
                            tried.Add($"a wall in the way from {Vector3.Distance(at, b.center):0.0} m");
                            continue;
                        }
                        yield return Seen(model, b, who, false);
                        // judged by how much of the screen the model covers: the share of its own box favoured edge-on views
                        // of flat models (render run 15: the hell demon a thin line, 12% of a narrow box)
                        // a place where part of it is hidden (render run 18: the titan half behind a pillar, 20% of its outline)
                        // loses to one where its outline shows whole: the screen it covers, weighted by its outline seen
                        float score = seenCover * (0.25f + Mathf.Max(0f, seenShape));
                        tried.Add($"{seenCover:P1} of the screen, {seenShape:P0} of its outline from {Vector3.Distance(at, b.center):0.0} m");
                        if (score > best) { best = score; pick = at; }
                    }
                    Fact($"{who}: portrait places tried ({views.Count} clear in the same room): " + string.Join(", ", tried));
                    Hold();
                    if (best < 0f)
                    {
                        Fact($"{who}: every place tried had a wall in the way; from wherever there's a line to it");
                        yield return LookFrom(new Vector3(b.center.x, floor, b.center.z), Mathf.Max(0.1f, b.center.y - floor), oldDist);
                        best = float.NegativeInfinity;
                    }
                    else yield return StandAt(pick, b.center);
                    var now = Drawn(model);
                    if (now.size != Vector3.zero && Vector3.Distance(now.center, b.center) > 0.3f)
                    {
                        Fact($"{who}: it moved {Vector3.Distance(now.center, b.center):0.00} m while the places were tried; aimed where it is now");
                        b = now; Face(b.center);
                        yield return new WaitForSeconds(0.2f);
                    }
                    // a sanity check on the chosen place: if the model covers much less of the screen there than it did when
                    // tried, the 0.1.7 framing (further back, from any clear side) is used
                    yield return Seen(model, b, who, false);
                    float again = seenCover * (0.25f + Mathf.Max(0f, seenShape));
                    if (best > 0f && again < 0.5f * best)
                    {
                        Fact($"{who}: from the chosen place it scores {again:0.000} (tried: {best:0.000}); back to the wider framing");
                        Hold();
                        yield return LookFrom(new Vector3(b.center.x, floor, b.center.z), Mathf.Max(0.1f, b.center.y - floor), oldDist);
                        if (WallInWay(b))
                        {
                            Fact($"{who}: the wider framing has a wall in the way; back to the chosen place");
                            yield return StandAt(pick, b.center);
                        }
                    }
                }
                Hold();
                CheckAim(who, b, asCheck);
                yield return Picture(name);
                if (asCheck) yield return Seen(model, b, who);
                foreach (var r in hidden) if (r != null) r.enabled = true;
            }

            /// <summary>Does the graphics card really draw the model where its baked vertices say: the screen with the model
            /// and without it (its renderers switched off for a frame) are compared, and the changed pixels are counted inside
            /// the box the drawn mesh projects to. Render run 12 passed every check on the CPU (baked vertices, Unity's own
            /// boxes, the read-back vertex shapes, a clear line of sight) while the titan, the woman titan, the hell demon and
            /// the empire dragon were nowhere in their pictures.</summary>
            static float seenShare, seenCover, seenShape, seenFill;
            IEnumerator Seen(Transform model, Bounds b, string who, bool report = true)
            {
                seenShare = -1f; seenCover = -1f; seenShape = -1f; seenFill = -1f;
                var cam = Me.gameplayCamera;
                var shown = model.GetComponentsInChildren<Renderer>().Where(r => r.enabled).ToList();
                Texture2D on = null, off = null;
                yield return new WaitForEndOfFrame();
                // the shape is measured here, at the end of the frame, in the pose the frame was drawn in: Motion poses the
                // model in LateUpdate, after this coroutine runs, and a stunned monster shivers (a few degrees, new every frame),
                // so a shape taken before the frame was a frame stale. Next to nothing for a compact walker; for a long, thin
                // flier the ends moved about its own thickness (the Goss Eel at 29% of its outline, a WARN).
                const int GW = 64, GH = 36;
                var cells = new bool[GW * GH];
                var pts = new List<Vector3>(); var tv = new List<Vector3>(); var tris = new List<int>();
                var now = Drawn(model, null, pts, tv, tris);
                if (now.size != Vector3.zero) b = now;
                float x0 = 1f, x1 = 0f, y0 = 1f, y1 = 0f;
                for (int i = 0; i < 8; i++)
                {
                    var p = cam.WorldToViewportPoint(b.center + Vector3.Scale(b.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1)));
                    if (p.z <= 0f) continue;
                    x0 = Mathf.Min(x0, p.x); x1 = Mathf.Max(x1, p.x); y0 = Mathf.Min(y0, p.y); y1 = Mathf.Max(y1, p.y);
                }
                x0 = Mathf.Clamp01(x0); x1 = Mathf.Clamp01(x1); y0 = Mathf.Clamp01(y0); y1 = Mathf.Clamp01(y1);
                // the model's own outline on screen, roughly: the cells of a coarse grid its drawn vertices fall in (a tall, thin
                // model fills little of its box; render run 17: the titans and the tribal bug clearly drawn at 5-8% of it)
                foreach (var q in pts)
                {
                    var vp = cam.WorldToViewportPoint(q);
                    if (vp.z <= 0f || vp.x < 0f || vp.x >= 1f || vp.y < 0f || vp.y >= 1f) continue;
                    cells[(int)(vp.y * GH) * GW + (int)(vp.x * GW)] = true;
                }
                // and exactly: its triangles projected. A coarse cell is about 30 pixels across, so a body thinner
                // than a few cells, or lying across them, half-fills each one it touches: a long, thin, curved serpent can't
                // reach the outline's 30% even when drawn perfectly, and its box is mostly empty sky.
                var tvp = new Vector3[tv.Count];
                for (int i = 0; i < tv.Count; i++) tvp[i] = cam.WorldToViewportPoint(tv[i]);
                try { on = ScreenCapture.CaptureScreenshotAsTexture(); } catch (Exception ex) { Fact($"{who}: screen capture: {ex.Message}"); }
                foreach (var r in shown) r.enabled = false;
                yield return null;
                yield return new WaitForEndOfFrame();
                try { off = ScreenCapture.CaptureScreenshotAsTexture(); } catch (Exception ex) { Fact($"{who}: screen capture: {ex.Message}"); }
                foreach (var r in shown) if (r != null) r.enabled = true;
                if (on == null || off == null || on.width != off.width || on.height != off.height)
                {
                    Fact($"{who}: the screen couldn't be compared with and without the model");
                    if (on != null) Object.Destroy(on); if (off != null) Object.Destroy(off);
                    yield break;
                }
                var a = on.GetPixels32(); var z = off.GetPixels32(); int w = on.width, h = on.height;
                // the silhouette, on the same every-other-pixel grid the screens are compared on
                int sw = (w + 1) / 2, sh = (h + 1) / 2;
                var sil = Silhouette(tvp, tris, w, h, sw, sh);
                int inBox = 0, boxPx = 0, outBox = 0, outPx = 0, inShape = 0, shapePx = 0, inSil = 0, silPx = 0; double cx = 0, cy = 0; int changed = 0;
                for (int y = 0; y < h; y += 2)
                    for (int x = 0; x < w; x += 2)
                    {
                        int k = y * w + x;
                        int d = Mathf.Max(Mathf.Abs(a[k].r - z[k].r), Mathf.Max(Mathf.Abs(a[k].g - z[k].g), Mathf.Abs(a[k].b - z[k].b)));
                        float u = (x + 0.5f) / w, v = (y + 0.5f) / h;
                        bool inside = u >= x0 && u <= x1 && v >= y0 && v <= y1;
                        bool hit = d > 16;
                        if (inside) { boxPx++; if (hit) inBox++; } else { outPx++; if (hit) outBox++; }
                        if (cells[Math.Min(GH - 1, (int)(v * GH)) * GW + Math.Min(GW - 1, (int)(u * GW))]) { shapePx++; if (hit) inShape++; }
                        if (sil != null && sil[(y / 2) * sw + x / 2]) { silPx++; if (hit) inSil++; }
                        if (hit) { changed++; cx += u; cy += v; }
                    }
                Object.Destroy(on); Object.Destroy(off);
                float fin = boxPx > 0 ? (float)inBox / boxPx : 0f, fout = outPx > 0 ? (float)outBox / outPx : 0f;
                float fshape = shapePx > 0 ? (float)inShape / shapePx : 0f;
                // too few pixels to judge (a model a few pixels big, or no readable triangles): the silhouette doesn't count
                float fsil = silPx >= 200 ? (float)inSil / silPx : -1f;
                seenShape = fshape; seenShare = fin; seenFill = fsil; seenCover = boxPx + outPx > 0 ? (float)inBox / (boxPx + outPx) : 0f;
                if (!report) yield break;
                string where = changed > 0 ? $"changed pixels centred at ({cx / changed:0.00}, {cy / changed:0.00})" : "no pixel changed";
                // render run 13: models drawn well changed 13-32% of their box; ones hard to make out 4-11%
                string name = $"{who}: the graphics card draws it where its drawn mesh is, and it can be made out (the screen with and without it)";
                // passes on any measure: 12% of its box, 30% of its own outline, or 30% of its exact silhouette (WARN from
                // 9% / 22% / 22%). The silhouette holds only the pixels its triangles cover, so a model drawn somewhere else, or
                // not at all, scores near 0 there just as on the outline; it only stops a thin shape being judged on empty cells.
                string silText = fsil >= 0f ? $"{fsil:P0} of its exact silhouette ({silPx} pixels compared)" : $"its exact silhouette not judged ({silPx} pixels, {tris.Count / 3} triangles)";
                string detail = $"{fin:P0} of the box it should fill ({x0:0.00}-{x1:0.00}, {y0:0.00}-{y1:0.00}), {fshape:P0} of its own outline and {silText} changed, {fout:P1} of the rest; {where}; passes at 12% of the box, 30% of the outline or 30% of the silhouette, WARN from 9% / 22% / 22%";
                bool pass = fin >= 0.12f || fshape >= 0.30f || fsil >= 0.30f, warn = fin >= 0.09f || fshape >= 0.22f || fsil >= 0.22f;
                if (!pass && warn) Warn(name, detail); else Check(pass, name, detail);
            }

            /// <summary>Which samples of a <paramref name="sw"/> x <paramref name="sh"/> grid (every other pixel of a
            /// <paramref name="w"/> x <paramref name="h"/> screen, at pixel centres) the triangles cover. Points are viewport
            /// points (x, y 0-1, z the distance in front); a triangle with a corner behind the camera is left out. Null when
            /// there are no triangles.</summary>
            static bool[] Silhouette(Vector3[] vp, List<int> tris, int w, int h, int sw, int sh)
            {
                if (tris.Count < 3) return null;
                var mask = new bool[sw * sh];
                for (int t = 0; t + 2 < tris.Count; t += 3)
                {
                    var p0 = vp[tris[t]]; var p1 = vp[tris[t + 1]]; var p2 = vp[tris[t + 2]];
                    if (p0.z <= 0f || p1.z <= 0f || p2.z <= 0f) continue;
                    // in sample units: sample i sits at pixel 2i, viewport (2i + 0.5) / w
                    float ax = p0.x * w * 0.5f - 0.25f, ay = p0.y * h * 0.5f - 0.25f;
                    float bx = p1.x * w * 0.5f - 0.25f, by = p1.y * h * 0.5f - 0.25f;
                    float qx = p2.x * w * 0.5f - 0.25f, qy = p2.y * h * 0.5f - 0.25f;
                    int i0 = Math.Max(0, (int)Math.Ceiling(Math.Min(ax, Math.Min(bx, qx)))), i1 = Math.Min(sw - 1, (int)Math.Floor(Math.Max(ax, Math.Max(bx, qx))));
                    int j0 = Math.Max(0, (int)Math.Ceiling(Math.Min(ay, Math.Min(by, qy)))), j1 = Math.Min(sh - 1, (int)Math.Floor(Math.Max(ay, Math.Max(by, qy))));
                    if (i0 > i1 || j0 > j1) continue;
                    float area = (bx - ax) * (qy - ay) - (by - ay) * (qx - ax);
                    if (Mathf.Abs(area) < 1e-6f) continue;
                    for (int j = j0; j <= j1; j++)
                        for (int i = i0; i <= i1; i++)
                        {
                            // both windings count: a silhouette, not a picture (back faces are drawn too: DoubleSided)
                            float e0 = (bx - ax) * (j - ay) - (by - ay) * (i - ax);
                            float e1 = (qx - bx) * (j - by) - (qy - by) * (i - bx);
                            float e2 = (ax - qx) * (j - qy) - (ay - qy) * (i - qx);
                            if ((e0 >= 0f && e1 >= 0f && e2 >= 0f) || (e0 <= 0f && e1 <= 0f && e2 <= 0f)) mask[j * sw + i] = true;
                        }
                }
                return mask;
            }

            IEnumerator Moon(bool lan)
            {
                Fact($"moon = {StartOfRound.Instance.currentLevel.PlanetName}, lan host = {lan}");
                yield return new WaitForSeconds(3f);
                // ---- registration ----
                Check(Hunter?.EnemyType != null && Hunter.Prefab != null && Skittish?.Prefab != null, "both test monsters are registered with a prefab");
                Check(Api.Monsters.Count >= 2 && Api.Monsters.Contains(Hunter), "Api.Monsters lists them");
                var lvl = StartOfRound.Instance.currentLevel;
                foreach (var t in Api.Monsters.Where(t => t.EnemyType != null))
                {
                    var entries = lvl.Enemies.Concat(lvl.OutsideEnemies).Concat(lvl.DaytimeEnemies).Where(e => e?.enemyType == t.EnemyType).ToList();
                    Check(!Resources.FindObjectsOfTypeAll<EnemyType>().Any(e => e != t.EnemyType && MonsterType.Norm(e.enemyName) == t.Key), $"{t.Name}: no other monster has its name");
                    Fact($"{t.Name} on this moon: " + string.Join(", ", entries.Select(e => $"rarity {e.rarity}, same type {e.enemyType == t.EnemyType}")));
                    Check(entries.Count <= 1, $"{t.Name} is in this moon's spawn list at most once", entries.Count.ToString());
                }
                var cfg = Plugin.Instance.Config;
                Check(cfg.Keys.Any(k => k.Section == "Monster - Test Stalker" && k.Key == "Health"), "each monster gets its own settings section");
                Check(Hunter.Size.y > 1.2f && Hunter.Size.y < 2.5f, "the model is measured", $"size {Hunter.Size}");
                Check(Hooks.CoronerHas(Hunter), "Coroner has the monster's death line", Hooks.CoronerKey(Hunter));
                Check(Hooks.CoronerLineNow(Hunter) == "Was caught by the test stalker.", "Coroner shows the line's text", Hooks.CoronerLineNow(Hunter) ?? "null");
                Check(Hooks.CoronerLineNow(Skittish) == "Was killed by a Test Skulker.", "a monster without a line gets the default one", Hooks.CoronerLineNow(Skittish) ?? "null");

                // ---- spawning, the model, chasing ----
                // both live inside (outside, Modpack Harmonizer holds monsters a mod brings out before 11:00): go in first
                GoInside(4);
                yield return new WaitForSeconds(1.5f);
                var m = Spawn(Hunter, 12f);
                Check(m != null, "the hunter spawns", spawnedHow);
                if (m == null) yield break;
                yield return new WaitForSeconds(1.5f);
                Check(spawned >= 1 && mechSpawn >= 1, "MonsterSpawned fired and the mechanic started", $"spawned {spawned}, mechanic {mechSpawn}");
                Check(m.MaxHealth == 4 && m.enemyHP == 4, "it has the health setting", $"{m.enemyHP}/{m.MaxHealth}");
                Transform vis = null, model = null; Motion mo = null; int anims = -1;
                try { vis = m.transform.Find("Visual"); model = vis != null ? vis.Find("Model") : null; mo = m.GetComponent<Motion>(); anims = m.GetComponentsInChildren<Animator>(true).Length; }
                catch (Exception x) { Fact("looking at the model: " + x); }
                Fact($"visual {vis != null}, model {model != null}, motion {mo != null}, animators {anims}, children {(vis != null ? vis.childCount : -1)}");
                Check(model != null && mo != null, "the model is in it and Motion moves it");
                Check(anims == 0, "no animator was left on the model");
                {   // MonsterSpec.Strike's curve
                    var big = new Strike { Seconds = 0.6f, Windup = 0.3f };
                    float peak = 0f; for (float t = 0f; t < 0.6f; t += 0.005f) peak = Mathf.Max(peak, big.At(t));
                    Check(Mathf.Abs(Strike.Default.At(0.1f) - Mathf.Sin(0.25f * Mathf.PI)) < 1e-4f && Strike.Default.At(0.45f) == 0f
                        && big.At(0.1f) < 0f && peak > 0.98f && big.At(0.6f) == 0f,
                        "a strike's curve: the default is the old lunge; a windup draws back, then peaks, then rests", $"windup at 0.1 s {big.At(0.1f):0.00}, peak {peak:0.00}");
                }
                Check(Object.FindObjectsOfType<EnemyAI>().Contains(m), "other mods can find it (FindObjectsOfType)");
                Check(model != null && model.gameObject.activeInHierarchy && model.GetComponentsInChildren<Renderer>().Count(r => r.enabled) >= 5, "the model is shown", model != null ? $"{model.GetComponentsInChildren<Renderer>().Length} parts showing" : "none");
                // stand 4.5 m from it, in the open where possible
                for (int i = 0; i < 8; i++)
                {
                    var dir = Quaternion.Euler(0f, i * 45f, 0f) * m.transform.forward;
                    var want = m.transform.position + dir * 4.5f;
                    if (UnityEngine.AI.NavMesh.SamplePosition(want, out var nh, 1.5f, UnityEngine.AI.NavMesh.AllAreas) && !Physics.Linecast(m.eye.position, nh.position + Vector3.up * 1.5f, StartOfRound.Instance.collidersAndRoomMaskAndDefault))
                    { Me.TeleportPlayer(nh.position); break; }
                }
                yield return new WaitForSeconds(0.5f);
                Face(m.transform.position + Vector3.up);
                float startDist = Vector3.Distance(m.transform.position, Me.transform.position);
                yield return Until(() => m.currentBehaviourStateIndex == MonsterAI.Chase, 8f);
                Check(m.currentBehaviourStateIndex == MonsterAI.Chase, "it sees the player and chases");
                Lamp();
                Face(m.transform.position + Vector3.up);
                yield return Picture("chasing");
                var visual = m.transform.Find("Visual");
                var restRot = visual.localRotation;
                yield return Until(() => hitPlayer > 0, 10f);
                Check(Vector3.Distance(m.transform.position, Me.transform.position) < startDist, "it comes closer", $"{startDist:0.0} m at the start");
                Check(hitPlayer > 0 && lastHitDamage == 25, "it hits the player with its damage setting", $"hits {hitPlayer}, damage {lastHitDamage}");
                Check(Quaternion.Angle(restRot, Quaternion.identity) > 0.5f || visual.localPosition.sqrMagnitude > 0.0001f, "the model moves (lean/bob) while it runs");
                int hits = hitPlayer;
                yield return new WaitForSeconds(0.5f);
                Check(hitPlayer - hits <= 1, "it waits its cooldown between hits", $"{hitPlayer - hits} more in 0.5 s");

                // ---- Coroner on a deadly hit ----
                Hooks.BeforePlayerHit(m, Me, 1000);
                Check(Hooks.CoronerTextFor(Me) == "Was caught by the test stalker.", "a deadly hit tells Coroner which monster", Hooks.CoronerTextFor(Me) ?? "null");
                Hooks.CoronerClear(Me);

                // ---- damage ----
                int h0 = m.enemyHP, hurt0 = hurt;
                Api.Damage(m, 1, Me);
                yield return new WaitForSeconds(0.5f);
                Check(m.enemyHP == h0 - 1, "Api.Damage takes exactly that much health", $"{h0} -> {m.enemyHP}");
                Check(hurt > hurt0 && mechHurt > 0, "MonsterHurt fired and the mechanic heard it");
                Api.Heal(m, 5);
                Check(m.enemyHP == m.MaxHealth, "Api.Heal stops at its most health", $"{m.enemyHP}/{m.MaxHealth}");
                h0 = m.enemyHP;
                m.HitEnemyOnLocalClient(1, Me.transform.forward, Me, true, -1);
                yield return new WaitForSeconds(0.5f);
                Check(m.enemyHP == h0 - 1, "a shovel hit (force 1) takes one health, and nothing else hurts it twice", $"{h0} -> {m.enemyHP}");

                // ---- death ----
                int k0 = killed;
                Api.Damage(m, 10, Me);
                yield return Until(() => m.isEnemyDead, 3f);
                Check(m.isEnemyDead && killed > k0 && mechDeath > 0, "enough damage kills it, MonsterKilled fired and the mechanic heard it");
                yield return new WaitForSeconds(1.2f);
                Check(Quaternion.Angle(visual.localRotation, Quaternion.identity) > 60f, "the model topples over", $"{Quaternion.Angle(visual.localRotation, Quaternion.identity):0}°");
                yield return LookAtModel(m);
                yield return Picture("dead");
                if (Hooks.HunterPresent)
                {
                    CheckEcCounts(m, "Extermination Crew counts it");
                    int tier = -1; try { tier = Hooks.HunterTier(m); } catch (Exception x) { Fact("Extermination Crew's tier: " + x.Message); }
                    Check(tier == 2, "its drop tier comes from its power level (2)", tier.ToString());
                    GrabbableObject body = null;
                    var bodyAt = m.transform.position;
                    bool want = ExpectBody("Test Stalker", out var why);
                    yield return Until(() => (body = Object.FindObjectsOfType<GrabbableObject>().FirstOrDefault(g => g.itemProperties.itemName.Contains("Test Stalker") && Vector3.Distance(g.transform.position, bodyAt) < 6f)) != null, want ? 9f : 5f);
                    Check((body != null) == want, want ? "it leaves an Extermination Crew body" : "it leaves no body (EC's settings say none)", (body?.itemProperties.itemName ?? "none") + "; " + why);
                    if (body != null) { yield return LookFrom(body.transform.position, 0.2f); yield return Picture("body"); }
                }
                else Fact("Extermination Crew isn't installed: its checks were skipped");

                // ---- skittish, settings ----
                Check(!Hooks.EcdaHandles(m), "EverythingCanDie Alternative leaves framework monsters alone");
                // the skittish one lives inside: go in first
                GoInside(8);
                yield return new WaitForSeconds(1.5f);
                var cfgHealth = Skittish.Health; int was = cfgHealth.Value; cfgHealth.Value = 6;
                var s = Spawn(Skittish, 6f);
                Check(s != null, "the skittish one spawns");
                if (s != null)
                {
                    yield return new WaitForSeconds(1.5f);
                    Check(s.MaxHealth == 6, "a changed health setting counts for the next one, without a restart", s.MaxHealth.ToString());
                    int sTier = -1; if (Hooks.HunterPresent) try { sTier = Hooks.HunterTier(s); } catch (Exception x) { Fact("Extermination Crew's tier: " + x.Message); }
                    Check(Hooks.HunterPresent ? sTier == 3 : true, "a spec's own drop tier is used (3)", sTier.ToString());
                    Api.Damage(s, 1, Me);
                    yield return Until(() => s.currentBehaviourStateIndex == MonsterAI.Flee, 3f);
                    Check(s.currentBehaviourStateIndex == MonsterAI.Flee, "the skittish one runs when hurt");
                    float d0 = Vector3.Distance(s.transform.position, Me.transform.position);
                    yield return new WaitForSeconds(2.5f);
                    Check(Vector3.Distance(s.transform.position, Me.transform.position) > d0, "and gets further away", $"{d0:0.0} m -> {Vector3.Distance(s.transform.position, Me.transform.position):0.0} m");
                    yield return LookFrom(s.transform.position, 0.8f);
                    yield return Picture("skittish-inside");
                    if (lan) { Fact("lan: the skittish one waits for the joiner"); yield return Until(() => s.isEnemyDead, 90f); Check(s.isEnemyDead, "the joiner's hits killed it on the host"); }
                    else s.KillEnemyOnOwnerClient();
                }
                cfgHealth.Value = was;

                // ---- every other monster mod's monster (real models) ----
                if (!lan)
                    foreach (var t in Api.Monsters.Where(t => t != Hunter && t != Skittish && t.Prefab != null).ToList())
                    {
                        // a flier that lives outside is tested outside, in the open (the Goss Eel, spawned in a
                        // corridor, put itself on its patrol ring far outside the map on its first move, and its portrait
                        // was of the empty corridor)
                        bool flier = t.Spec.Flies;
                        if (flier && t.Spec.Where != Where.Inside) GoOutside(); else GoInside(6);
                        yield return new WaitForSeconds(1.5f);
                        Vector3? pinAt = null;
                        if (flier) pinAt = OpenAir(Mathf.Clamp(t.Size.magnitude * 1.2f, 7f, 14f), 2.5f + 0.5f * t.Size.y, Mathf.Clamp(t.Size.magnitude, 2f, 8f));
                        var x = Spawn(t, flier ? 10f : 7f);
                        Check(x != null, $"{t.Name}: spawns", spawnedHow);
                        if (x == null) continue;
                        yield return new WaitForSeconds(1f);
                        if (flier && x.Flight != null)
                        {
                            // its mechanic's first moves (showing itself, a jump to where it patrols) come first; then it's
                            // held in the open air in front of the player for its checks and portrait. A stun alone doesn't
                            // hold a flier: it sinks, and it can drift a long way while it slows down
                            var vis0 = x.transform.Find("Visual");
                            yield return Until(() => vis0 == null || vis0.gameObject.activeInHierarchy, 4f);
                            yield return new WaitForSeconds(0.5f);
                            var at = pinAt ?? (Me.transform.position + Me.transform.forward * 10f + Vector3.up * 3f);
                            Fact($"{t.Name}: a flier, {Vector3.Distance(x.transform.position, at):0.0} m from the open spot in front of the player{(pinAt == null ? " (no open spot found: straight ahead)" : "")}; held there for its checks and portrait");
                            x.Flight.Place(at);
                            x.Flight.Held = true;
                            Face(at);
                            yield return new WaitForSeconds(0.5f);
                        }
                        var xm = x.transform.Find("Visual/Model");
                        var rs = xm != null ? xm.GetComponentsInChildren<Renderer>() : new Renderer[0];
                        Check(xm != null && xm.gameObject.activeInHierarchy && rs.Any(r => r.enabled), $"{t.Name}: its model is shown", $"{rs.Length} renderers, {rs.OfType<SkinnedMeshRenderer>().Count()} skinned, size {t.Size}");
                        Check(t.Size.y > 0.2f && t.Size.y < 8f, $"{t.Name}: a sensible size", t.Size.ToString());
                        Check(rs.All(r => r.sharedMaterials.All(mm => mm == null || mm.shader == Shader.Find("HDRP/Lit"))), $"{t.Name}: its materials use the game's HDRP/Lit");
                        var hb = x.GetComponent<Motion>()?.Head;
                        // the same rule the framework turns models around by: the head no more than a tenth of the model's
                        // length behind its middle (an upright bug or a drone carries its head near the middle)
                        float headZ = hb != null ? x.transform.InverseTransformPoint(hb.position).z : 0f, headMin = -0.1f * Mathf.Max(t.Size.x, t.Size.z);
                        if (hb != null) Check(headZ > headMin, $"{t.Name}: its head ({hb.name}) is at the front", $"{headZ:0.00} m from the middle, at least {headMin:0.00} m");
                        else Fact($"{t.Name}: no head bone found (head, skull or neck)");
                        Check(x.MaxHealth == t.Health.Value && x.Mechanic != null == (t.Spec.Mechanic != null), $"{t.Name}: health and mechanic", $"{x.MaxHealth}, mechanic {x.Mechanic?.GetType().Name ?? "none"}");
                        Check(!Hooks.EcdaHandles(x), $"{t.Name}: hooked up (EverythingCanDie leaves it alone)");
                        CheckEcCounts(x, $"{t.Name}: Extermination Crew counts it");
                        x.stunNormalizedTimer = 4f;   // holds still for its portrait
                        // which parts the framework switched off, and the drawn size, now: once the body is made,
                        // Extermination Crew switches the corpse's renderers off (Bodies.cs), so later every part reads as off
                        // and the model as 0 m (render run 11: all 21 body checks failed that way)
                        var offAtSpawn = xm != null ? xm.GetComponentsInChildren<Renderer>(true).Where(r => !r.enabled).Select(r => r.name).ToList() : new List<string>();
                        float aliveSize = xm != null ? Drawn(xm).size.magnitude : 0f;
                        if (xm != null) { yield return new WaitForSeconds(0.3f); CheckDrawn(t, x, xm); yield return CheckGpu(t, xm); }
                        yield return Shot(x.gameObject, xm != null ? xm : x.transform, MonsterType.Norm(t.Name) + "-alive", t.Name, true);
                        Fact($"{t.Name}'s look: {Api.DescribeLook(x)}");
                        if (Has("--mf-glowcheck"))
                        {
                            // HANDOFF glow check step 2: the owner's GlowStrength at 0 should leave the plain textures
                            var gs = t.Owner?.Config?.Keys.Where(k => k.Key == "GlowStrength").Select(k => t.Owner.Config[k]).FirstOrDefault();
                            if (gs == null) Fact($"{t.Name}: no GlowStrength setting to turn down");
                            else
                            {
                                var glowWas = gs.BoxedValue;
                                gs.BoxedValue = 0f;
                                x.stunNormalizedTimer = 4f;
                                yield return new WaitForSeconds(1f);
                                yield return Shot(x.gameObject, xm != null ? xm : x.transform, MonsterType.Norm(t.Name) + "-alive-glow0", t.Name + " (glow 0)", false);
                                Fact($"{t.Name} with GlowStrength 0: {Api.DescribeLook(x)}");
                                gs.BoxedValue = glowWas;
                            }
                        }
                        x.stunNormalizedTimer = -1f;
                        if (x.Flight != null) x.Flight.Held = false;
                        var p0 = x.transform.position;
                        yield return new WaitForSeconds(3f);
                        Check(Vector3.Distance(p0, x.transform.position) > 0.5f || hitPlayer > 0, $"{t.Name}: moves", $"{Vector3.Distance(p0, x.transform.position):0.0} m in 3 s");
                        Api.Damage(x, 1000, Me);
                        yield return Until(() => x.isEnemyDead, 3f);
                        Check(x.isEnemyDead, $"{t.Name}: dies");
                        var diedAt = x.transform.position;   // render run 20: read after the picture, a body mod had already moved the corpse away (to -10000)
                        yield return new WaitForSeconds(1.2f);
                        yield return Shot(x.gameObject, xm != null ? xm : x.transform, MonsterType.Norm(t.Name) + "-dead", t.Name + " (dead)", false);
                        if (Hooks.HunterPresent)
                        {
                            GrabbableObject body = null; var at = diedAt;
                            bool want = ExpectBody(t.Name, out var why);
                            yield return Until(() => (body = Object.FindObjectsOfType<GrabbableObject>().FirstOrDefault(g => g.itemProperties.itemName.Contains(t.Name) && Vector3.Distance(g.transform.position, at) < 8f)) != null, want ? 9f : 5f);   // a hovering monster's body falls to the floor
                            Check((body != null) == want, want ? $"{t.Name}: leaves a body" : $"{t.Name}: leaves no body (EC's settings say none)", (body?.itemProperties.itemName ?? "none") + "; " + why);
                            if (body != null && xm != null)
                            {
                                // Extermination Crew bakes the body from the model's switched-on renderers only, so a stray part
                                // switched off by the framework isn't copied; the body should be about the size of the model
                                var bodyNames = body.GetComponentsInChildren<Renderer>(true).Select(r => r.name + "/" + (r.GetComponent<MeshFilter>()?.sharedMesh?.name ?? "")).ToList();
                                var copied = offAtSpawn.Where(o => bodyNames.Any(bn => bn.Split('/').Any(part => part == o || part.StartsWith(o + " ") || part.StartsWith(o + "(")))).ToList();
                                var bb = Drawn(body.transform);
                                Fact($"{t.Name}'s body: {bodyNames.Count} renderers, {bb.size.magnitude:0.00} m (the model alive {aliveSize:0.00} m); switched off at spawn: {(offAtSpawn.Count == 0 ? "none" : string.Join(", ", offAtSpawn))}; body parts: {string.Join(", ", bodyNames.Take(8))}");
                                Check(copied.Count == 0, $"{t.Name}: its body copies no switched-off part", copied.Count == 0 ? $"{offAtSpawn.Count} switched off at spawn" : string.Join(", ", copied));
                            }
                            if (body != null) yield return Shot(body.gameObject, body.transform, MonsterType.Norm(t.Name) + "-body", t.Name + " (body)", false);
                        }
                    }
                if (lan) { var h2 = Spawn(Hunter, 9f); Fact("lan: a hunter for the joiner to watch, " + (h2 != null)); yield return new WaitForSeconds(20f); }
                Fact($"done: passed {passes}, failed {fails}, skipped {skips}");
            }

            /// <summary>The joiner: sees the host's monsters, their models moving, and hurts one to death.</summary>
            IEnumerator Joiner()
            {
                Fact("lan joiner");
                MonsterAI s = null;
                for (float end = Time.time + 120f, say = 0f; Time.time < end;)
                {
                    var all = Object.FindObjectsOfType<MonsterAI>();
                    s = all.FirstOrDefault(x => x.Type == Skittish && !x.isEnemyDead);
                    if (s != null) break;
                    if (Time.time > say) { say = Time.time + 10f; Fact($"joiner sees {all.Length} framework monsters: " + string.Join(", ", all.Select(x => $"{x.enemyType?.enemyName} type={x.Type?.Name ?? "null"} dead={x.isEnemyDead} same={(x.enemyType == Skittish.EnemyType)}")) + " | enemies: " + string.Join(", ", RoundManager.Instance.SpawnedEnemies.Where(e => e != null).Select(e => $"{e.enemyType?.enemyName}({e.GetType().Name},{e.gameObject.activeInHierarchy})"))); }
                    yield return null;
                }
                Check(s != null, "joiner: sees the host's skittish monster");
                if (s == null) yield break;
                Check(s.transform.Find("Visual/Model") != null && s.GetComponent<Motion>() != null, "joiner: its model is there and moving");
                Check(s.Type != null && s.Type.Name == "Test Skulker", "joiner: knows its type");
                yield return new WaitForSeconds(2f);
                Me.TeleportPlayer(s.transform.position - s.transform.forward * 2f);
                yield return new WaitForSeconds(0.5f);
                Face(s.transform.position + Vector3.up * 0.5f);
                yield return Picture("joiner-sees");
                int k0 = killed;
                for (int i = 0; i < 12 && !s.isEnemyDead; i++) { s.HitEnemyOnLocalClient(1, Me.transform.forward, Me, true, -1); yield return new WaitForSeconds(0.6f); }
                yield return Until(() => s.isEnemyDead, 5f);
                Check(s.isEnemyDead && killed > k0, "joiner: its hits kill it, and it dies on the joiner too");
                MonsterAI h = null;
                yield return Until(() => (h = Object.FindObjectsOfType<MonsterAI>().FirstOrDefault(x => x.Type == Hunter && !x.isEnemyDead)) != null, 40f);
                if (h != null)
                {
                    var p0 = h.transform.position; yield return new WaitForSeconds(3f);
                    Check(Vector3.Distance(p0, h.transform.position) > 0.3f || hitPlayer > 0, "joiner: the host's hunter moves on the joiner's screen");
                }
                Fact($"done: passed {passes}, failed {fails}, skipped {skips}");
            }
        }
    }
}
