using HarmonyLib;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Rewards;
using MegaCrit.Sts2.Core.Runs;
using SingleDog.Controllers;
using SingleDog.Policies;
using SingleDog.Services;
using System;
using System.Reflection;
using System.Threading.Tasks;

namespace SingleDog.Patches;

[HarmonyPatch(typeof(GoldReward), "OnSelect")]
public static class SharedCombatGoldRewardPatch
{
    [HarmonyPrefix]
    public static bool Prefix(GoldReward __instance, ref Task<bool> __result)
    {
        if (!GoldDistributionPolicy.ShouldShareCombatGold(__instance))
        {
            return true;
        }

        __result = SharedCombatGoldHelper.HandleCombatGoldRewardAsync(__instance);
        return false;
    }
}

internal static class SharedCombatGoldHelper
{
    private static readonly FieldInfo? WasGoldStolenBackField =
        typeof(GoldReward).GetField("_wasGoldStolenBack", BindingFlags.NonPublic | BindingFlags.Instance);

    private static bool _isSyncing;

    public static void ResetSyncState()
    {
        _isSyncing = false;
    }

    public static async Task<bool> HandleCombatGoldRewardAsync(GoldReward reward)
    {
        Player sourcePlayer = reward.Player;
        if (sourcePlayer == null)
        {
            return false;
        }

        try
        {
            GoldDistributionPolicy.ConsumeSharedCombatGoldMarker(reward);
            bool wasGoldStolenBack = WasGoldStolenBackField?.GetValue(reward) as bool? ?? false;

            // Let the reward owner process gold normally so their relic hooks still run.
            await PlayerCmd.GainGold(reward.Amount, sourcePlayer, wasGoldStolenBack);
            RunManager.Instance.RewardSynchronizer.SyncLocalObtainedGold(reward.Amount);

            // Combat gold is shared as a reward amount, not by flattening everyone's total gold.
            await GrantSharedCombatGoldToSquad(sourcePlayer, reward.Amount, wasGoldStolenBack);

            SingleDog.MainFile.Logger.Info($"[SharedCombatGold] granted shared combat gold from netId={sourcePlayer.NetId}, amount={reward.Amount}.");
            return true;
        }
        catch (Exception ex)
        {
            SingleDog.MainFile.Logger.Warn($"[SharedCombatGold] failed to handle combat gold reward: {ex.Message}");
            return false;
        }
    }

    private static async Task GrantSharedCombatGoldToSquad(Player sourcePlayer, int goldAmount, bool wasGoldStolenBack)
    {
        if (_isSyncing)
        {
            return;
        }

        try
        {
            _isSyncing = true;

            foreach (var slot in SquadController.Instance.SquadMembers)
            {
                if (slot.PlayerInstance is not Player squadPlayer)
                {
                    continue;
                }

                if (squadPlayer.NetId == sourcePlayer.NetId)
                {
                    continue;
                }

                if (GoldDistributionPolicy.ShouldSyncGoldAcrossSquad(sourcePlayer, squadPlayer))
                {
                    await PlayerCmd.GainGold(goldAmount, squadPlayer, wasGoldStolenBack);
                }
            }
        }
        finally
        {
            _isSyncing = false;
        }
    }
}
