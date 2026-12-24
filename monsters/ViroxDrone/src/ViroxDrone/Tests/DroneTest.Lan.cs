using System.Collections;
using System.Collections.Generic;
using System.Linq;
using MonsterFramework;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;

namespace ViroxDrone.Tests
{
    /// <summary>Design test 9: two copies on LAN, both with --vd-test (the host with --mb-lan-host, the joiner with
    /// --mb-lan-join, as Monster Framework's LAN test). The host stages bodies and steers; the joiner checks it sees the same:
    /// the drone, its channel, the body taken apart on its screen too, the new drones; its own hit stopping a channel on the
    /// host; a drone going out through a door. A staged body only exists on the computer that made it, so the host tells the
    /// joiner (a named message) to stage the same one in the same slot and spot. Each copy writes its own vd-selftest.txt.</summary>
    internal static partial class DroneTest
    {
        const string Msg = "ViroxDrone.Test";
        const int Ready = 1, Body = 2, Clear = 3, HitThis = 4, DoorWatch = 5, Done = 6;
        static readonly Queue<(int kind, int slot, Vector3 at, ulong id)> inbox = new Queue<(int, int, Vector3, ulong)>();
        static bool hooked;

        static void HookMessages()
        {
            if (hooked || NetworkManager.Singleton?.CustomMessagingManager == null) return;
            hooked = true;
            NetworkManager.Singleton.CustomMessagingManager.RegisterNamedMessageHandler(Msg, (sender, reader) =>
            {
                reader.ReadValueSafe(out int kind); reader.ReadValueSafe(out int slot);
                reader.ReadValueSafe(out Vector3 at); reader.ReadValueSafe(out ulong id);
                bool host = NetworkManager.Singleton.IsServer;
                if (host == (kind == Ready)) inbox.Enqueue((kind, slot, at, id));   // the host only wants Ready; the joiner the rest
            });
        }

        static void Send(int kind, int slot = 0, Vector3 at = default, ulong id = 0)
        {
            var nm = NetworkManager.Singleton;
            using (var w = new FastBufferWriter(64, Allocator.Temp))
            {
                w.WriteValueSafe(kind); w.WriteValueSafe(slot); w.WriteValueSafe(at); w.WriteValueSafe(id);
                if (nm.IsServer) nm.CustomMessagingManager.SendNamedMessageToAll(Msg, w, NetworkDelivery.ReliableSequenced);
                else nm.CustomMessagingManager.SendNamedMessage(Msg, NetworkManager.ServerClientId, w, NetworkDelivery.ReliableSequenced);
            }
        }

        partial class Runner
        {
            static MonsterAI ById(ulong id) =>
                NetworkManager.Singleton.SpawnManager.SpawnedObjects.TryGetValue(id, out var no) && no != null ? no.GetComponent<MonsterAI>() : null;

            static bool Channelling(int slot) => Drones().Any(d => d.Mechanic is ViroxDroneMechanic m && ChannelPlayer(m) == slot);

