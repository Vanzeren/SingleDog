using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Rewards;
using SingleDog.Controllers;
using System.Collections.Generic;

namespace SingleDog.Policies;

internal static class GoldDistributionPolicy
{
    private static readonly HashSet<Reward> SharedCombatGoldRewards = new();

    public static void MarkCombatGoldRewardsForSharing(IEnumerable<Reward> rewards)
    {
        foreach (var reward in rewards)
        {
            if (reward is GoldReward)
            {
                SharedCombatGoldRewards.Add(reward);
            }
        }
    }

    public static bool ShouldShareCombatGold(Reward reward)
    {
        // 方案A：每个角色独立领取自己的金币，不再共享
        return false;
    }

    public static bool ShouldSyncGoldAcrossSquad(Player sourcePlayer, Player targetPlayer)
    {
        return SquadController.Instance.SquadMembers.Count > 1
            && sourcePlayer.NetId != targetPlayer.NetId;
    }

    public static void ConsumeSharedCombatGoldMarker(Reward reward)
    {
        SharedCombatGoldRewards.Remove(reward);
    }
}
