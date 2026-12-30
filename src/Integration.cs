using System;
using System.Linq;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using Logic=TaleWorlds.MountAndBlade.DefaultBattleMissionAgentSpawnLogic;
using Side=TaleWorlds.MountAndBlade.MissionBattleSideSpawnContext;

[assembly:AssemblyTitle("YiGuBattleSize")]
[assembly:AssemblyVersion("2.0.1.0")]
[assembly:InternalsVisibleTo("SizeChecks")]

namespace YiGuBattleSize
{
    public sealed class SubModule:MBSubModuleBase
    {
        bool failed;
        bool firstMenu=true;
        protected override void OnSubModuleLoad()
        {
            base.OnSubModuleLoad();
            try { Integration.Install(); }
            catch(Exception e){ failed=true; Integration.Log("Disabled: "+e); }
        }
        protected override void OnBeforeInitialModuleScreenSetAsRoot()
        {
            base.OnBeforeInitialModuleScreenSetAsRoot();
            if(!firstMenu)return;
            firstMenu=false;
            if(!failed)try { MissionCapacity.AtFirstMenu(); }
            catch(Exception ex) { failed=true; Integration.Log("Expansion unavailable: "+ex); }
            if(failed||!MissionCapacity.Ready)
            {
                Integration.Remove();
                InformationManager.ShowInquiry(new InquiryData(
                    "战场扩容未启用","未能验证战场容量。请先退出游戏，检查单机版本和其他人数模组。请勿在本次启动中载入战役。",
                    true,false,"知道了","",null,null));
                return;
            }
            Integration.Log("2.0.1 experimental, native capacity verified="+PoolFields.Capacity+
                ", animation mappings="+BoneMapping.Entries);
            InformationManager.DisplayMessage(new InformationMessage(
                "战场人数 2.0.1 实验版已启用。人马共用 "+PoolFields.Capacity+" 个位置。"));
        }
        public override void OnMissionBehaviorInitialize(Mission mission)
        {
            base.OnMissionBehaviorInitialize(mission);
            if(MissionCapacity.Ready && mission!=null && !GameNetwork.IsMultiplayerOrReplay)
                mission.AddMissionBehavior(new LiveCount());
        }
        protected override void OnSubModuleUnloaded(){Integration.Remove();base.OnSubModuleUnloaded();}
    }

