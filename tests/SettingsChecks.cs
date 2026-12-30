using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using BUTR.DependencyInjection;
using MCM.Abstractions;
using MCM.Abstractions.Base;
using MCM.Abstractions.Properties;
using MCM.Implementation;
using YiGuBattleSize;

// Standalone executable. The provider fixtures live only in this process.
// JSON goes through MCM's own converter in memory. No player files are used.
internal static class SettingsChecks
{
    private const BindingFlags Static = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static;

    private static void Require(bool ok, string detail)
    {
        if (!ok) throw new InvalidOperationException("Settings test failed: " + detail);
    }

    private static int Read(string key)
    {
        var type = Assembly.Load("YiGuBattleSize").GetType("YiGuBattleSize.Preferences", true);
        return (int)type.GetProperty(key, Static).GetValue(null, null);
    }

    public static int Main(string[] args)
    {
        bool offline = args[0] == "offline";
        AppDomain.CurrentDomain.AssemblyResolve += (sender, e) => {
            var name = new AssemblyName(e.Name).Name;
            if (offline && name == "MCMv5") return null;
            if (name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return null;
            foreach (var dir in args.Skip(1))
            {
                var path = Path.Combine(dir, name + ".dll");
                if (File.Exists(path)) return Assembly.LoadFrom(path);
            }
            return null;
        };
        try
        {
            Require(Read("FieldSize") == 3000 && Read("SiegeSize") == 3000, "defaults before initialization");
            if (offline)
            {
                Require(!AppDomain.CurrentDomain.GetAssemblies().Any(a => a.GetName().Name == "MCMv5"), "MCM absent");
                Console.WriteLine("PASS: defaults 3000/3000 with no MCM assembly.");
            }
            else CheckMenu();
            return 0;
        }
        catch (Exception e) { Console.Error.WriteLine(e); return 1; }
    }

    internal sealed class Services : IGenericServiceProvider
    {
        private readonly ISettingsPropertyDiscoverer discoverer = (ISettingsPropertyDiscoverer)
            Activator.CreateInstance(typeof(BaseSettings).Assembly.GetType("MCM.Implementation.AttributeSettingsPropertyDiscoverer", true), true);
        public TService GetService<TService>() where TService : class
        {
            return new[] { discoverer } as TService;
        }
        public IGenericServiceProviderScope CreateScope() { throw new NotSupportedException(); }
        public void Dispose() { }
    }

    internal sealed class Provider : BaseSettingsProvider
    {
        internal BattleSizeSettings Current;
        public override BaseSettings GetSettings(string id) { return id == "YiGuBattleSize" ? Current : null; }
        public override IEnumerable<SettingsDefinition> SettingsDefinitions { get { yield break; } }
        public override IEnumerable<ISettingsPreset> GetPresets(string id) { yield break; }
        public override IEnumerable<UnavailableSetting> GetUnavailableSettings() { yield break; }
        public override IEnumerable<SettingSnapshot> SaveAvailableSnapshots() { yield break; }
        public override IEnumerable<BaseSettings> LoadAvailableSnapshots(IEnumerable<SettingSnapshot> snapshots) { yield break; }
        public override void SaveSettings(BaseSettings settings) { throw new NotSupportedException(); }
        public override void ResetSettings(BaseSettings settings) { throw new NotSupportedException(); }
        public override void OverrideSettings(BaseSettings settings) { throw new NotSupportedException(); }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void CheckMenu()
    {
        var service = typeof(GenericServiceProvider).GetField("GlobalServiceProvider", Static);
        var instance = typeof(BaseSettingsProvider).GetProperty("Instance", Static);
        var provider = new Provider();
        service.SetValue(null, new Services());
        instance.SetValue(null, provider, null);
        var settings = provider.Current = new BattleSizeSettings();
        Require(settings.Id == "YiGuBattleSize" && settings.FolderName == settings.Id &&
            settings.DisplayName == "衣谷 · 战场人数", "global menu identity");
        Require(settings.FieldSize == 3000 && settings.SiegeSize == 3000, "initial values");
        var rows = settings.GetAllSettingPropertyDefinitions().OrderBy(x => x.Order).ToArray();
        Require(rows.Length == 2 && rows[0].Id == "FieldSize" && rows[1].Id == "SiegeSize", "two sliders");
        foreach (var row in rows)
        {
            Require(row.SettingType == SettingType.Int && row.MinValue == 200 && row.MaxValue == 10000,
                "integer limits");
            Require(!row.RequireRestart && row.HintText.Contains("默认 3000") && row.HintText.Contains("双方合计") && row.HintText.Contains("战马")
                && row.HintText.Contains("下一场") && row.HintText.Contains("突围") && row.HintText.Contains("海战"),
                "Chinese hint");
        }
        var changes = new List<string>();
        settings.PropertyChanged += (s, e) => changes.Add(e.PropertyName);
        rows[0].PropertyReference.Value = 1234;
        Require(Read("FieldSize") == 1234 && Read("SiegeSize") == 3000, "field only");
        rows[1].PropertyReference.Value = 762;
        Require(Read("FieldSize") == 1234 && Read("SiegeSize") == 762, "siege only");
        Require(changes.SequenceEqual(new[] { "FieldSize", "SiegeSize" }), "notifications");
        var format = new JsonSettingsFormat(null);
        Require(format.FormatTypes.Contains(settings.FormatType), "registered JSON format");
        string json = format.SaveJson(settings);
        provider.Current = (BattleSizeSettings)format.LoadFromJson(new BattleSizeSettings(), json);
        Require(Read("FieldSize") == 1234 && Read("SiegeSize") == 762, "MCM JSON round trip");
        provider.Current.FieldSize = Int32.MinValue;
        provider.Current.SiegeSize = Int32.MaxValue;
        Require(Read("FieldSize") == 200 && Read("SiegeSize") == 10000, "lower and upper bounds");
        provider.Current.FieldSize = 2001;
        provider.Current.SiegeSize = 199;
        Require(Read("FieldSize") == 2001 && Read("SiegeSize") == 200, "independent bounds");
        var checkFile = Environment.GetEnvironmentVariable("YIGU_BATTLESIZE_CHECK_DEFAULT_CONFIG");
        if (!String.IsNullOrEmpty(checkFile))
        {
            var seed = new BattleSizeSettings { FieldSize = 200, SiegeSize = 201 };
            provider.Current = (BattleSizeSettings)format.LoadFromJson(seed, System.IO.File.ReadAllText(checkFile));
            Require(Read("FieldSize") == 3000 && Read("SiegeSize") == 3000, "loaded settings");
            Console.WriteLine("PASS: MCM loaded 3000/3000 from configuration file.");
        }
        Console.WriteLine("PASS: MCM discovery, Chinese hints, independent 200-10000 sliders, notifications and in-memory MCM JSON round trip.");
    }
}
