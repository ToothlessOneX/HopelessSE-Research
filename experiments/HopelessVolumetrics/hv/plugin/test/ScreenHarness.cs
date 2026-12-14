// Does the built DLL really satisfy the game's registration contract?
//
// MyTextSurfaceScriptFactory.RegisterFromAssembly accepts a type only if ALL
// of these hold (ikdasm of Sandbox.Game.dll, 2026-10-25):
//
//   TypeInfo.ImplementedInterfaces contains IMyTextSurfaceScript
//   the type is not MyTextSurfaceScriptBase itself
//   GetCustomAttribute<MyTextSurfaceScriptAttribute>() is not null
//
// and CreateScript then calls Activator.CreateInstance(type, new object[] {
// surface, block, size }), which needs a public constructor of exactly
// (IMyTextSurface, IMyCubeBlock, Vector2).
//
// This harness applies those four tests to the COMPILED assembly, by
// reflection, outside the game. It cannot prove the entry appears in a
// terminal - only a world can do that, and /volumetrics screens reports it -
// but it can prove that nothing in the build has quietly stopped qualifying.
using System;
using System.Linq;
using System.Reflection;
using Sandbox.Game.GameSystems.TextSurfaceScripts;

static class ScreenHarness
{
    static int pass = 0, fail = 0;

    static void Ok(string label, bool ok, string detail)
    {
        if (ok) pass++; else fail++;
        Console.WriteLine("  " + (ok ? "PASS" : "FAIL") + "  " + label
                          + (detail.Length > 0 ? "   " + detail : ""));
    }

    static void Main(string[] args)
    {
        string path = args.Length > 0 ? args[0] : "HopelessVolumetrics.dll";
        var asm = Assembly.LoadFrom(path);
        Console.WriteLine("SCREEN SCRIPT  the registration contract, applied to "
                          + System.IO.Path.GetFileName(path));

        Type found = null;
        int qualifying = 0;
        foreach (var ti in asm.DefinedTypes)
        {
            if (!ti.ImplementedInterfaces.Contains(typeof(IMyTextSurfaceScript)))
                continue;
            if (ti.AsType() == typeof(MyTextSurfaceScriptBase)) continue;
            if (ti.GetCustomAttribute<MyTextSurfaceScriptAttribute>() == null)
                continue;
            qualifying++;
            found = ti.AsType();
        }

        Ok("exactly one type in the plugin qualifies as a screen script",
           qualifying == 1, qualifying + " found"
           + (found != null ? ": " + found.FullName : ""));
        if (found == null)
        {
            Console.WriteLine();
            Console.WriteLine(pass + " passed, " + fail + " FAILED");
            Environment.Exit(1);
            return;
        }

        var attr = found.GetTypeInfo()
                        .GetCustomAttribute<MyTextSurfaceScriptAttribute>();
        Ok("it carries the id the terminal controls look for",
           attr.Id == "HopelessWeather", attr.Id);
        Ok("and a display name a player can read",
           attr.DisplayName == "Hopeless Weather", "\"" + attr.DisplayName
           + "\"; MyTexts.Get falls back to the id's own text when there is no"
           + " localisation entry, so this is what the list shows");

        Ok("it is public, as Activator.CreateInstance needs",
           found.IsPublic && !found.IsAbstract, "");

        var ctor = found.GetConstructor(new Type[] {
            typeof(Sandbox.ModAPI.Ingame.IMyTextSurface),
            typeof(VRage.Game.ModAPI.Ingame.IMyCubeBlock),
            typeof(VRageMath.Vector2) });
        Ok("and has the exact constructor CreateScript calls", ctor != null,
           ctor != null ? "(IMyTextSurface, IMyCubeBlock, Vector2)"
                        : "no such constructor; the game would throw on the"
                          + " first screen that selected it");

        Ok("it derives from MyTSSCommon, so the script colours are filled in"
           + " for it", typeof(MyTSSCommon).IsAssignableFrom(found),
           found.BaseType != null ? found.BaseType.Name : "?");

        var upd = found.GetProperty("NeedsUpdate");
        Ok("and it asks to be run on a sane clock", upd != null,
           upd != null ? "NeedsUpdate is overridden" : "missing");

        // The patch that puts it in the list has to name a method that is
        // really there.
        var load = typeof(MyTextSurfaceScriptFactory).GetMethod("LoadScripts",
                       BindingFlags.Public | BindingFlags.Static);
        Ok("the method the registration patch hooks still exists",
           load != null, "MyTextSurfaceScriptFactory.LoadScripts");
        var reg = typeof(MyTextSurfaceScriptFactory).GetMethod(
                      "RegisterFromAssembly", new Type[] { typeof(Assembly) });
        Ok("and so does the one it calls", reg != null && reg.IsPublic,
           "RegisterFromAssembly(Assembly)");

        Console.WriteLine();
        Console.WriteLine(fail == 0
            ? "ALL " + pass + " SCREEN SCRIPT CHECKS PASSED"
            : pass + " passed, " + fail + " FAILED");
        Environment.Exit(fail == 0 ? 0 : 1);
    }
}
