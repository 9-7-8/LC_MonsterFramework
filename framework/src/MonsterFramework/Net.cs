using System;
using Unity.Collections;
using Unity.Netcode;

namespace MonsterFramework
{
    /// <summary>The framework's named messages, all passed on by the host to everyone else: a hit's lunge (so everyone sees the
    /// monster strike; the hit itself happens on the hit player's computer), a sound (so everyone hears the same clip from the
    /// monster), and a mechanic's own message (two numbers, to everyone or to the host only). Each starts with the monster's
    /// network id.</summary>
    internal static class Net
    {
        const string LungeMsg = "MonsterFramework.Lunge", SoundMsg = "MonsterFramework.Sound", MechMsg = "MonsterFramework.Mech";
        static bool hooked;

        internal static void Hook()
        {
            var m = NetworkManager.Singleton?.CustomMessagingManager;
            if (m == null || hooked) return;
            hooked = true;
            foreach (var msg in new[] { LungeMsg, SoundMsg, MechMsg })
            {
                string name = msg;
                m.RegisterNamedMessageHandler(name, (from, r) => Received(name, from, r));
            }
        }

        internal static void Unhook()
        {
            var m = NetworkManager.Singleton?.CustomMessagingManager;
            if (m != null) foreach (var msg in new[] { LungeMsg, SoundMsg, MechMsg }) m.UnregisterNamedMessageHandler(msg);
            hooked = false;
        }

        internal static void Lunge(MonsterAI ai) => Send(LungeMsg, Payload(ai, 0), serverOnly: false);

        internal static void Sound(MonsterAI ai, int evt, int clip)
        {
            var d = Payload(ai, 4);
            if (d == null) return;
            BitConverter.GetBytes((ushort)evt).CopyTo(d, 8);
            BitConverter.GetBytes((ushort)clip).CopyTo(d, 10);
            Send(SoundMsg, d, serverOnly: false);
        }

        /// <summary>A mechanic's message: delivered here at once (to everyone) or on the host (server only), and sent on.</summary>
        internal static void Mech(MonsterAI ai, int code, int value, bool toServerOnly)
        {
            var nm = NetworkManager.Singleton;
            if (ai == null) return;
            if (!toServerOnly || nm == null || nm.IsServer) ai.Deliver(code, value);
            if (toServerOnly && (nm == null || nm.IsServer)) return;
            var d = Payload(ai, 9);
            if (d == null) return;
            d[8] = (byte)(toServerOnly ? 1 : 0);
            BitConverter.GetBytes(code).CopyTo(d, 9);
            BitConverter.GetBytes(value).CopyTo(d, 13);
            Send(MechMsg, d, toServerOnly);
        }

        static byte[] Payload(MonsterAI ai, int extra)
        {
            if (ai == null || !ai.IsSpawned) return null;
            var d = new byte[8 + extra];
            BitConverter.GetBytes(ai.NetworkObjectId).CopyTo(d, 0);
            return d;
        }

        /// <summary>From this computer: the host sends to everyone else, anyone else to the host (who passes it on).</summary>
        static void Send(string msg, byte[] data, bool serverOnly)
        {
            var nm = NetworkManager.Singleton;
            if (data == null || nm?.CustomMessagingManager == null || !nm.IsListening) return;
            if (nm.IsServer) { if (!serverOnly) Broadcast(msg, data, NetworkManager.ServerClientId); return; }
            using (var w = new FastBufferWriter(data.Length, Allocator.Temp))
            {
                w.WriteBytesSafe(data);
                nm.CustomMessagingManager.SendNamedMessage(msg, NetworkManager.ServerClientId, w);
            }
        }

        static void Broadcast(string msg, byte[] data, ulong except)
        {
            var nm = NetworkManager.Singleton;
            using (var w = new FastBufferWriter(data.Length, Allocator.Temp))
            {
                w.WriteBytesSafe(data);
                foreach (var c in nm.ConnectedClientsIds) if (c != except && c != NetworkManager.ServerClientId) nm.CustomMessagingManager.SendNamedMessage(msg, c, w);
            }
        }

        static void Received(string msg, ulong from, FastBufferReader r)
        {
            var nm = NetworkManager.Singleton;
            if (nm == null) return;
            int n = r.Length - r.Position;
            if (n < 8 || n > 64) return;
            var data = new byte[n];
            r.ReadBytesSafe(ref data, n);
            bool serverOnly = msg == MechMsg && n >= 17 && data[8] == 1;
            if (nm.IsServer && !serverOnly) Broadcast(msg, data, from);   // pass it on to everyone else
            if (serverOnly && !nm.IsServer) return;
            ulong id = BitConverter.ToUInt64(data, 0);
            if (!nm.SpawnManager.SpawnedObjects.TryGetValue(id, out var no) || no == null || !no.TryGetComponent<MonsterAI>(out var ai)) return;
            if (msg == LungeMsg) ai.Motion?.Lunge();
            else if (msg == SoundMsg && n >= 12) ai.PlayLocal(BitConverter.ToUInt16(data, 8), BitConverter.ToUInt16(data, 10));
            else if (msg == MechMsg && n >= 17) ai.Deliver(BitConverter.ToInt32(data, 9), BitConverter.ToInt32(data, 13));
        }
    }
}
