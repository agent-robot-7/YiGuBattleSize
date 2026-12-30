using System;
using TaleWorlds.Core;
using YiGuBattleSize;
using Frame=YiGuBattleSize.LiveCount.Snapshot;
internal static class CheckLive {
static int passed; static void Check(bool ok,string reason){if(!ok)throw new Exception(reason);passed++;}
    internal static void Run() {
        var a=new Frame{All=7000};
        for(int i=0;i<1499;i++)a.Add(AgentFlag.IsHumanoid,BattleSideEnum.Attacker);
        for(int i=0;i<1500;i++)a.Add(AgentFlag.IsHumanoid,BattleSideEnum.Defender);
        for(int i=0;i<3000;i++)a.Add(AgentFlag.Mountable,BattleSideEnum.None);
        a.Add(AgentFlag.IsHumanoid,BattleSideEnum.None);
        a.Add(0,BattleSideEnum.Attacker);
        Check(a.Humans==2999 && a.Mounts==3000 && a.All==7000,"exclude unassigned humans, nonhuman and horses");
        var peak=new Frame();
        Check(LiveCount.Observe(ref peak,a)==0 && peak.Humans==2999,"not all agents");
        a.Add(AgentFlag.IsHumanoid,BattleSideEnum.Attacker);
        Check(LiveCount.Observe(ref peak,a)==1 && peak.Humans==3000,"3000");
        Check(LiveCount.Observe(ref peak,a)==0,"3000 repeated");
        var reduced=new Frame{Attackers=2300,Defenders=300,All=7000};
        Check(LiveCount.Observe(ref peak,reduced)==0 && peak.Attackers==1500 && peak.Defenders==1500,"simultaneous not peak-sum");
        Check(LiveCount.Observe(ref peak,a)==0,"3000 re-crossed");
        var near=new Frame{Attackers=2750,Defenders=2249,All=7000,Mounts=2000};
        Check(LiveCount.Observe(ref peak,near)==0 && peak.Humans==4999,"4999");
        near.Add(AgentFlag.IsHumanoid,BattleSideEnum.Defender);
        Check(LiveCount.Observe(ref peak,near)==2 && peak.Humans==5000 && peak.Mounts==2000 && peak.All==7000,"5000");
        Check(LiveCount.Observe(ref peak,near)==0,"5000 repeated");
        var empty=new Frame();
        Check(LiveCount.Observe(ref empty,near)==3,"5000 opening frame");
        Check(LiveCount.Observe(ref peak,new Frame())==0 && peak.Humans==5000,"end of battle");
        Check(peak.ToString().Contains("humans=5000"),"diagnostic");
        Console.WriteLine("PASS: "+passed+" pure LiveCount snapshot checks, no engine.");
    }
}
