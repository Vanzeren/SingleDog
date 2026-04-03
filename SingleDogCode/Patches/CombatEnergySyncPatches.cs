using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Players;
using SingleDog.Controllers;
using SingleDog.Services;
using System;
using System.Reflection;

namespace SingleDog.Patches;

[HarmonyPatch]
public static class CombatEnergySyncPatches
{
    [HarmonyTargetMethod]
    public static MethodBase? TargetMethod()
    {
        return AccessTools.PropertySetter(typeof(PlayerCombatState), nameof(PlayerCombatState.Energy));
    }

    [HarmonyPostfix]
    public static void Postfix(PlayerCombatState __instance)
    {
        try
        {
            if (!SquadController.Instance.IsInCombat)
            {
                return;
            }

            Player? player = AccessTools.Field(typeof(PlayerCombatState), "_player").GetValue(__instance) as Player;
            if (player == null)
            {
                return;
            }

            int slotIndex = SquadPlayerResolverService.FindSquadSlotIndex(player.NetId);
            if (slotIndex < 0)
            {
                return;
            }

            int actualEnergy = __instance.Energy;
            var slot = SquadController.Instance.SquadMembers[slotIndex];
            if (slot.CurrentEnergy == actualEnergy)
            {
                return;
            }

            slot.CurrentEnergy = actualEnergy;
            SingleDog.MainFile.Logger.Info($"[CombatEnergySync] slot={slotIndex}, netId={player.NetId}, energy={actualEnergy}");
        }
        catch (Exception ex)
        {
            SingleDog.MainFile.Logger.Warn($"[CombatEnergySync] failed: {ex.Message}");
        }
    }

}