            // ---------------- the host ----------------
            IEnumerator LanHost()
            {
                Fact("test 9: LAN host");
                HookMessages();
                var sor = StartOfRound.Instance;
                Check(Drone != null && sor.allPlayerScripts.Length >= 4, "lan host: the drone is registered, 4 player slots");
                if (Drone == null || sor.allPlayerScripts.Length < 4) yield break;
                yield return Until(() => inbox.Any(m => m.kind == Ready) && sor.allPlayerScripts[1].isPlayerControlled, 180f);
                Check(inbox.Any(m => m.kind == Ready), "lan host: the joiner is in and running its test");
                inbox.Clear();
                if (!sor.allPlayerScripts[1].isPlayerControlled) yield break;
                KillDrones();
                Check(GoInside(), "lan host: stands inside");
                yield return new WaitForSeconds(1f);

                // a. a body (slot 2) and one drone: it channels, the body goes, two new drones
                var bodyAt = OnNav(Me.transform.position + Me.transform.forward * 4f);
                var body = StageBody(2, bodyAt);
                Send(Body, 2, bodyAt);
                var drone = Spawn(bodyAt + Vector3.right * 6f);
                Check(body != null && drone != null, "lan host: a body in slot 2 and a drone 6 m away");
                if (body == null || drone == null) { Send(Done); yield break; }
                yield return Until(() => Channelling(2), Plugin.NoticeDelay.Value + 20f);
                Check(Channelling(2), "lan host: the drone starts on the body");
                int before = Drones().Length;
                yield return Until(() => body == null || body.deactivated, Plugin.ChannelTime.Value + 6f);
                yield return new WaitForSeconds(2f);
                Check(Drones().Length - before == Plugin.DronesPerBody.Value, "lan host: new drones", $"{before} -> {Drones().Length}");
                yield return new WaitForSeconds(4f);   // the joiner counts its own
                ClearBody(2); Send(Clear, 2);

                // b. the joiner's hit stops a channel (slot 3)
                var body2At = OnNav(bodyAt + Vector3.forward * 5f);
                var body2 = StageBody(3, body2At);
                Send(Body, 3, body2At);
                MonsterAI ch = null;
                yield return Until(() => (ch = Drones().FirstOrDefault(d => d.Mechanic is ViroxDroneMechanic m && ChannelPlayer(m) == 3)) != null, Plugin.NoticeDelay.Value + 20f);
                Check(ch != null, "lan host: a drone starts on the second body");
                if (ch != null)
                {
                    var m2 = (ViroxDroneMechanic)ch.Mechanic;
                    int hp0 = ch.enemyHP;
                    yield return new WaitForSeconds(0.8f);
                    Send(HitThis, 3, default, ch.NetworkObjectId);
                    yield return Until(() => ChannelPlayer(m2) != 3 || ch.enemyHP < hp0, 6f);
                    yield return new WaitForSeconds(0.3f);
                    Check(ch.enemyHP < hp0, "lan host: the joiner's hit lands on the host", $"health {hp0} -> {ch.enemyHP}");
                    Check(ChannelPlayer(m2) != 3 && ChannelEnd(m2) < 0f, "lan host: and stops the channel");
                    Check(body2 != null && !body2.deactivated, "lan host: the body is still there");
                }
                yield return new WaitForSeconds(3f);
                KillDrones();
                ClearBody(3); Send(Clear, 3);
                yield return new WaitForSeconds(2f);

                // c. a drone goes out through a door; the joiner watches for it
                bool leaveWas = Plugin.LeaveFacility.Value; float chanceWas = Plugin.DoorChance.Value;
                Plugin.LeaveFacility.Value = true; Plugin.DoorChance.Value = 1f;
                var entrance = RoundManager.FindMainEntrancePosition(true, false);
                ParkInside(FarInside(entrance, 35f));
                yield return new WaitForSeconds(1f);
                var walker = Spawn(entrance);
                ViroxDroneMechanic wm = null;
                yield return Until(() => (wm = walker != null ? walker.Mechanic as ViroxDroneMechanic : null) != null, 5f);
                Check(wm != null, "lan host: a drone near the main entrance");
                if (wm != null)
                {
                    Send(DoorWatch, 0, default, walker.NetworkObjectId);
                    NextDoorThought(wm) = 0f;
                    yield return Until(() => walker.isEnemyDead || walker.isOutside, 45f);
                    Check(!walker.isEnemyDead && walker.isOutside, "lan host: it goes outside");
                    yield return new WaitForSeconds(6f);   // the joiner checks and takes its picture
                }
                Plugin.LeaveFacility.Value = leaveWas; Plugin.DoorChance.Value = chanceWas;
                KillDrones();
                Send(Done);
                yield return new WaitForSeconds(3f);
            }

