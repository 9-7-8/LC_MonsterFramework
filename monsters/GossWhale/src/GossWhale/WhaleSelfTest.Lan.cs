#if DEBUG
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using GameNetcodeStuff;
using MonsterFramework;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;

namespace GossWhale
{
    /// <summary>Debug builds only: the LAN half of --gw-test, for two copies started by Modpack Builder's lan.py (the host with
    /// --mb-lan-host, the joiner with --mb-lan-join). The host spawns a whale and tells the joiner (a named message) its
    /// network id, its length, where its hit box is and its glow colour; the joiner checks it sees the same whale the same
    /// size, at the same height, in the same colour. Then the joiner hits it once: on the host it goes after the joiner (not
    /// the host), and on both copies its touch hurts only the joiner. Each copy writes its own gw-selftest.txt.</summary>
    internal static partial class WhaleSelfTest
    {
        const string Msg = "GossWhale.Test";
        const int Ready = 1, HitDone = 2, WhaleIs = 10, HitNow = 11, Done = 12;
        static readonly Queue<(int kind, ulong id, Vector3 a, Vector3 b, float f)> inbox = new Queue<(int, ulong, Vector3, Vector3, float)>();
        static bool hooked;

        static void HookMessages()
        {
            if (hooked || NetworkManager.Singleton?.CustomMessagingManager == null) return;
            hooked = true;
            NetworkManager.Singleton.CustomMessagingManager.RegisterNamedMessageHandler(Msg, (sender, reader) =>
            {
                reader.ReadValueSafe(out int kind); reader.ReadValueSafe(out ulong id);
                reader.ReadValueSafe(out Vector3 a); reader.ReadValueSafe(out Vector3 b); reader.ReadValueSafe(out float f);
                bool host = NetworkManager.Singleton.IsServer;
                if (host == (kind < 10)) inbox.Enqueue((kind, id, a, b, f));   // the host takes the joiner's kinds (<10), the joiner the host's
            });
        }

        static void Send(int kind, ulong id = 0, Vector3 a = default, Vector3 b = default, float f = 0f)
        {
            var nm = NetworkManager.Singleton;
            using (var w = new FastBufferWriter(64, Allocator.Temp))
            {
                w.WriteValueSafe(kind); w.WriteValueSafe(id); w.WriteValueSafe(a); w.WriteValueSafe(b); w.WriteValueSafe(f);
                if (nm.IsServer) nm.CustomMessagingManager.SendNamedMessageToAll(Msg, w, NetworkDelivery.ReliableSequenced);
                else nm.CustomMessagingManager.SendNamedMessage(Msg, NetworkManager.ServerClientId, w, NetworkDelivery.ReliableSequenced);
            }
        }

        static bool Got(int kind, out (int kind, ulong id, Vector3 a, Vector3 b, float f) m)
        {
            m = default;
            foreach (var x in inbox) if (x.kind == kind) { m = x; return true; }
            return false;
        }

        static float HueGap(Color a, Color b)
        {
            Color.RGBToHSV(a, out float ha, out _, out _); Color.RGBToHSV(b, out float hb, out _, out _);
            float d = Mathf.Abs(ha - hb); return Mathf.Min(d, 1f - d);
        }

        static Vector3 V(Color c) => new Vector3(c.r, c.g, c.b);
        static Color C(Vector3 v) => new Color(v.x, v.y, v.z);

