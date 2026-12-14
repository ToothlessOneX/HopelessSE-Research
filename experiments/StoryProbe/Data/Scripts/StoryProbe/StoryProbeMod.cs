// STORY PROBE (mod, safe half). Only calls the IL reading says a mod may make.
// If this loads, "[StoryProbeMod] loaded" is in the log. Chat:
//   /sprobe ambient   MyVisualScriptLogicProvider.PlaySoundAmbient      (server -> every player, 2D)
//   /sprobe local     MyVisualScriptLogicProvider.PlaySoundAmbientLocal (this machine only)
//   /sprobe pos       PlaySingleSoundAtPosition, 20 m in front of you  (3D)
//   /sprobe emitter   new MyEntity3DSoundEmitter(character).PlaySound(cue), forced 2D
using System;
using Sandbox.Game;
using Sandbox.Game.Entities;
using Sandbox.ModAPI;
using VRage.Game.Components;
using VRage.Game.Entity;
using VRage.Utils;
using VRageMath;

namespace StoryProbeMod
{
    [MySessionComponentDescriptor(MyUpdateOrder.NoUpdate)]
    public class StoryProbeMod : MySessionComponentBase
    {
        const string Cue = "StoryProbe_Jingle";
        MyEntity3DSoundEmitter m_emitter;
        bool m_hooked;

        public override void BeforeStart()
        {
            if (MyAPIGateway.Utilities == null || MyAPIGateway.Utilities.IsDedicated) return;
            MyAPIGateway.Utilities.MessageEntered += OnChat;
            m_hooked = true;
            Log("loaded (safe calls compiled): /sprobe ambient | local | pos | emitter");
        }

        protected override void UnloadData()
        {
            if (m_hooked) MyAPIGateway.Utilities.MessageEntered -= OnChat;
            if (m_emitter != null) m_emitter.StopSound(true);
        }

        void OnChat(string text, ref bool send)
        {
            if (text == null || !text.StartsWith("/sprobe", StringComparison.OrdinalIgnoreCase)) return;
            var p = text.Split(' ');
            string c = p.Length > 1 ? p[1].ToLowerInvariant() : "";
            if (c == "pcm" || c == "netpcm") return;            // the other probe mod's
            send = false;
            try
            {
                var ch = MyAPIGateway.Session.Player == null ? null : MyAPIGateway.Session.Player.Character;
                switch (c)
                {
                    case "ambient": MyVisualScriptLogicProvider.PlaySoundAmbient(Cue); Say("PlaySoundAmbient(" + Cue + ") sent"); break;
                    case "local": MyVisualScriptLogicProvider.PlaySoundAmbientLocal(Cue); Say("PlaySoundAmbientLocal(" + Cue + ")"); break;
                    case "pos":
                        if (ch == null) { Say("need a character"); return; }
                        var at = ch.WorldMatrix.Translation + ch.WorldMatrix.Forward * 20;
                        MyVisualScriptLogicProvider.PlaySingleSoundAtPosition(Cue, at);
                        Say("PlaySingleSoundAtPosition 20 m ahead (3D; silent in vacuum on Realistic sound)");
                        break;
                    case "emitter":
                        if (ch == null) { Say("need a character"); return; }
                        if (m_emitter == null) m_emitter = new MyEntity3DSoundEmitter((MyEntity)ch);
                        bool ok = m_emitter.PlaySound(new MySoundPair(Cue), false, false, true, true, false, null, false);
                        Say("emitter.PlaySound(" + Cue + ", force2D) returned " + ok);
                        break;
                    default: Say("/sprobe ambient | local | pos | emitter   (and pcm | netpcm from StoryProbePcm)"); break;
                }
            }
            catch (Exception e) { Say(c + " threw: " + e.Message); }
        }

        static void Say(string m) { Log(m); MyAPIGateway.Utilities.ShowMessage("StoryProbeMod", m); }
        static void Log(string m) { MyLog.Default.WriteLineAndConsole("[StoryProbeMod] " + m); }
    }
}
