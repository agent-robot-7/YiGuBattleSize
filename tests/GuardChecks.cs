using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using HarmonyLib;

// This executable runs entirely outside Bannerlord. It uses the actual YiGu
// assembly's scanner and enforcement methods; no guard implementation is mocked.
internal static class GuardChecks
{
    const BindingFlags Static = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;
    const BindingFlags Instance = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
    const string ModuleId = "YiGuBattleSize";
    const string PatchId = "yigu.battlesize.v2";
    const string ControlId = "offline.guardchecks.control";
    static Assembly yi, mod;

    public static int Main(string[] dirs)
    {
        try
        {
            Require(dirs.Length >= 7, "Use CheckGuard.ps1 to supply the assembly search paths.");
            AppDomain.CurrentDomain.AssemblyResolve += (sender, e) => {
                var name = new AssemblyName(e.Name).Name;
                if (name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return null;
                foreach (var dir in dirs)
                {
                    var path = Path.Combine(dir, name + ".dll");
                    if (File.Exists(path)) return Assembly.LoadFrom(path);
                }
                return null;
            };
            CheckModule(dirs);
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error);
            return 1;
        }
    }

    static void Require(bool condition, string failure)
    {
        if (!condition) throw new InvalidOperationException("Guard check failed: " + failure);
    }
    static Type Guard(string name)
    {
        return yi.GetType("YiGu.ThreeKingdoms.Modules.ModConflictGuard." + name, true);
    }
    static object Call(string type, string name, params object[] args)
    {
        var method = Guard(type).GetMethod(name, Static);
        if (method == null) throw new MissingMethodException(type, name);
        return method.Invoke(null, args);
    }
    static IDictionary Findings
    {
        get { return (IDictionary)Guard("ForeignModScanner").GetField("ByMod", Static).GetValue(null); }
    }
    static IList Removed
    {
        get { return (IList)Guard("HarmonyTargetGuard").GetField("Removed", Static).GetValue(null); }
    }

    static void PrepareOffline(string[] dirs)
    {
        // A sinkless logger avoids touching the user's bootstrap.log or save logs.
        var log = yi.GetType("YiGu.ThreeKingdoms.Utils.TKLog", true);
        log.GetField("_bootstrapRootLogger", Static).SetValue(null, new Serilog.LoggerConfiguration().CreateLogger());
        // Replicate the launcher supplying one third-party module. Let YiGu find
        // its owner using the real paths and manifest, without modifying its cache.
        var mm = Assembly.LoadFrom(Path.Combine(dirs[1], "TaleWorlds.ModuleManager.dll"));
        var info = mm.GetType("TaleWorlds.ModuleManager.ModuleInfo", true);
        var field = mm.GetType("TaleWorlds.ModuleManager.ModuleHelper", true).GetField("_loadedModules", Static);
        var modules = (IDictionary)Activator.CreateInstance(field.FieldType);
        var entry = Activator.CreateInstance(info, true);
        string root = Directory.GetParent(dirs[0]).Parent.FullName;
        info.GetMethod("LoadWithFullPath", Instance).Invoke(entry, new object[] { root });
        info.GetProperty("IsActive").SetValue(entry, true, null);
        Require((string)info.GetProperty("Id").GetValue(entry, null) == ModuleId, "wrong SubModule.xml");
        modules.Add(ModuleId, entry);
        field.SetValue(null, modules);
    }

