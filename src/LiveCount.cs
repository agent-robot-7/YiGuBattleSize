using System;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace YiGuBattleSize
{
    // Independent observer. No troop supplier, roster, deployment quota or
    // reinforcement totals participate in the simultaneous-human count.
    internal sealed class LiveCount : MissionLogic
    {
        internal struct Snapshot
        {
            internal int Attackers, Defenders, Mounts, All;
            internal int Humans { get { return Attackers + Defenders; } }

            internal void Add(AgentFlag flags, BattleSideEnum side)
            {
                if ((flags & AgentFlag.IsHumanoid) != 0)
                {
                    if (side == BattleSideEnum.Attacker) Attackers++;
                    else if (side == BattleSideEnum.Defender) Defenders++;
                }
                else if ((flags & AgentFlag.Mountable) != 0) Mounts++;
            }

            public override string ToString()
            {
                return "humans=" + Humans + " attackers=" + Attackers +
                       " defenders=" + Defenders + " activeMounts=" + Mounts +
                       " allAgents=" + All;
            }
        }

        // A peak always retains a single sample, never maxima from different frames.
        internal static int Observe(ref Snapshot peak, Snapshot current)
        {
            int previous = peak.Humans;
            if (current.Humans <= previous) return 0;
            peak = current;
            int mask = previous < 3000 && current.Humans >= 3000 ? 1 : 0;
            if (previous < 5000 && current.Humans >= 5000) mask |= 2;
            return mask;
        }

        private Snapshot peak, last;
        private bool started, finished, dirty = true;
        private int previousActive = -1;
        private float elapsed;
        private string kind;

        // Coalesce births and side changes within a frame, including replacements
        // where the number of active agents remains constant.
        public override void OnAgentBuild(Agent agent, Banner banner) { dirty = true; }
        public override void OnAgentTeamChanged(Team oldTeam, Team newTeam, Agent agent) { dirty = true; }

        public override void OnMissionTick(float dt)
        {
            if (finished) return;
            var mission = Mission;
            if (mission == null || mission.Mode != MissionMode.Battle ||
                (!mission.IsFieldBattle && !mission.IsSiegeBattle) ||
                GameNetwork.IsMultiplayerOrReplay || mission.Agents == null) return;
            elapsed += dt;
            int now = mission.Agents.Count;
            bool growing = now > previousActive;
            previousActive = now;
            // With no new agents or side changes, kills cannot raise the peak.
            // A periodic full recount also covers scripted state transitions.
            if (now == 0 || (!dirty && !growing && elapsed < 0.5f)) return;
            dirty = false;
            elapsed = 0f;
            Sample(mission, true);
        }

        private void Sample(Mission mission, bool notify)
        {
            try
            {
                var active = mission.Agents;
                if (active == null || mission.AllAgents == null) return;
                var current = new Snapshot { All = mission.AllAgents.Count };
                for (int i = 0; i < active.Count; i++)
                {
                    var a = active[i];
                    if (a == null || !a.IsActive()) continue;
                    var team = a.Team;
                    current.Add(a.GetAgentFlags(), team == null ? BattleSideEnum.None : team.Side);
                }
                if (!started && current.Humans == 0) return;
                last = current;
                int crossed = Observe(ref peak, current);
                if (!started)
                {
                    started = true;
                    kind = mission.IsSiegeBattle ? "siege" : "field";
                    Report("start");
                }
                if ((crossed & 1) != 0) Report("first-3000");
                if ((crossed & 2) != 0) Report("first-5000");
                if (notify && crossed != 0)
                {
                    try
                    {
                        InformationManager.DisplayMessage(new InformationMessage(
                            "战场人数｜双方在场 " + current.Humans + " 人，攻方 " + current.Attackers +
                            "，守方 " + current.Defenders + "，另有坐骑 " + current.Mounts + " 匹。"));
                    }
                    catch (Exception) { /* Logging remains active even without a UI. */ }
                }
            }
            catch (Exception ex)
            {
                finished = true;
                Integration.Log("LiveCount disabled for this mission: " + ex.GetType().Name);
            }
        }

        private void Report(string stage)
        {
            Integration.Log("LiveCount " + kind + " " + stage + " " + last +
                            " peakFrame={" + peak + "}");
        }

        private void Finish()
        {
            if (finished || !started) return;
            finished = true;
            Report("end");
        }

        public override void OnBattleEnded()
        {
            if (!finished && started && Mission != null) Sample(Mission, false);
            Finish();
        }

        protected override void OnEndMission()
        {
            // On abort or retreat the battle result callback is not guaranteed.
            // Use the last valid gameplay frame during scene shutdown.
            Finish();
        }
    }
}
