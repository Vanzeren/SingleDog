using SingleDog.Controllers;
using SingleDog.Data;
using System.Collections.Generic;
using System.Linq;

namespace SingleDog.Policies;

internal static class CharacterSwitchPolicy
{
    public static bool CanSelectCharacter(CharacterSlot slot, bool requireCombatReady)
    {
        if (!slot.IsAlive)
        {
            return false;
        }

        if (requireCombatReady && slot.HasEndedTurn)
        {
            return false;
        }

        return true;
    }

    public static bool CanSwitchInCombatContext(bool cardPlayInProgress)
    {
        if (cardPlayInProgress)
        {
            return false;
        }

        var activeCharacter = SquadController.Instance.ActiveCharacter;
        return activeCharacter == null || !activeCharacter.HasEndedTurn;
    }

    public static bool CanContinueSquadTurn(IReadOnlyList<CharacterSlot> squadMembers)
    {
        return squadMembers.Any(slot => slot.IsAlive && !slot.HasEndedTurn);
    }

    public static bool AreAllAliveCharactersTurnEnded(IReadOnlyList<CharacterSlot> squadMembers)
    {
        var aliveCharacters = squadMembers.Where(member => member.IsAlive).ToList();
        return aliveCharacters.Count > 0 && aliveCharacters.All(member => member.HasEndedTurn);
    }
}
