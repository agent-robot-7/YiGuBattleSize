using System;
using System.IO;
using System.Runtime.CompilerServices;
using MCM.Abstractions.Attributes;
using MCM.Abstractions.Attributes.v2;
using MCM.Abstractions.Base.Global;

namespace YiGuBattleSize
{
    public sealed class BattleSizeSettings : AttributeGlobalSettings<BattleSizeSettings>
    {
        public override string Id { get { return "YiGuBattleSize"; } }
        public override string DisplayName { get { return "衣谷 · 战场人数"; } }
        public override string FolderName { get { return Id; } }
        public override string FormatType { get { return "json"; } }

        private const string Group = "同场人数上限";
        private const string Hint = "目标人数为双方合计，默认 3000。2.0.1 实验版扩容成功后提供 10200 个位置，预留 32 个。大规模攻守城有卡顿和站位异常风险。战马也会占用战场名额，实际到场的士兵可能更少。" +
            "保存后从下一场战斗生效。突围战和海战沿用游戏原设置。";
        private int fieldSize = Preferences.DefaultSize;
        private int siegeSize = Preferences.DefaultSize;

        [SettingPropertyInteger("野战", Preferences.Minimum, Preferences.Maximum, "0",
            Order = 0, RequireRestart = false, HintText = Hint)]
        [SettingPropertyGroup(Group)]
        public int FieldSize
        {
            get { return fieldSize; }
            set { Update(ref fieldSize, value, "FieldSize"); }
        }

        [SettingPropertyInteger("攻城与守城", Preferences.Minimum, Preferences.Maximum, "0",
            Order = 1, RequireRestart = false, HintText = Hint)]
        [SettingPropertyGroup(Group)]
        public int SiegeSize
        {
            get { return siegeSize; }
            set { Update(ref siegeSize, value, "SiegeSize"); }
        }

        private void Update(ref int current, int value, string property)
        {
            value = Math.Max(Preferences.Minimum, Math.Min(Preferences.Maximum, value));
            if (current == value) return;
            current = value;
            OnPropertyChanged(property);
        }
    }

    internal static class Preferences
    {
        internal const int Minimum = 200;
        internal const int Maximum = 10000;
        internal const int DefaultSize = 3000;

        internal static int FieldSize { get { return Read(false); } }
        internal static int SiegeSize { get { return Read(true); } }

        private static int Read(bool siege)
        {
            try { return FromMenu(siege); }
            catch (FileNotFoundException) { return DefaultSize; }
            catch (FileLoadException) { return DefaultSize; }
            catch (TypeLoadException) { return DefaultSize; }
        }

        // Keep the MCM reference out of the caller's JIT path for standalone
        // tests. Never cache a missing provider while MCM is initializing.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static int FromMenu(bool siege)
        {
            var settings = BattleSizeSettings.Instance;
            if (settings == null) return DefaultSize;
            return siege ? settings.SiegeSize : settings.FieldSize;
        }
    }
}
