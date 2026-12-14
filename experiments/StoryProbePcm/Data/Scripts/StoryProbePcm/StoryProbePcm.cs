// STORY PROBE (mod, the risky half): MyEntity3DSoundEmitter.PlaySound(byte[]) -- raw
// 24 kHz 16-bit mono PCM through the voice-chat path. Its own mod so that, if Keen's
// whitelist refuses it, only this mod fails to compile (the log names the member).
//   /sprobe pcm      6 s rising tone, generated here, 100 ms chunks, on your character
//   /sprobe netpcm   the same, also sent to every other player (multiplayer: they should hear it on YOUR character)
using System;
using System.Collections.Generic;
using Sandbox.Game.Entities;
using Sandbox.ModAPI;
using VRage.Game.Components;
using VRage.Game.Entity;
using VRage.Game.ModAPI;
using VRage.Utils;

namespace StoryProbePcm
{
    [MySessionComponentDescriptor(MyUpdateOrder.BeforeSimulation)]
    public class StoryProbePcm : MySessionComponentBase
    {
        const ushort Channel = 43117;
        const int Rate = 24000, ChunkMs = 100, TotalMs = 6000;
        readonly Dictionary<long, MyEntity3DSoundEmitter> m_emitters = new Dictionary<long, MyEntity3DSoundEmitter>();
        bool m_hooked, m_net;
        int m_sent = -1, m_ticks, m_received;
        double m_phase;
        IMyCharacter m_ch;

        public override void BeforeStart()
        {
            if (MyAPIGateway.Utilities == null) return;
            MyAPIGateway.Multiplayer.RegisterSecureMessageHandler(Channel, OnNet);
            if (!MyAPIGateway.Utilities.IsDedicated) { MyAPIGateway.Utilities.MessageEntered += OnChat; m_hooked = true; }
            Log("loaded: PlaySound(byte[]) COMPILED in a mod. /sprobe pcm | netpcm");
        }

        protected override void UnloadData()
        {
            if (m_hooked) MyAPIGateway.Utilities.MessageEntered -= OnChat;
            try { MyAPIGateway.Multiplayer.UnregisterSecureMessageHandler(Channel, OnNet); } catch { }
            foreach (var e in m_emitters.Values) e.StopSound(true);
        }

        void OnChat(string text, ref bool send)
        {
            if (text == null || !text.StartsWith("/sprobe", StringComparison.OrdinalIgnoreCase)) return;
            var p = text.Split(' ');
            string c = p.Length > 1 ? p[1].ToLowerInvariant() : "";
            if (c != "pcm" && c != "netpcm") return;
            send = false;
            m_ch = MyAPIGateway.Session.Player == null ? null : MyAPIGateway.Session.Player.Character;
            if (m_ch == null) { Say("need a character"); return; }
            m_net = c == "netpcm"; m_sent = 0; m_ticks = 0; m_phase = 0;
            Say("streaming " + TotalMs + " ms, " + ChunkMs + " ms chunks" + (m_net ? ", also to other players" : ""));
        }

        public override void UpdateBeforeSimulation()
        {
            if (m_sent < 0 || m_ch == null) return;
            m_ticks++;
            double played = m_ticks * (1000.0 / 60.0);
            while (m_sent < TotalMs && m_sent < played + 300)
            {
                int n = Rate * ChunkMs / 1000;
                var buf = new byte[8 + n * 2];
                BitConverter.GetBytes(m_ch.EntityId).CopyTo(buf, 0);
                for (int i = 0; i < n; i++)
                {
                    double t = (m_sent + i * 1000.0 / Rate) / TotalMs;
                    m_phase += 2 * Math.PI * (660 - 330 * t) / Rate;
                    short v = (short)(Math.Sin(m_phase) * 9000);
                    buf[8 + 2 * i] = (byte)v; buf[9 + 2 * i] = (byte)(v >> 8);
                }
                Play(m_ch.EntityId, buf);
                if (m_net) MyAPIGateway.Multiplayer.SendMessageToOthers(Channel, buf, true);
                m_sent += ChunkMs;
            }
            if (m_sent >= TotalMs && played > TotalMs + 1000) { Say("stream done (" + TotalMs / ChunkMs + " chunks of " + (8 + Rate * ChunkMs / 500) + " bytes); was it smooth?"); m_sent = -1; }
        }

        void OnNet(ushort ch, byte[] data, ulong sender, bool fromServer)
        {
            if (data == null || data.Length < 10) return;
            if (m_received++ == 0) Log("first PCM chunk received from " + sender + " (" + data.Length + " bytes)");
            Play(BitConverter.ToInt64(data, 0), data);
        }

        void Play(long entityId, byte[] withHeader)
        {
            MyEntity3DSoundEmitter em;
            if (!m_emitters.TryGetValue(entityId, out em))
            {
                var ent = MyAPIGateway.Entities.GetEntityById(entityId) as MyEntity;
                if (ent == null) return;
                em = new MyEntity3DSoundEmitter(ent);
                m_emitters[entityId] = em;
            }
            var pcm = new byte[withHeader.Length - 8];
            Buffer.BlockCopy(withHeader, 8, pcm, 0, pcm.Length);
            em.PlaySound(pcm, 1f, 100f);
        }

        static void Say(string m) { Log(m); MyAPIGateway.Utilities.ShowMessage("StoryProbePcm", m); }
        static void Log(string m) { MyLog.Default.WriteLineAndConsole("[StoryProbePcm] " + m); }
    }
}
