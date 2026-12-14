// Does the game still have the weather API this plugin takes over?
//
// The director does two things to the running game: it refuses
// MySectorWeatherComponent.CreateRandomWeather with a Harmony prefix, and it
// drives MySession.Static.WeatherEffects in its place. Both are reflection
// against Keen's assemblies, so both can break silently on a game update - the
// patch would fail to apply and the weather would quietly go back to being
// random, which looks exactly like the plugin working.
//
// This harness asserts, against the REAL game assemblies, that every method
// and property the director reaches for is still there and still has the
// shape the director expects. It cannot prove the weather changes in a world;
// /volumetrics sky reports that.
using System;
using System.Reflection;
using Sandbox.Game.Entities;
using Sandbox.Game.SessionComponents;
using VRage.Game.ModAPI;
using VRageMath;

static class WeatherApiHarness
{
    static int pass = 0, fail = 0;

    static void Ok(string label, bool ok, string detail)
    {
        if (ok) pass++; else fail++;
        Console.WriteLine("  " + (ok ? "PASS" : "FAIL") + "  " + label
                          + (detail.Length > 0 ? "   " + detail : ""));
    }

    static void Main()
    {
        Console.WriteLine("WEATHER API  what the director takes over");

        var random = typeof(MySectorWeatherComponent).GetMethod(
            "CreateRandomWeather", BindingFlags.Public | BindingFlags.Instance,
            null, new Type[] { typeof(MyPlanet), typeof(Action<string>),
                               typeof(int?) }, null);
        Ok("the game's random weather generator is still where it was",
           random != null,
           "MySectorWeatherComponent.CreateRandomWeather(MyPlanet,"
           + " Action<string>, int?) - the one the timer, the chat command"
           + " and the debug menu all go through");
        Ok("and it returns void, so a prefix that declines really does stop"
           + " it", random != null && random.ReturnType == typeof(void), "");

        var t = typeof(IMyWeatherEffects);
        var set = t.GetMethod("SetWeather");
        Ok("the weather can still be set from outside", set != null,
           set != null ? Describe(set) : "SetWeather is gone");
        if (set != null)
        {
            var ps = set.GetParameters();
            Ok("and it still takes a position, a velocity and an intensity",
               ps.Length == 7 && ps[0].ParameterType == typeof(string)
               && ps[1].ParameterType == typeof(float)
               && ps[4].ParameterType == typeof(Vector3D)
               && ps[6].ParameterType == typeof(float),
               "a velocity is what lets the model's steering wind carry the"
               + " system across the sky");
        }

        var remove = t.GetMethod("RemoveWeather",
                         new Type[] { typeof(Vector3D) });
        Ok("and taken away again", remove != null
           && remove.ReturnType == typeof(bool), "");

        var pv = t.GetProperty("ParticleVelocityOverride");
        Ok("the rain can be made to fall the way the wind blows",
           pv != null && pv.CanWrite
           && pv.PropertyType == typeof(Vector3?),
           pv != null ? pv.PropertyType.Name : "no override");

        foreach (var name in new string[] { "GetWeather",
                     "GetWeatherIntensity", "GetWindMultiplier",
                     "GetSolarMultiplier", "CreateLightning" })
            Ok("the game still exposes " + name, Has(t, name),
               "overloaded in several shapes; any of them is enough to say it"
               + " is still there");

        var session = typeof(Sandbox.Game.World.MySession)
                          .GetProperty("WeatherEffects");
        Ok("and the session still hands the whole thing over",
           session != null && session.PropertyType == typeof(IMyWeatherEffects),
           "MySession.Static.WeatherEffects");

        Console.WriteLine();
        Console.WriteLine(fail == 0
            ? "ALL " + pass + " WEATHER API CHECKS PASSED"
            : pass + " passed, " + fail + " FAILED");
        Environment.Exit(fail == 0 ? 0 : 1);
    }

    /// <summary>GetMethod by name alone throws on an overload set, which the
    /// first run of this harness found the hard way.</summary>
    static bool Has(Type t, string name)
    {
        foreach (var m in t.GetMethods()) if (m.Name == name) return true;
        return false;
    }

    static string Describe(MethodInfo m)
    {
        string s = m.Name + "(";
        var ps = m.GetParameters();
        for (int i = 0; i < ps.Length; i++)
            s += (i > 0 ? ", " : "") + ps[i].ParameterType.Name;
        return s + ")";
    }
}
