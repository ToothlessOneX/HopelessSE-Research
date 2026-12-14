// HOPELESS SUN 0.1.0 (2026-10-25). Owner: "could we use our current knowledge to create a plugin to make the sun look more realistic in
// game?" -- the first version to do the sunset's colour, a real disc, the eye's glare and eclipses, with "an image of a more realistic sun".
// A new plugin, beside Hopeless Water, Hydro and Volumetrics; it changes none of their files and none of the game's (SunGame, SunRender).
using System;
using HarmonyLib;
using Sandbox.ModAPI;
using VRage.Plugins;

namespace HopelessSun
{
    public class Plugin : IPlugin
    {
        public const string Version = "0.2.0";   // 0.2.0 (2026-10-25): the owner's NASA SDO photograph on the disc, standing upright against the sky
        Harmony _harmony;
        bool _chatHooked; int _renderTries;

        public void Init(object gameInstance)
        {
            Log.Open();
            Log.Line("Hopeless Sun v" + Version + " by David Mulkey (Hopeless Engineering)");
            try
            {
                _harmony = new Harmony(Brand.HarmonyId);
                SunGame.TryInit(_harmony);
            }
            catch (Exception ex) { Log.Line("init FAILED: " + ex); }
        }

        public void Update()
        {
            try
            {
                // the renderer's types are there once the game has started its renderer: tried each second until they are
                if (_harmony != null && !SunRender.Hooked && SunRender.Fault == null && _renderTries < 120 && (_renderTries++ % 60) == 0) SunRender.TryInit(_harmony);
                if (!_chatHooked && MyAPIGateway.Utilities != null) { MyAPIGateway.Utilities.MessageEntered += OnMessage; _chatHooked = true; }
            }
            catch (Exception ex) { Log.Line("update threw: " + ex); }
        }

        public void Dispose()
        {
            try { if (_chatHooked && MyAPIGateway.Utilities != null) MyAPIGateway.Utilities.MessageEntered -= OnMessage; } catch { }
            try { if (_harmony != null) _harmony.UnpatchAll(Brand.HarmonyId); } catch { }
            Log.Close();
        }

        static void Say(string s) { try { MyAPIGateway.Utilities.ShowMessage(Brand.Prefix, s); } catch { } Log.Line("chat: " + s); }

        static void OnMessage(string text, ref bool sendToOthers)
        {
            if (text == null) return;
            var t = text.Trim();
            if (!t.StartsWith(Brand.Command, StringComparison.OrdinalIgnoreCase)) return;
            if (t.Length > Brand.Command.Length && t[Brand.Command.Length] != ' ') return;
            sendToOthers = false;
            var a = t.Substring(Brand.Command.Length).Trim().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            string cmd = a.Length > 0 ? a[0].ToLowerInvariant() : "";
            switch (cmd)
            {
                case "off": SunGame.Off = true; Say("the game's own sun (diagnosis; " + Brand.Command + " on to come back)"); break;
                case "on": SunGame.Off = false; Say("Hopeless Sun on"); break;
                case "glare":
                    float g;
                    if (a.Length > 1 && float.TryParse(a[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out g) && g >= 0 && g < 1e7) SunGame.GlareLuminance = g;
                    Say("glare computed from a radiance of " + SunGame.GlareLuminance.ToString("0") + " (default 50000)"); break;
                case "help": Say(Brand.Command + ": status; " + Brand.Command + " glare <n>: the glare's strength (default 50000); " + Brand.Command + " off / on: the game's own sun, to compare"); break;
                default: Say("Hopeless Sun v" + Version + ": " + SunGame.Status() + "; " + SunRender.Status()); break;
            }
        }
    }
}