        partial class Runner
        {
            // ---------------- the host ----------------
            IEnumerator LanHost()
            {
                Fact("LAN host");
                HookMessages();
                var sor = StartOfRound.Instance;
                yield return Until(() => Got(Ready, out _) && sor.allPlayerScripts.Length > 1 && sor.allPlayerScripts[1].isPlayerControlled, 180f);
                Check(Got(Ready, out _), "lan host: the joiner is in and running its test");
                if (!Got(Ready, out _)) yield break;
                var joiner = sor.allPlayerScripts.FirstOrDefault(p => p != null && p.isPlayerControlled && p != Me);
                Check(joiner != null, "lan host: sees the joiner's player");
                if (joiner == null) yield break;

                var ship = sor.elevatorTransform.position;
                var spot = RoundManager.Instance.outsideAINodes.Where(n => n != null).Select(n => n.transform.position)
                    .Where(p => { float d = Vector3.Distance(p, ship); return d > 20f && d < 40f; }).DefaultIfEmpty(ship + Vector3.forward * 25f).First();
                Me.TeleportPlayer(spot);
                yield return new WaitForSeconds(0.5f);
                Me.transform.rotation = Quaternion.LookRotation(Vector3.ProjectOnPlane(spot - ship, Vector3.up).normalized);
                var whale = SpawnAhead(Plugin.Type.EnemyType, 35f) as MonsterAI;
                Check(whale != null, "lan host: spawned a whale");
                if (whale == null) { Send(Done); yield break; }
                yield return Until(() => Mech(whale) != null, 3f);
                var mech = Mech(whale);
                if (mech == null) { Check(false, "lan host: it has its mechanic"); Send(Done); yield break; }
                yield return new WaitForSeconds(5f);
                var box = whale.transform.Find("Collision");
                Fact($"host: whale {mech.Length:0.0} m long, lift {mech.Lift:0.0} m, hit box at {box.position}, glow {mech.GlowNow}");
                Send(WhaleIs, whale.NetworkObjectId, box.position, V(mech.GlowNow), mech.Length);
                yield return new WaitForSeconds(4f);

                // the joiner hits it once; it goes after the joiner, not the host
                Send(HitNow, whale.NetworkObjectId);
                yield return Until(() => Got(HitDone, out _), 20f);
                Check(Got(HitDone, out _), "lan host: the joiner hit it");
                yield return Until(() => mech.Mode == 3 && mech.GrudgePlayerId == (int)joiner.playerClientId, 6f);
                Check(mech.Mode == 3 && mech.GrudgePlayerId == (int)joiner.playerClientId, "lan host: it's angry at the joiner", $"mode {mech.Mode}, grudge {mech.GrudgePlayerId}, joiner {joiner.playerClientId}");
                Check(whale.targetPlayer == joiner, "lan host: it chases the joiner, not the host", whale.targetPlayer != null ? whale.targetPlayer.playerUsername : "nobody");
                int d1 = 40, d2 = 40;
                Check(!mech.OnHitPlayer(Me, ref d1) && mech.OnHitPlayer(joiner, ref d2), "lan host: its touch hurts only the joiner");
                yield return new WaitForSeconds(4f);   // the joiner checks the same
                Send(Done);
                yield return new WaitForSeconds(1f);
                Api.Damage(whale, 999);
                yield return Until(() => whale.isEnemyDead, 3f);
                Check(whale.isEnemyDead, "lan host: dies");
                Plugin.Log.LogInfo($"GW DONE passed {passes} failed {fails}");
            }

            // ---------------- the joiner ----------------
            IEnumerator LanJoin()
            {
                Fact("LAN joiner");
                HookMessages();
                yield return new WaitForSeconds(2f);
                Send(Ready);
                yield return Until(() => Got(WhaleIs, out _), 120f);
                Check(Got(WhaleIs, out var w), "lan joiner: the host says a whale is out");
                if (!Got(WhaleIs, out w)) yield break;
                var no = NetworkManager.Singleton.SpawnManager.SpawnedObjects.TryGetValue(w.id, out var o) ? o : null;
                var whale = no != null ? (no.GetComponent<MonsterAI>() ?? no.GetComponentInChildren<MonsterAI>()) : null;
                Check(whale != null, "lan joiner: sees the host's whale");
                if (whale == null) yield break;
                yield return Until(() => Mech(whale) != null, 3f);
                var mech = Mech(whale);
                Check(mech != null, "lan joiner: it has its mechanic here too");
                if (mech == null) yield break;
                var box = whale.transform.Find("Collision");
                Fact($"joiner: whale {mech.Length:0.0} m long, lift {mech.Lift:0.0} m, hit box at {box.position}, glow {mech.GlowNow}; host said {w.f:0.0} m, {w.a}, {C(w.b)}");
                Check(Mathf.Abs(mech.Length - w.f) < 0.5f, "lan joiner: the same size as on the host", $"{mech.Length:0.0} vs {w.f:0.0} m");
                Check(Mathf.Abs(box.position.y - w.a.y) < 1.5f, "lan joiner: at the same height as on the host", $"{box.position.y:0.0} vs {w.a.y:0.0}");
                Check(HueGap(mech.GlowNow, C(w.b)) < 0.08f, "lan joiner: the same glow colour as on the host", $"{mech.GlowNow} vs {C(w.b)}");
                Face(whale.transform.position + Vector3.up * mech.Lift);
                yield return Picture("joiner-sees");

                yield return Until(() => Got(HitNow, out _), 30f);
                if (!Got(HitNow, out _)) { Check(false, "lan joiner: the host asked for the hit"); yield break; }
                whale.HitEnemyOnLocalClient(1, Me.transform.forward, Me, true, -1);
                Send(HitDone);
                yield return Until(() => mech.Mode == 3 && mech.GrudgePlayerId == (int)Me.playerClientId, 6f);
                Check(mech.Mode == 3 && mech.GrudgePlayerId == (int)Me.playerClientId, "lan joiner: it's angry at the joiner here too", $"mode {mech.Mode}, grudge {mech.GrudgePlayerId}");
                var host = StartOfRound.Instance.allPlayerScripts.FirstOrDefault(p => p != null && p.isPlayerControlled && p != Me);
                int d1 = 40, d2 = 40;
                Check(mech.OnHitPlayer(Me, ref d1) && (host == null || !mech.OnHitPlayer(host, ref d2)), "lan joiner: its touch hurts only the joiner");
                yield return Until(() => Got(Done, out _), 20f);
                yield return Until(() => whale == null || whale.isEnemyDead, 6f);
                Check(whale == null || whale.isEnemyDead, "lan joiner: sees it die");
                Plugin.Log.LogInfo($"GW DONE passed {passes} failed {fails}");
            }
        }
    }
}
#endif