            // ---------------- the joiner ----------------
            IEnumerator LanJoiner()
            {
                Fact("test 9: LAN joiner");
                HookMessages();
                // say Ready until the host's first step arrives
                float end = Time.time + 300f, nextReady = 0f;
                bool sawDrone = false, sawBody = false;
                while (Time.time < end)
                {
                    if (!sawBody && Time.time > nextReady) { nextReady = Time.time + 2f; Send(Ready); }
                    if (!sawDrone && Drones().Length > 0)
                    {
                        sawDrone = true;
                        var d = Drones()[0];
                        Check(d.transform.Find("Visual/Model") != null && d.Type?.Name == "Virox Drone", "joiner: sees the host's drone, with its model and type");
                    }
                    if (inbox.Count == 0) { yield return null; continue; }
                    var (kind, slot, at, id) = inbox.Dequeue();
                    if (kind == Done) break;
                    if (kind == Clear) { ClearBody(slot); continue; }
                    if (kind == Body)
                    {
                        sawBody = true;
                        var body = StageBody(slot, at);
                        Check(body != null, $"joiner: stages the same body (slot {slot})", at.ToString());
                        if (body == null) continue;
                        if (slot != 2) continue;   // slot 3 is for the hit (HitThis)
                        yield return Until(() => Channelling(slot), Plugin.NoticeDelay.Value + 20f);
                        Check(Channelling(slot), "joiner: sees a drone start on the body");
                        Me.isInsideFactory = true;
                        yield return LookAt(at);
                        yield return Picture("joiner-channel");
                        int before = Drones().Length;
                        yield return Until(() => body == null || body.deactivated, Plugin.ChannelTime.Value + 8f);
                        Check(body == null || body.deactivated, "joiner: the body is taken apart on the joiner's screen too");
                        yield return new WaitForSeconds(2.5f);
                        Check(Drones().Length - before == Plugin.DronesPerBody.Value, "joiner: sees the new drones", $"{before} -> {Drones().Length}");
                        yield return LookAt(at, 5f);
                        yield return Picture("joiner-new-drones");
                        continue;
                    }
                    if (kind == HitThis)
                    {
                        var d = ById(id);
                        Check(d != null, "joiner: finds the channelling drone");
                        if (d == null) continue;
                        var m = d.Mechanic as ViroxDroneMechanic;
                        Check(m != null && ChannelPlayer(m) == slot, "joiner: sees it channelling", m != null ? $"channel on slot {ChannelPlayer(m)}" : "no mechanic");
                        int hp0 = d.enemyHP;
                        Me.isInsideFactory = true;
                        Me.TeleportPlayer(OnNav(d.transform.position - d.transform.forward * 1.5f));
                        yield return new WaitForSeconds(0.2f);
                        d.HitEnemyOnLocalClient(1, Me.transform.forward, Me, true, -1);
                        yield return Until(() => m == null || ChannelPlayer(m) != slot, 4f);
                        Check(m != null && ChannelPlayer(m) != slot, "joiner: its hit stops the channel (the host's message arrives)");
                        yield return Until(() => d == null || d.enemyHP < hp0, 2f);
                        Check(d != null && d.enemyHP < hp0, "joiner: and the drone's health goes down here too", d != null ? $"{hp0} -> {d.enemyHP}" : "gone");
                        // out of its reach while the host carries on
                        Me.TeleportPlayer(FarInside(d != null ? d.transform.position : at, 30f));
                        continue;
                    }
                    if (kind == DoorWatch)
                    {
                        var d = ById(id);
                        Check(d != null, "joiner: finds the drone sent to the door");
                        if (d == null) continue;
                        yield return Until(() => d == null || d.isEnemyDead || d.isOutside, 50f);
                        bool outside = d != null && !d.isEnemyDead && d.isOutside;
                        Check(outside, "joiner: sees it come out of the facility");
                        if (!outside) continue;
                        Check(d.transform.position.y > -80f && DoorDistance(d.transform.position, true) < 6f, "joiner: outside, at a door", $"{DoorDistance(d.transform.position, true):0.0} m from it");
                        Me.isInsideFactory = false;
                        yield return LookAt(d.transform.position, 5f);
                        yield return Picture("joiner-door-out");
                        continue;
                    }
                }
                Check(sawDrone && sawBody, "joiner: the host's steps arrived", $"drone {sawDrone}, body {sawBody}");
            }
        }
    }
}