    static List<Patch> PatchesOf(MethodBase target)
    {
        var p = Harmony.GetPatchInfo(target);
        if (p == null) return new List<Patch>();
        return p.Prefixes.Concat(p.Postfixes).Concat(p.Transpilers).Concat(p.Finalizers).ToList();
    }
    // Install the two real YiGu gameplay patches on the same spawn class.
    // Merely loading the assembly does not register these patches.
    static MethodBase[] OfficialSpawnHooks()
    {
        const string ns = "YiGu.ThreeKingdoms.Modules.LZ201OfficialSystem.Military.Service.Warfare.";
        var runtime = new Harmony("offline.guardchecks.siege");
        foreach (string name in new[] { "ServiceSiegeSpawnRatioPatch", "ServiceSiegeWithdrawalPatch" })
            runtime.CreateClassProcessor(yi.GetType(ns + name, true)).Patch();
        var hooks = Harmony.GetAllPatchedMethods()
            .Where(t => PatchesOf(t).Any(p => p.PatchMethod.DeclaringType.Assembly == yi)).ToArray();
        Require(hooks.Length == 2 && hooks.All(h => h.DeclaringType.Name == "DefaultBattleMissionAgentSpawnLogic")
                && hooks.Any(h => h.Name == "InitWithSinglePhase") && hooks.Any(h => h.Name == "IsSideDepleted"),
            "missing official siege hooks");
        return hooks;
    }
    static void CheckExpectedHooks(Assembly engine)
    {
        var logic = engine.GetType("TaleWorlds.MountAndBlade.DefaultBattleMissionAgentSpawnLogic", true);
        var context = engine.GetType("TaleWorlds.MountAndBlade.MissionBattleSideSpawnContext", true);
        var settings = engine.GetType("TaleWorlds.MountAndBlade.MissionSpawnSettings", true).MakeByRefType();
        RequireHook(logic.GetMethod("Init", Instance, null, new[] { typeof(bool), typeof(bool), settings }, null), true);
        RequireHook(logic.GetMethod("CheckDeployment", Instance, null, Type.EmptyTypes, null), true);
        RequireHook(logic.GetMethod("CheckMinimumBatchQuotaRequirement", Instance, null, Type.EmptyTypes, null), false);
        RequireHook(context.GetMethod("TryReinforcementSpawn", Instance, null, Type.EmptyTypes, null), true);
    }
    static void RequireHook(MethodInfo target, bool prefix)
    {
        Require(target != null, "missing expected method on this version of Bannerlord");
        var patches = Harmony.GetPatchInfo(target);
        Require(patches != null && (prefix ? patches.Prefixes : patches.Postfixes)
            .Count(p => p.owner == PatchId && p.PatchMethod.DeclaringType.Assembly == mod) == 1,
            "missing " + (prefix ? "prefix " : "postfix ") + target.Name);
    }
    static string[] Snapshot()
    {
        var keys = new List<string>();
        foreach (var target in Harmony.GetAllPatchedMethods().ToArray())
        {
            var all = PatchesOf(target);
            foreach (var patch in all)
            {
                bool ours = patch.PatchMethod.DeclaringType.Assembly == mod;
                Require(ours == (patch.owner == PatchId), "mismatched Harmony owner on " + target);
                if (!ours) continue;
                Require(Call("HarmonyTargetGuard", "ProtectedFeature", target, all) == null,
                    "protected target " + target.DeclaringType.FullName + "." + target.Name);
                keys.Add(target.DeclaringType.FullName + "::" + target + " <- " + patch.PatchMethod.DeclaringType.FullName + "." + patch.PatchMethod.Name);
            }
        }
        return keys.OrderBy(x => x, StringComparer.Ordinal).ToArray();
    }
    static void CheckCycle(bool report, string[] original)
    {
        var candidates = (IList)Call("ModOwnership", "ForeignAssemblies");
        Require(candidates.Cast<object>().Any(p => (Assembly)p.GetType().GetField("Item1").GetValue(p) == mod),
            "the real scanner did not include this mod");
        Call("ForeignModScanner", "ScanActionCalls", candidates);
        Call("ForeignModScanner", "ScanModels", candidates);
        Call("ForeignModScanner", "ScanPatches");
        Call("HarmonyTargetGuard", "Enforce", report);
        Require(Findings.Count == 0, "scanner reported " + String.Join(", ", Findings.Keys.Cast<string>()));
        Require(Removed.Count == 0, "enforcement removed " + Removed.Count + " patch(es)");
        Require(!(bool)Call("ModConflictReport", "get_HasUnshown"), "pending conflict notice");
        Require(original.SequenceEqual(Snapshot()), "installed hooks changed after enforcement");
        Require((bool)mod.GetType(ModuleId + ".Integration", true).GetMethod("Intact", Static).Invoke(null, null),
            "the mod no longer considers itself active");
        Console.WriteLine("PASS: YiGu 0.3.1.0 ScanActionCalls, ScanModels, ScanPatches, Enforce(" + report +
            "): 0 conflicts, 0 removed, " + original.Length + " hooks intact.");
    }

    // Positive control added only AFTER the two real checks. A no-op prefix
    // overlapping the real YiGu siege patch must be detected and removed.
    static bool ContinueOriginal() { return true; }
    static void PositiveControl(string[] original, MethodBase target)
    {
        new Harmony(ControlId).Patch(target, prefix: new HarmonyMethod(typeof(GuardChecks).GetMethod("ContinueOriginal", Static)));
        Require(PatchesOf(target).Count(p => p.owner == ControlId) == 1, "missing control patch");
        Call("ForeignModScanner", "ScanPatches");
        Require(Findings.Count == 1 && Findings.Contains(typeof(GuardChecks).Assembly.GetName().Name),
            "positive control was not identified as the only conflict");
        Call("HarmonyTargetGuard", "Enforce", true);
        Require(Removed.Count == 1 && !PatchesOf(target).Any(p => p.owner == ControlId), "control was not removed");
        Require((bool)Call("ModConflictReport", "get_HasUnshown"), "expected positive-control conflict notice");
        Require(original.SequenceEqual(Snapshot()), "tested hooks changed during positive control");
        Console.WriteLine("PASS: YiGu detected and removed only the test executable's positive control.");
    }

