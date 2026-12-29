using System;
using System.Collections.Generic;
using System.Reflection;
using TaleWorlds.Core;
using TaleWorlds.MountAndBlade;
using Logic=TaleWorlds.MountAndBlade.DefaultBattleMissionAgentSpawnLogic;
using Side=TaleWorlds.MountAndBlade.MissionBattleSideSpawnContext;

namespace YiGuBattleSize
{
    // One plan per mission. No global config table changes, no save data.
    internal sealed class Plan
    {
        internal const int Reserve=32; // player, scripted spawns, irregular equipment
        internal readonly int Budget,Limit;
        internal bool Started;
        readonly Logic logic;
        readonly float defenderShare;
        readonly Side[] sides;
        readonly List<IAgentOriginBase>[] troops;
        readonly Dictionary<BasicCharacterObject,bool> mounted=new Dictionary<BasicCharacterObject,bool>();
        bool warned;
        static readonly FieldInfo reserved=typeof(Side).GetField("_reservedTroops",BindingFlags.Instance|BindingFlags.NonPublic);
        internal static void Verify()
        {
            if(reserved==null||reserved.FieldType!=typeof(List<IAgentOriginBase>))throw new MissingFieldException("Reserved troops");
            Check(typeof(Logic),"_battleSize",typeof(int));
            Check(typeof(Logic),"_battleSideSpawnContexts",typeof(Side[]));
            Check(typeof(Side),"_spawnLogic",typeof(IBattleMissionAgentSpawnLogic));
        }
        static void Check(Type owner,string name,Type expected)
        {
            var field=owner.GetField(name,BindingFlags.Instance|BindingFlags.NonPublic);
            if(field==null||field.FieldType!=expected)throw new MissingFieldException(owner.FullName,name);
        }
        internal Plan(Logic instance,Side[] contexts,int requested,int capacity,MissionSpawnSettings rules)
        {
            logic=instance;sides=contexts;
            if(sides==null||sides.Length!=2||sides[0]==null||sides[1]==null)throw new InvalidOperationException("Missing battle sides");
            troops=new[]{(List<IAgentOriginBase>)reserved.GetValue(sides[0]),(List<IAgentOriginBase>)reserved.GetValue(sides[1])};
            if(troops[0]==null||troops[1]==null)throw new InvalidOperationException("Missing supplier queues");
            Budget=Math.Max(0,Math.Min(capacity,2040)-Reserve);
            Limit=Math.Min(Math.Max(Preferences.Minimum,Math.Min(Preferences.Maximum,requested)),Math.Max(0,Budget-logic.NumberOfAgents));
            int defenders=logic.DefenderActivePhase.InitialSpawnNumber;
            int attackers=logic.AttackerActivePhase.InitialSpawnNumber;
            float ratio=(float)defenders/(defenders+attackers)*rules.DefenderAdvantageFactor;
            defenderShare=Math.Max(1f-rules.MaximumBattleSideRatio,Math.Min(rules.MaximumBattleSideRatio,ratio));
        }
        internal void Warn(Exception e)
        {
            if(!warned){warned=true;Integration.Log("Using native reinforcement checks: "+e);}
        }
        int Cost(int side,int i)
        {
            if(!sides[side].SpawnWithHorses)return 1;
            try
            {
                var person=troops[side][i].Troop;
                if(person==null)return 2;
                bool horse;
                if(!mounted.TryGetValue(person,out horse))
                {
                    horse=person.IsMounted||person.HasMount();
                    if(!horse)
                    {
                        foreach(var gear in person.BattleEquipments)
                            if(gear!=null&&gear[EquipmentIndex.Horse].Item!=null){horse=true;break;}
                    }
                    mounted.Add(person,horse);
                }
                return horse?2:1;
            }
            catch{return 2;}
        }
        // Scale the game's chosen split, including YiGu's defender advantage.
        // Round for the smaller side and keep at least one combatant per active side.
        int Share(int seats,int defenders,int attackers)
        {
            if(attackers<=0)return Math.Min(seats,defenders);
            if(defenders<=0)return 0;
            if(seats>=defenders+attackers)return defenders;
            int d=defenderShare<0.5f?(int)Math.Ceiling(seats*defenderShare):
                seats-(int)Math.Ceiling(seats*(1f-defenderShare));
            // If the smaller army already fits, do not scale its numbers down again.
            return Math.Max(Math.Max(1,seats-attackers),Math.Min(Math.Min(seats-1,defenders),d));
        }
        static void Defer(MissionSpawnPhase phase,int take)
        {
            int delta=phase.InitialSpawnNumber-take;
            if(delta>0)
            {
                phase.RemainingSpawnNumber+=delta;
                phase.InitialSpawnNumber=take;
            }
        }
        void Apply(int d,int a,ref int size)
        {
            var first=logic.DefenderActivePhase;var second=logic.AttackerActivePhase;
            Defer(first,d);Defer(second,a);
            size=Math.Min(size,d+a);
            logic.Mission.SetBattleAgentCount(Math.Min(d,a));
        }
        internal void Conservative(ref int size)
        {
            var first=logic.DefenderActivePhase;var second=logic.AttackerActivePhase;
            if(first==null||second==null)return;
            int d=first.InitialSpawnNumber,a=second.InitialSpawnNumber;
            int n=Math.Min(d+a,Math.Max(2,(Budget-logic.NumberOfAgents)/2));
            int left=Share(n,d,a);
            Apply(left,n-left,ref size);
        }
        internal void Prepare(ref int size)
        {
            int d=logic.DefenderActivePhase.InitialSpawnNumber,a=logic.AttackerActivePhase.InitialSpawnNumber;
            int room=Budget-logic.NumberOfAgents;
            int need=d+a;
            if(need<=0||room<4){Conservative(ref size);return;}
            if(need+(sides[0].SpawnWithHorses?d:0)+(sides[1].SpawnWithHorses?a:0)<=room)return;

            // At CheckDeployment the stock supplier would reserve each side in
            // one call. Request only chunks that fit even if ALL are cavalry,
            // then inspect actual horse costs and give freed slots back. No
            // soldier is withdrawn just to sample it or discarded from a queue.
            int nd=0,na=0,spent=0;
            while(nd+na<need)
            {
                int seats=Math.Min(need,nd+na+(room-spent)/2);
                if(seats<=nd+na)break;
                int nextD=Share(seats,d,a),nextA=seats-nextD;
                Fill(0,nd,nextD,ref spent);
                Fill(1,na,nextA,ref spent);
                nd=nextD;na=nextA;
            }
            if(nd+na<need)Apply(nd,na,ref size);
            Integration.Log("Opening allocation "+nd+" + "+na+" troops, "+(spent-nd-na)+" mount slots, "+(need-nd-na)+" deferred");
        }
        void Fill(int side,int from,int to,ref int spent)
        {
            var ctx=sides[side];
            if(ctx.ReservedTroopsCount<to)ctx.ReserveTroops(to-ctx.ReservedTroopsCount);
            for(int i=from;i<to;i++)spent+=i<troops[side].Count?Cost(side,i):2;
        }
        internal bool CanSpawn(Side ctx)
        {
            int index=ctx==sides[0]?0:ctx==sides[1]?1:-1;
            if(index<0||!ctx.ReinforcementSpawnActive||!ctx.TroopSpawnActive||troops[index].Count==0)return true;
            if(sides[0].NumberOfActiveTroops+sides[1].NumberOfActiveTroops>=Limit)return false;
            return Budget-logic.NumberOfAgents>=Cost(index,0);
        }
        internal bool MayStartWave()
        {
            foreach(var s in sides)
                if(s.TroopSpawnActive&&s.HasSpawnableReinforcements&&CanSpawn(s))return true;
            return false;
        }
    }
}