    internal static class Integration
    {
        internal const string Id="yigu.battlesize.v2";
        static Harmony harmony;
        static bool custom;
        static readonly List<MethodBase> targets=new List<MethodBase>();
        static readonly ConditionalWeakTable<Logic,Plan> plans=new ConditionalWeakTable<Logic,Plan>();
        internal static void Log(string msg){ Debug.Print("[YiGuBattleSize] "+msg); }
        static void Add(Type owner,string method,string callback,bool post,params Type[] signature)
        {
            var m=AccessTools.DeclaredMethod(owner,method,signature);
            if(m==null)throw new MissingMethodException(owner.FullName,method);
            var h=new HarmonyMethod(typeof(Integration),callback);
            harmony.Patch(m,post?null:h,post?h:null);
            targets.Add(m);
        }
        internal static void Install()
        {
            if(harmony!=null)return;
            Plan.Verify();
            harmony=new Harmony(Id);
            try
            {
                Add(typeof(Logic),"CheckDeployment","Deploy",false);
                Add(typeof(Logic),"CheckMinimumBatchQuotaRequirement","Batch",true);
                Add(typeof(Side),"TryReinforcementSpawn","Reinforce",false);
                Add(typeof(Logic),"Init","Begin",false,typeof(bool),typeof(bool),typeof(MissionSpawnSettings).MakeByRefType());
                var customAssembly=AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(
                    a=>a.GetName().Name=="TaleWorlds.MountAndBlade.CustomBattle");
                var group=customAssembly==null?null:customAssembly.GetType("TaleWorlds.MountAndBlade.CustomBattle.ArmyCompositionGroupVM");
                custom=group!=null;
                if(custom)Add(group,"set_MaxArmySize","CustomArmy",false,typeof(int));
                if(!Intact())throw new InvalidOperationException("Incomplete spawn callbacks");
                Log("2.0.1 ready: field and siege controls, callbacks="+targets.Count+", custom battle="+custom);
            }
            catch{Remove();throw;}
        }
        internal static bool Intact()
        {
            return targets.Count==(custom?5:4) && targets.All(m=>{
                var info=Harmony.GetPatchInfo(m);
                return info!=null&&info.Owners.Contains(Id);
            });
        }
        internal static void Remove()
        {
            if(harmony!=null)harmony.UnpatchAll(Id);
            targets.Clear();harmony=null;custom=false;
        }
        // Only the optional custom battle roster slider. The battle still uses
        // the same combined field/siege budget as a campaign encounter.
        static void CustomArmy(ref int __0){if(MissionCapacity.Ready&&__0>=1000)__0=Math.Max(__0,5000);}
        // The sandbox handlers set horse policy and both phases before Init.
        // Let YiGu's service-siege modifier supply the normal defender advantage.
        static void Begin(Logic __instance,ref MissionSpawnSettings __2,
            Side[] ____battleSideSpawnContexts,ref int ____battleSize)
        {
            try
            {
                var mission=__instance.Mission;
                // Siege setup intentionally passes false/false, activating the
                // teams later. Those flags do not identify the battle type.
                if(!MissionCapacity.Ready||mission==null||GameNetwork.IsMultiplayerOrReplay||
                    (!mission.IsFieldBattle&&!mission.IsSiegeBattle)||
                    __2.InitialTroopsSpawnMethod!=MissionSpawnSettings.InitialSpawnMethod.BattleSizeAllocating)return;
                var d=__instance.DefenderActivePhase;var a=__instance.AttackerActivePhase;
                if(d==null||a==null||d.InitialSpawnNumber<1||a.InitialSpawnNumber<1||
                   d.InitialSpawnNumber!=d.TotalSpawnNumber||a.InitialSpawnNumber!=a.TotalSpawnNumber)return;
                if(!Intact()){ Log("Using original size: another module changed the callbacks");return; }
                int requested=mission.IsSiegeBattle?Preferences.SiegeSize:Preferences.FieldSize;
                var plan=new Plan(__instance,____battleSideSpawnContexts,requested,Logic.MaxNumberOfAgentsForMission,__2);
                if(plan.Limit<Preferences.Minimum)return;
                plans.Remove(__instance);plans.Add(__instance,plan);
                ____battleSize=plan.Limit;
                Log((mission.IsSiegeBattle?"Siege":"Field")+" requested="+requested+" limit="+plan.Limit+" entity budget="+plan.Budget);
            }
            catch(Exception e){Log("Unchanged initial size: "+e);}
        }
        static void Deploy(Logic __instance,ref int ____battleSize)
        {
            Plan p;
            if(!plans.TryGetValue(__instance,out p)||p.Started)return;
            p.Started=true;
            try{p.Prepare(ref ____battleSize);}
            catch(Exception e){p.Conservative(ref ____battleSize);Log("Reduced to safe deployment: "+e);}
        }
        // The engine normally waits for BOTH complete waves to fit. If a fresh
        // wave contains more mounts than the fallen troops, allow it to enter in
        // turns. The per-troop guard below still checks capacity before every spawn.
        static void Batch(Logic __instance,ref bool __result)
        {
            if(__result)return;
            Plan p;
            if(!plans.TryGetValue(__instance,out p)||p.Limit<=1000)return;
            try { if(p.MayStartWave())__result=true; }
            catch(Exception ex){p.Warn(ex);}
        }
        static bool Reinforce(Side __instance,IBattleMissionAgentSpawnLogic ____spawnLogic,ref int __result)
        {
            Plan p;var logic=____spawnLogic as Logic;
            if(logic==null||!plans.TryGetValue(logic,out p))return true;
            try{if(p.CanSpawn(__instance))return true;}
            catch(Exception ex){p.Warn(ex);return true;}
            __result=0;return false;
        }
    }
}
