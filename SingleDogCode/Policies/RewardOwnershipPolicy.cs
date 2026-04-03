using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Rewards;
using MegaCrit.Sts2.Core.Rooms;
using SingleDog.Controllers;
using SingleDog.Services;
using System.Collections.Generic;
using System.Linq;

namespace SingleDog.Policies;

internal static class RewardOwnershipPolicy
{
    public static bool ShouldOfferSquadCombatRewards(Player player, AbstractRoom room)
    {
        return RoomInteractionPolicy.IsPerCharacterCombatRewardRoom(room)
            && LocalContext.IsMe(player);
    }

    public static IEnumerable<Reward> FilterAdditionalSquadRewards(IEnumerable<Reward> rewards, Player owner)
    {
        foreach (var reward in rewards)
        {
            switch (reward)
            {
                case CardReward:
                case SpecialCardReward:
                case CardRemovalReward:
                case RelicReward:
                case PotionReward:
                case GoldReward:
                    yield return reward;
                    break;
                case LinkedRewardSet linked:
                {
                    List<Reward> nested = FilterAdditionalSquadRewards(linked.Rewards, owner).ToList();
                    if (nested.Count > 0)
                    {
                        yield return new LinkedRewardSet(nested, owner);
                    }

                    break;
                }
            }
        }
    }

    public static bool ShouldSyncContextToRewardOwner(Reward reward)
    {
        if (reward.Player?.RunState?.CurrentRoom is not CombatRoom)
        {
            return false;
        }

        return reward is CardReward
            || reward is SpecialCardReward
            || reward is CardRemovalReward
            || reward is RelicReward
            || reward is PotionReward;
    }

    public static int FindSquadSlotIndex(ulong netId)
    {
        return SquadPlayerResolverService.FindSquadSlotIndex(netId);
    }
}
