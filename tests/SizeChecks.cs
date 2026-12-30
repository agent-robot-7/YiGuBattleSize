using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.Serialization;
using TaleWorlds.Core;
using TaleWorlds.MountAndBlade;
using BUTR.DependencyInjection;
using MCM.Abstractions;
using MCM.Abstractions.Base;
using MCM.Implementation;
using YiGuBattleSize;
using TaleWorlds.CampaignSystem.MapEvents;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Roster;
using SandBox.Missions.MissionLogics;
using Logic=TaleWorlds.MountAndBlade.DefaultBattleMissionAgentSpawnLogic;
using Side=TaleWorlds.MountAndBlade.MissionBattleSideSpawnContext;
using Mode=TaleWorlds.MountAndBlade.Mission.MissionTeamAITypeEnum;

internal static class Entry
{
    public static int Main(string[] dirs)
    {
        AppDomain.CurrentDomain.AssemblyResolve+=(s,e)=>{
            var file=new AssemblyName(e.Name).Name+".dll";
            if(file.IndexOfAny(Path.GetInvalidFileNameChars())>=0)return null;
            foreach(string d in dirs){var p=Path.Combine(d,file);if(File.Exists(p))return Assembly.LoadFrom(p);}
            return null;
        };
        try{Checks.Run(dirs);return 0;}catch(Exception ex){Console.Error.WriteLine(ex);return 1;}
    }
}

internal static class Checks
{
    const BindingFlags Any=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance|BindingFlags.Static;
    static int checks;
    static BattleSizeSettings settings;
    static void Assert(bool ok,string message){if(!ok)throw new Exception("FAILED "+message); checks++;}
    static T Bare<T>(){return (T)FormatterServices.GetUninitializedObject(typeof(T));}
    static object Create(Type type,params object[] args){return Activator.CreateInstance(type,Any,null,args,null);}
    static FieldInfo F(Type t,string name)
    {
        while(t!=null){var f=t.GetField(name,Any);if(f!=null)return f;t=t.BaseType;}
        throw new MissingFieldException(name);
    }
    static void Put(object target,string field,object value){F(target.GetType(),field).SetValue(target,value);}
    static T Read<T>(object target,string field){return (T)F(target.GetType(),field).GetValue(target);}
    static object Call(object target,string method,params object[] args){return target.GetType().GetMethod(method,Any).Invoke(target,args);}
    static BasicBattleAgentOrigin Make(bool horse)
    {
        var b=Bare<BasicCharacterObject>();
        Put(b,"_isMounted",horse);
        var o=Bare<BasicBattleAgentOrigin>();
        Put(o,"_troop",b);
        return o;
    }
    sealed class Supply:IMissionTroopSupplier
    {
        internal readonly List<IAgentOriginBase> pool=new List<IAgentOriginBase>();
        internal int allocated;
        internal int losses;
        internal Supply(int count,int ratio)
        {
            var horse=Make(true);var foot=Make(false);
            for(int i=0;i<count;i++)pool.Add((i*37)%100<ratio?horse:foot);
        }
        public int NumRemovedTroops{get{return losses;}}
        public int NumTroopsNotSupplied{get{return pool.Count-allocated;}}
        public bool AnyTroopRemainsToBeSupplied{get{return NumTroopsNotSupplied>0;}}
        public int GetNumberOfPlayerControllableTroops(){return pool.Count;}
        public BasicCharacterObject GetGeneralCharacter(){return null;}
        public IAgentOriginBase SupplyOneTroop(){return pool[allocated++];}
        public IEnumerable<IAgentOriginBase> GetAllTroops(){return pool;}
        public IEnumerable<IAgentOriginBase> SupplyTroops(int n)
        {
            if(n<0||n>NumTroopsNotSupplied)throw new ArgumentOutOfRangeException("overdraw");
            var answer=pool.GetRange(allocated,n);allocated+=n;return answer;
        }
    }

