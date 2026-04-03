using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Rewards;
using MegaCrit.Sts2.Core.Rooms;
using SingleDog.Controllers;

namespace SingleDog.Policies;

internal static class GoldDistributionPolicy
{
    public static bool ShouldShareCombatGold(Reward reward)
    {
        return reward is GoldReward
            && reward.Player?.RunState?.CurrentRoom is CombatRoom
            && SquadController.Instance.SquadMembers.Count > 1;
    }

    public static bool ShouldSyncGoldAcrossSquad(Player sourcePlayer, Player targetPlayer)
    {
        return sourcePlayer.RunState?.CurrentRoom is CombatRoom
            && SquadController.Instance.SquadMembers.Count > 1
            && sourcePlayer.NetId != targetPlayer.NetId;
    }
}
