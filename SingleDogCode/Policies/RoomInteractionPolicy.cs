using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using SingleDog.Controllers;

namespace SingleDog.Policies;

internal static class RoomInteractionPolicy
{
    public static bool ShouldRebuildMerchantRoomPerCharacter()
    {
        return SquadController.Instance.SquadMembers.Count > 1;
    }

    public static bool ShouldRebuildRestSiteRoomPerCharacter()
    {
        return SquadController.Instance.SquadMembers.Count > 1;
    }

    public static bool ShouldRefreshTreasureRoomPerCharacter(bool isRelicCollectionOpen)
    {
        return SquadController.Instance.SquadMembers.Count > 1 && isRelicCollectionOpen;
    }

    public static bool ShouldUseManualTreasureVoting()
    {
        return SquadController.Instance.SquadMembers.Count > 1
            && RunManager.Instance != null
            && RunManager.Instance.IsSinglePlayerOrFakeMultiplayer;
    }

    public static bool IsPerCharacterCombatRewardRoom(AbstractRoom room)
    {
        return room is CombatRoom && SquadController.Instance.SquadMembers.Count > 1;
    }
}