    internal static void CheckModule(string[] dirs, bool runControl=true)
    {
        yi = Assembly.LoadFrom(Path.Combine(dirs[2], "YiGu.ThreeKingdoms.dll"));
        PrepareOffline(dirs);
        var path = Path.Combine(dirs[0], ModuleId + ".dll");
        mod = Assembly.LoadFrom(path);
        Require(String.Equals(Path.GetFullPath(path), mod.Location, StringComparison.OrdinalIgnoreCase), "wrong DLL path");
        Require(mod.GetName().Name == ModuleId && mod.GetName().Version == new Version(2, 0, 1, 0), "wrong assembly identity");
        mod.GetType(ModuleId + ".SubModule", true);
        mod.GetTypes(); // fail on unresolved MCM or other mod types
        var owner = Call("ModOwnership", "Of", mod);
        Require((string)owner.GetType().GetField("Id").GetValue(owner) == ModuleId &&
            (bool)owner.GetType().GetField("IsModule").GetValue(owner) &&
            !(bool)owner.GetType().GetField("Trusted").GetValue(owner), "not recognized as a community module");
        Require(!Harmony.GetAllPatchedMethods().Any(), "expected a clean test process");
        var official = OfficialSpawnHooks();
        Type group=null;
        if(runControl)
            group=Assembly.LoadFrom(Path.Combine(dirs.Last(), "TaleWorlds.MountAndBlade.CustomBattle.dll"))
                .GetType("TaleWorlds.MountAndBlade.CustomBattle.ArmyCompositionGroupVM",true);
        var install = mod.GetType(ModuleId + ".Integration", true).GetMethod("Install", Static, null, Type.EmptyTypes, null);
        install.Invoke(null, null);
        var original = Snapshot();
        Require(original.Length == (group==null?4:5), "unexpected callback count " + original.Length);
        if(group!=null)RequireHook(group.GetMethod("set_MaxArmySize",Instance),true);
        CheckExpectedHooks(Assembly.LoadFrom(Path.Combine(dirs[1], "TaleWorlds.MountAndBlade.dll")));
        foreach (var k in original) Console.WriteLine("  " + k);
        CheckCycle(false, original);
        // The first main-menu guard pass also wraps untrusted patch methods
        // with YiGu's own exception isolation before the session check.
        Call("ForeignCodeIsolation", "ProtectPatchMethods");
        var wrapped = (int)Call("ForeignCodeIsolation", "get_Count");
        Require(wrapped == original.Length, "expected isolation on all patch methods, got " + wrapped);
        Console.WriteLine("PASS: original YiGu exception isolation registered all " + wrapped + " callbacks.");
        CheckCycle(true, original);
        // This process has no native menu. Only simulate the post-verification
        // state to test the managed code paths, never run a live expansion.
        var ready=mod.GetType(ModuleId+".MissionCapacity",true).GetProperty("Ready",Static);
        Require(!(bool)ready.GetValue(null,null),"expected disabled state on assembly load");
        if(group!=null)
        {
            var vm=System.Runtime.Serialization.FormatterServices.GetUninitializedObject(group);
            var cap=group.GetProperty("MaxArmySize",Instance);
            var size=group.GetProperty("ArmySize",Instance);
            cap.SetValue(vm,1000,null);
            Require((int)cap.GetValue(vm,null)==1000,"custom roster changed before capacity verification");
            ready.SetValue(null,true,null);
            cap.SetValue(vm,1000,null);
            Require((int)cap.GetValue(vm,null)==5000,"unchanged custom roster maximum");
            foreach(int n in new[]{1500,2500,5000,5001})
            {
                size.SetValue(vm,n,null);
                Require((int)size.GetValue(vm,null)==Math.Min(n,5000),"custom battle roster rejected "+n);
            }
            Console.WriteLine("PASS: CustomBattle VM setters 1500, 2500, 5000 and clamp 5001 after YiGu checks.");
        }
        else ready.SetValue(null,true,null);
        Console.WriteLine("Managed fixture only: simulated post-verification state, no live game process.");
        if(runControl)PositiveControl(original, official.Single(t => t.Name == "InitWithSinglePhase"));
        Require(official.All(h => PatchesOf(h).Any(p => p.PatchMethod.DeclaringType.Assembly == yi)),
            "official hooks not preserved");
        Console.WriteLine("PASS: both original YiGu siege patches remain installed.");
    }
}