    // The native graphics engine and map are not initialized. Use actual managed
    // mission/phase/context methods with an empty team list. This stops the
    // stock CheckDeployment after reserving troops and before physical spawning.
    sealed class Fixture
    {
        internal Logic logic;
        internal Side[] sides;
        internal Supply[] supplies;
        internal Mission mission;
        internal int d,a;
        internal int mounts;
        readonly int simulatedCapacity;
        static MapEventSide Force(int count)
        {
            var side=Bare<MapEventSide>();
            var group=Bare<MapEventParty>();
            var party=Bare<PartyBase>();
            var roster=Bare<TroopRoster>();
            Put(roster,"_totalRegulars",count);
            Put(party,"<MemberRoster>k__BackingField",roster);
            Put(group,"<Party>k__BackingField",party);
            Put(side,"_battleParties",new TaleWorlds.Library.MBList<MapEventParty>{group});
            return side;
        }
        internal Fixture(Mode mode,int defenders,int attackers,int dh,int ah,int used=0,float advantage=1f,bool free=false,int capacity=2040)
        {
            simulatedCapacity=capacity;
            d=defenders;a=attackers;
            mission=Bare<Mission>();
            Put(mission,"<MissionTeamAIType>k__BackingField",mode);
            Put(mission,"<Teams>k__BackingField",Create(typeof(Mission.TeamCollection),mission));
            Put(mission,"_initialAgentCountPerSide",new int[2]);
            Put(mission,"_allAgents",Create(F(typeof(Mission),"_allAgents").FieldType,simulatedCapacity));
            for(int i=0;i<used;i++)mission.AllAgents.Add(null);
            logic=Bare<Logic>();
            Put(logic,"<Mission>k__BackingField",mission);
            Put(logic,"_battleSize",mode==Mode.SallyOut?400:1000);
            Put(logic,"_numberOfTroopsInTotal",new int[2]);
            Put(logic,"_phases",new[]{new List<MissionSpawnPhase>(),new List<MissionSpawnPhase>()});
            Put(logic,"_sidesWhereSpawnOccured",new List<BattleSideEnum>());
            supplies=new[]{new Supply(d,dh),new Supply(a,ah)};
            sides=new Side[2];
            for(int i=0;i<2;i++)
            {
                sides[i]=(Side)Create(typeof(Side),logic,(BattleSideEnum)i,supplies[i],i==0,true);
                sides[i].SetSpawnWithHorses(mode!=Mode.Siege);
            }
            Put(logic,"_battleSideSpawnContexts",sides);
            if((mode==Mode.FieldBattle||mode==Mode.Siege)&&!free&&advantage==1f)
            {
                var ev=Bare<MapEvent>();
                Put(ev,"_sides",new[]{Force(d),Force(a)});
                object handler=mode==Mode.Siege?(object)Bare<SandBoxSiegeMissionSpawnHandler>():Bare<SandBoxBattleMissionSpawnHandler>();
                Put(handler,"_missionAgentSpawnLogic",logic);
                Put(handler,"_mapEvent",ev);
                Call(handler,"AfterStart");
                Assert(sides[0].TroopSpawnActive==(mode==Mode.FieldBattle)&&sides[1].TroopSpawnActive==sides[0].TroopSpawnActive,"sandbox start flags");
                return;
            }
            var policy=new MissionSpawnSettings(free?MissionSpawnSettings.InitialSpawnMethod.FreeAllocation:MissionSpawnSettings.InitialSpawnMethod.BattleSizeAllocating,
              MissionSpawnSettings.ReinforcementTimingMethod.GlobalTimer,MissionSpawnSettings.ReinforcementSpawnMethod.Wave,3,0.05f,0.166f,0.5f,0,0,0,advantage,0.75f);
            Call(logic,"InitWithSinglePhase",d,a,d,a,true,true,policy);
        }
        internal int Deployment(string name,bool verbose=true)
        {
            Call(logic,"CheckDeployment");
            var ds=logic.DefenderActivePhase;var ats=logic.AttackerActivePhase;
            int first=ds.InitialSpawnNumber,second=ats.InitialSpawnNumber;
            int seats=first+second;
            var horses=0;
            for(int s=0;s<2;s++)
            {
                var ctx=sides[s];
                var list=Read<List<IAgentOriginBase>>(ctx,"_reservedTroops");
                Assert(ctx.ReservedTroopsCount==(s==0?first:second)&&list.Count==supplies[s].allocated,"exact queue "+name);
                if(ctx.SpawnWithHorses)horses+=list.Count(o=>o.Troop.IsMounted);
            }
            Assert(first+ds.RemainingSpawnNumber==d&&second+ats.RemainingSpawnNumber==a,"no lost headcount "+name);
            Assert(first>0&&second>0&&seats<=logic.BattleSize,"side participation "+name);
            mounts=horses;
            Assert(seats+horses+logic.NumberOfAgents<=simulatedCapacity-Plan.Reserve,"capacity "+name);
            if(verbose)Console.WriteLine("PASS: {0}: {1}+{2} = {3} soldiers, {4} mounts, {5} other agents, {6} remaining troops",name,first,second,seats,horses,logic.NumberOfAgents,d+a-seats);
            Call(logic,"CheckDeployment");
            Assert(supplies[0].allocated==first&&supplies[1].allocated==second,"idempotent "+name);
            return seats;
        }
    }
    static void Cases()
    {
        Console.WriteLine("BEGIN STOCK REGRESSION: unless specified, simulated game capacity is 2040 here.");
        Assert(Preferences.FieldSize==3000&&Preferences.SiegeSize==3000,"3000 defaults");
        Assert(new Fixture(Mode.FieldBattle,2200,2200,0,0).Deployment("default field 3000")==2007,"default infantry allocation");
        Assert(new Fixture(Mode.Siege,2200,2200,0,0).Deployment("default siege 3000")==2008,"default siege allocation");
        // Retain coverage of existing profiles explicitly set to 2000.
        settings.FieldSize=2000;settings.SiegeSize=2000;
        var foot=new Fixture(Mode.FieldBattle,1600,1600,0,0);
        Assert(foot.logic.BattleSize==2000,"field hook not running "+foot.logic.BattleSize);
        Assert(foot.Deployment("field infantry")==2000,"2000 foot");
        var siege=new Fixture(Mode.Siege,1600,1900,100,100);
        Assert(siege.Deployment("siege dismounted")==2000,"2000 siege");
        var mixed=new Fixture(Mode.FieldBattle,2200,2200,50,50);
        int n=mixed.Deployment("half cavalry");
        Assert(n>=1334&&n<=1342,"mixed budget");
        var horse=new Fixture(Mode.FieldBattle,2300,2300,100,100);
        Assert(horse.Deployment("all cavalry")==1004,"horse budget");
        var skew=new Fixture(Mode.FieldBattle,4000,150,67,95,50);
        skew.Deployment("asymmetric");
        var service=new Fixture(Mode.Siege,1600,1600,0,0,0,1.25f);
        service.Deployment("defender bonus");
        Assert(service.logic.DefenderActivePhase.InitialSpawnNumber==1250,"siege advantage");
        settings.FieldSize=3000;settings.SiegeSize=10000;
        Assert(new Fixture(Mode.FieldBattle,2200,2200,0,0).Deployment("3000 target")>2000,"field above 2000");
        Assert(new Fixture(Mode.Siege,2200,2200,0,0).Deployment("10000 target")==2008,"siege cap");
        Assert(new Fixture(Mode.FieldBattle,2200,2200,100,100).Deployment("3000 mounted")==1004,"horse cap");
        settings.FieldSize=1375;settings.SiegeSize=721;
        Assert(new Fixture(Mode.FieldBattle,1400,1400,10,10).Deployment("custom field")==1375,"custom field");
        Assert(new Fixture(Mode.Siege,1200,1200,100,100).Deployment("custom siege")==721,"custom siege");
        Assert(foot.logic.BattleSize==2000,"settings do not mutate an existing battle");
        Assert(new Fixture(Mode.FieldBattle,30,39,100,0).Deployment("small battle")==69,"small");
        Assert(new Fixture(Mode.SallyOut,1200,1300,0,0).logic.BattleSize==400,"sally untouched");
        Assert(new Fixture(Mode.NavalBattle,1200,1300,0,0).logic.BattleSize==1000,"naval untouched");
        Assert(new Fixture(Mode.FieldBattle,1200,1300,0,0,0,1,true).logic.BattleSize==1000,"free allocation");
        settings.FieldSize=2000;settings.SiegeSize=2000;
        var random=new Random(27183);
        for(int i=0;i<160;i++)
        {
            int d=random.Next(1,3501),a=random.Next(1,3501);
            settings.FieldSize=random.Next(200,2001);
            int size=new Fixture(Mode.FieldBattle,d,a,random.Next(101),random.Next(101),random.Next(21)).Deployment("random "+i,false);
            Assert(size<=settings.FieldSize,"random target");
        }
        settings.FieldSize=2000;
    }
    // Managed scheduler tests ONLY. In this isolated test process the game's
    // managed capacity cache supplies an input to the scheduling algorithm.
    // No native agent slots or actual soldiers are allocated by these tests.
    static void SimulatedCapacityCases()
    {
        var cache=F(typeof(Logic),"_maxNumberOfAgentsForMissionCache");
        var previous=cache.GetValue(null);
        int originalField=settings.FieldSize,originalSiege=settings.SiegeSize;
        int start=checks;
        Console.WriteLine("BEGIN HYPOTHETICAL CAPACITY: managed reservations only. No native expansion or live agents tested.");
        try
        {
            settings.SiegeSize=3499;
            cache.SetValue(null,PoolFields.Capacity);
            var observed=new Fixture(Mode.Siege,759,2257,0,0,used:1,capacity:PoolFields.Capacity);
            Assert(observed.Deployment("siege live roster regression")==3016,"reported siege 3016 humans");
            Assert(observed.logic.DefenderActivePhase.InitialSpawnNumber==759&&
                observed.logic.AttackerActivePhase.InitialSpawnNumber==2257,"reported siege sides");
            foreach(int target in new[]{3000,5000})
            {
                // Use unequal field/siege targets so crossing the two settings
                // can never pass just because both happen to be equal.
                settings.FieldSize=target;
                settings.SiegeSize=target==3000?5000:3000;
                cache.SetValue(null,PoolFields.Capacity);
                var equal=new Fixture(Mode.FieldBattle,target/2,target/2,0,0,capacity:PoolFields.Capacity);
                int opening=equal.Deployment("equal rosters",false);
                Assert(opening==target && equal.logic.DefenderActivePhase.InitialSpawnNumber==target/2 &&
                    equal.logic.AttackerActivePhase.InitialSpawnNumber==target/2,"exact field opening");
                var equalSiege=new Fixture(Mode.Siege,settings.SiegeSize/2,settings.SiegeSize/2,100,100,capacity:PoolFields.Capacity);
                Assert(equalSiege.Deployment("equal siege rosters",false)==settings.SiegeSize &&
                    equalSiege.mounts==0,"exact siege opening");
                Console.WriteLine("SIMULATED exact opening, slots={0}, field={1}+{1}, siege={2}+{2}.",PoolFields.Capacity,target/2,settings.SiegeSize/2);
                foreach(int ratio in new[]{0,50,100})
                {
                    int neededHorses=target*ratio/100;
                    int occupied=17;
                    int slots=target+neededHorses+Plan.Reserve+occupied+8;
                    cache.SetValue(null,slots);
                    var field=new Fixture(Mode.FieldBattle,4000,4000,ratio,ratio,used:occupied,capacity:slots);
                    string label="field requested="+target+" cavalry="+ratio+"%";
                    int count=field.Deployment(label,false);
                    Assert(count==target&&field.mounts==neededHorses,"simulated "+label);
                    Assert(field.logic.NumberOfAgents==occupied,"simulated occupation");
                    Assert(field.logic.DefenderActivePhase.InitialSpawnNumber==target/2,"equal split");
                    Console.WriteLine("SIMULATED {0}: slots={1}, reserved soldiers={2}, mounts={3}, already occupied={4}",label,slots,count,field.mounts,occupied);
                }
                foreach(int slots in new[]{1200,2040,4096,8192,PoolFields.Capacity})
                {
                    cache.SetValue(null,slots);
                    var mounted=new Fixture(Mode.FieldBattle,4000,4000,100,100,capacity:slots);
                    int cap=slots-Plan.Reserve;
                    int riders=mounted.Deployment("rider fallback",false);
                    Assert(riders==Math.Min(target,cap/2)&&mounted.mounts==riders,"rider fallback");
                    var mixed=new Fixture(Mode.FieldBattle,4000,4000,50,50,capacity:slots);
                    int half=mixed.Deployment("mixed fallback",false);
                    Assert(half<=target&&half+mixed.mounts<=cap,"mixed cap");
                    Assert(half==target||cap-(half+mixed.mounts)<=1,"mixed capacity utilization");
                    var foot=new Fixture(Mode.FieldBattle,4000,4000,0,0,capacity:slots);
                    int n=foot.Deployment("infantry fallback",false);
                    Assert(n<=target&&n>=Math.Min(target,cap)-1&&foot.mounts==0,"infantry fallback");
                    var siege=new Fixture(Mode.Siege,4000,4000,100,100,capacity:slots);
                    int siegeCount=siege.Deployment("dismounted siege",false);
                    Assert(siegeCount==Math.Min(settings.SiegeSize,cap)&&siege.mounts==0,"independent dismounted siege");
                    Console.WriteLine("SIMULATED slots={0}, field requested={1}: infantry={2}, half cavalry={3}+{4} mounts, all cavalry={5}+{5} mounts. Siege requested={6}, dismounted={7}.",slots,target,n,half,mixed.mounts,riders,settings.SiegeSize,siegeCount);
                }
            }
        }
        finally
        {
            cache.SetValue(null,previous);
            settings.FieldSize=originalField;settings.SiegeSize=originalSiege;
        }
        Assert(Logic.MaxNumberOfAgentsForMission==(int)previous,"restore simulated capacity");
        Console.WriteLine("END HYPOTHETICAL CAPACITY: {0} checks. No native expansion or live agents tested.",checks-start);
    }
    // The headless mission has no on-map formations or 3D actors.
    // Run actual queue, quota and wave logic, stubbing those two engine steps.
    static bool SkipFormationAssignment(){return false;}
    static int physical;
    static bool Materialize(Side __instance,int __0,bool __1,ref int __result)
    {
        Assert(__0==1&&__1,"single reinforcement");
        var list=Read<List<IAgentOriginBase>>(__instance,"_reservedTroops");
        int slots=__instance.SpawnWithHorses&&list[0].Troop.IsMounted?2:1;
        list.RemoveAt(0);
        for(int j=0;j<slots;j++)Mission.Current.AllAgents.Add(null);
        Assert(Mission.Current.AllAgents.Count<=2040-Plan.Reserve,"reinforcement space");
        Put(__instance,"_numSpawnedTroops",Read<int>(__instance,"_numSpawnedTroops")+1);
        physical++;
        __result=1;return false;
    }
    static void Waves()
    {
        var test=new Fixture(Mode.FieldBattle,1100,1100,0,0);
        Assert(test.Deployment("wave test",false)==2000,"full infantry first");
        var missionPointer=F(typeof(Mission),"_current");
        var old=missionPointer.GetValue(null);
        var h=new HarmonyLib.Harmony("ygbs.tests.renderer");
        try
        {
            missionPointer.SetValue(null,test.mission);
            h.Patch(typeof(Side).GetMethod("ResetReinforcementSpawnedUnitCountsPerFormation",Any),prefix:new HarmonyLib.HarmonyMethod(typeof(Checks),"SkipFormationAssignment"));
            h.Patch(typeof(Side).GetMethod("SpawnTroops",Any),prefix:new HarmonyLib.HarmonyMethod(typeof(Checks),"Materialize"));
            var phases=new[]{test.logic.DefenderActivePhase,test.logic.AttackerActivePhase};
            for(int i=0;i<2;i++)
            {
                var ctx=test.sides[i];
                Read<List<IAgentOriginBase>>(ctx,"_reservedTroops").Clear();
                Put(ctx,"_numSpawnedTroops",1000);
                Call(phases[i],"OnInitialTroopsSpawned");
                phases[i].NumberActiveTroops=500;
                test.supplies[i].losses=500;
                // Horse-heavy reserves after a first wave of foot soldiers.
                var rider=Make(true);
                for(int j=1000;j<1100;j++)test.supplies[i].pool[j]=rider;
                Assert((bool)Call(ctx,"CheckReinforcementBatch"),"wave is active");
                Assert(ctx.ReservedTroopsCount==100&&ctx.ReinforcementQuotaRequirement==200,"queue includes mount cost");
            }
            // Simulate additional agents and unmounted horses holding slots.
            for(int i=0;i<2007;i++)test.mission.AllAgents.Add(null);
            Assert(!(bool)Call(test.logic,"CheckMinimumBatchQuotaRequirement"),"one slot cannot fit a rider");
            Assert(test.sides[0].TryReinforcementSpawn()==0&&physical==0,"no extra rider at boundary");
            test.mission.AllAgents.RemoveAt(2006);
            Assert((bool)Call(test.logic,"CheckMinimumBatchQuotaRequirement"),"allow a partial wave");
            Call(test.logic,"CheckReinforcementSpawn");
            Assert(physical==1&&test.logic.NumberOfAgents==2008&&phases.Sum(x=>x.RemainingSpawnNumber)==199,"admit one rider at boundary");
            Call(test.logic,"CheckReinforcementSpawn");
            Assert(physical==1,"no double admission");
            test.mission.AllAgents.RemoveRange(1002,1006);
            for(int i=0;i<110;i++)Call(test.logic,"CheckReinforcementSpawn");
            Assert(physical==200&&phases.All(x=>x.RemainingSpawnNumber==0),"wave completed without dropping reserves");
            Assert(test.sides.All(x=>x.ReservedTroopsCount==0&&x.NumberOfActiveTroops==600),"both sides received their riders");
            phases[0].NumberActiveTroops=600;phases[1].NumberActiveTroops=600;
            phases[1].RemainingSpawnNumber=1800;
            var rebalance=Assembly.Load("YiGu.ThreeKingdoms").GetType("YiGu.ThreeKingdoms.Modules.LZ201Reinforcements.ReinforcementMissionLogic",true).GetMethod("RebalanceFieldSize",Any);
            rebalance.Invoke(null,new object[]{test.logic});
            Assert(phases.Sum(x=>x.InitialSpawnedNumber)==2000&&phases[0].InitialSpawnedNumber==500,"YiGu reinforcement rebalance");
            Console.WriteLine("PASS: real YiGu field rebalancing, 200 cavalry reinforcements, stall at one slot and resume at two. Formation assignment and physical agent creation simulated.");
        }
        finally{missionPointer.SetValue(null,old);h.UnpatchAll("ygbs.tests.renderer");}
    }
    static bool Language(ref string __result){__result="en";return false;}
    internal static void Run(string[] dirs)
    {
        typeof(GenericServiceProvider).GetField("GlobalServiceProvider",Any).SetValue(null,new SettingsChecks.Services());
        var provider=new SettingsChecks.Provider();
        typeof(BaseSettingsProvider).GetProperty("Instance",Any).SetValue(null,provider,null);
        provider.Current=settings=new BattleSizeSettings();
        // 2040 is the native capacity in 1.4.8.119303, unavailable without the game engine.
        F(typeof(Logic),"_maxNumberOfAgentsForMissionCache").SetValue(null,2040);
        GuardChecks.CheckModule(dirs,false);
        PoolChecks.Run(dirs[1]);
        CheckLive.Run();
        var fixture=new HarmonyLib.Harmony("ygbs.tests.language");
        fixture.Patch(typeof(TaleWorlds.Engine.Utilities).GetMethod("GetSystemLanguage",Any),prefix:new HarmonyLib.HarmonyMethod(typeof(Checks),"Language"));
        F(typeof(BannerlordConfig),"<ReinforcementWaveCount>k__BackingField").SetValue(null,3);
        fixture.UnpatchAll("ygbs.tests.language");
        try{Cases();SimulatedCapacityCases();Waves();}
        finally{Integration.Remove();}
        Assert(!Integration.Intact(),"cleanup");
        Console.WriteLine("PASS: "+checks+" assertions, simulated rosters, actual managed Init/CheckDeployment. No rendered battle.");
    }
}
