using System;
using TaleWorlds.Core;
using TaleWorlds.MountAndBlade;

namespace JustPoints
{
    public class JustPointsMissionBehavior : MissionBehavior
    {
        private readonly JustPointsSubModule _subModule;

        public JustPointsMissionBehavior(JustPointsSubModule subModule)
        {
            _subModule = subModule;
        }

        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        public override void OnAgentRemoved(Agent affectedAgent, Agent affectorAgent,
            AgentState agentState, KillingBlow killingBlow)
        {
            try
            {
                base.OnAgentRemoved(affectedAgent, affectorAgent, agentState, killingBlow);
                _subModule?.OnAgentRemovedInternal(affectedAgent, affectorAgent, agentState, killingBlow);
            }
            catch (Exception ex)
            {
                JustPointsLogger.Error("JustPointsMissionBehavior.OnAgentRemoved", ex);
            }
        }
    }
}
