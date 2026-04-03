using HarmonyLib;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Nodes.Screens;
using MegaCrit.Sts2.Core.Rewards;
using MegaCrit.Sts2.Core.Rooms;
using SingleDog.Controllers;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;

namespace SingleDog.Patches;

[HarmonyPatch]
public static class CombatRewardOfferPatch
{
    [HarmonyTargetMethod]
    public static MethodBase? TargetMethod()
    {
        return typeof(RewardsCmd).GetMethod("OfferForRoomEnd", BindingFlags.Public | BindingFlags.Static);
    }

    [HarmonyPrefix]
    public static bool Prefix(Player player, AbstractRoom room, ref Task __result)
    {
        if (room is not CombatRoom combatRoom)
        {
            return true;
        }

        if (SquadController.Instance.SquadMembers.Count <= 1)
        {
            return true;
        }

        if (!LocalContext.IsMe(player))
        {
            return true;
        }

        __result = OfferSquadCombatRewards(player, combatRoom);
        return false;
    }

    private static async Task OfferSquadCombatRewards(Player localPlayer, CombatRoom room)
    {
        try
        {
            if (localPlayer.Creature.IsDead)
            {
                return;
            }

            NativePlayerSwitchBridge.EnsureSlotsBoundToRuntimePlayers();

            List<Player> orderedPlayers = ResolveOrderedSquadPlayers(localPlayer);
            if (orderedPlayers.Count == 0)
            {
                orderedPlayers.Add(localPlayer);
            }

            List<Reward> combinedRewards = new();
            foreach (var squadPlayer in orderedPlayers)
            {
                LocalContext.NetId = squadPlayer.NetId;
                NativePlayerSwitchBridge.TrySetLocalContextNetIdPublic(squadPlayer.NetId);

                List<Reward> rewards = await RewardsCmd.GenerateForRoomEndDebug(squadPlayer, room);
                await Hook.BeforeRewardsOffered(squadPlayer.RunState, squadPlayer, rewards);

                if (squadPlayer.NetId == localPlayer.NetId)
                {
                    combinedRewards.AddRange(rewards);
                }
                else
                {
                    combinedRewards.AddRange(FilterAdditionalSquadRewards(rewards, squadPlayer));
                }
            }

            NRewardsScreen rewardsScreen = NRewardsScreen.ShowScreen(isTerminal: true, localPlayer.RunState);
            rewardsScreen.SetRewards(combinedRewards);
            await rewardsScreen.ClosedTask;
        }
        finally
        {
            ResyncToActiveSquadCharacter();
        }
    }

    private static List<Player> ResolveOrderedSquadPlayers(Player fallbackPlayer)
    {
        var byNetId = fallbackPlayer.RunState.Players.ToDictionary(p => p.NetId, p => p);
        List<Player> result = new();

        foreach (var slot in SquadController.Instance.SquadMembers)
        {
            Player? player = slot.PlayerInstance as Player;
            if (player != null)
            {
                if (!result.Contains(player))
                {
                    result.Add(player);
                }

                continue;
            }

            if (slot.RuntimeNetId != 0 && byNetId.TryGetValue(slot.RuntimeNetId, out var mapped))
            {
                result.Add(mapped);
            }
        }

        if (!result.Contains(fallbackPlayer))
        {
            result.Add(fallbackPlayer);
        }

        return result.Distinct().ToList();
    }

    private static IEnumerable<Reward> FilterAdditionalSquadRewards(IEnumerable<Reward> rewards, Player owner)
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

    private static void ResyncToActiveSquadCharacter()
    {
        try
        {
            int activeIndex = SquadController.Instance.ActiveCharacterIndex;
            var activeCharacter = SquadController.Instance.ActiveCharacter;
            if (activeCharacter == null)
            {
                return;
            }

            if (activeCharacter.RuntimeNetId != 0)
            {
                LocalContext.NetId = activeCharacter.RuntimeNetId;
                NativePlayerSwitchBridge.TrySetLocalContextNetIdPublic(activeCharacter.RuntimeNetId);
            }

            NativePlayerSwitchBridge.SwitchToSquadIndex(activeIndex);
        }
        catch (Exception ex)
        {
            SingleDog.MainFile.Logger.Warn($"[SquadRewards] failed to resync active character after rewards: {ex.Message}");
        }
    }
}

[HarmonyPatch]
public static class RewardSelectContextPatch
{
    [HarmonyTargetMethods]
    public static IEnumerable<MethodBase> TargetMethods()
    {
        yield return AccessTools.Method(typeof(CardReward), "OnSelect");
        yield return AccessTools.Method(typeof(SpecialCardReward), "OnSelect");
        yield return AccessTools.Method(typeof(CardRemovalReward), "OnSelect");
        yield return AccessTools.Method(typeof(RelicReward), "OnSelect");
        yield return AccessTools.Method(typeof(PotionReward), "OnSelect");
    }

    [HarmonyPrefix]
    public static void Prefix(Reward __instance)
    {
        RewardContextSyncHelper.SyncToRewardOwner(__instance);
    }
}

[HarmonyPatch]
public static class RewardSkipContextPatch
{
    [HarmonyTargetMethods]
    public static IEnumerable<MethodBase> TargetMethods()
    {
        yield return AccessTools.Method(typeof(CardReward), nameof(CardReward.OnSkipped));
        yield return AccessTools.Method(typeof(SpecialCardReward), nameof(SpecialCardReward.OnSkipped));
        yield return AccessTools.Method(typeof(RelicReward), nameof(RelicReward.OnSkipped));
        yield return AccessTools.Method(typeof(PotionReward), nameof(PotionReward.OnSkipped));
    }

    [HarmonyPrefix]
    public static void Prefix(Reward __instance)
    {
        RewardContextSyncHelper.SyncToRewardOwner(__instance);
    }
}

internal static class RewardContextSyncHelper
{
    public static void SyncToRewardOwner(Reward reward)
    {
        try
        {
            if (!ShouldSyncForReward(reward))
            {
                return;
            }

            ulong targetNetId = reward.Player.NetId;
            LocalContext.NetId = targetNetId;
            NativePlayerSwitchBridge.TrySetLocalContextNetIdPublic(targetNetId);

            int slotIndex = FindSquadSlotIndex(targetNetId);
            if (slotIndex >= 0 && slotIndex != SquadController.Instance.ActiveCharacterIndex)
            {
                SquadController.Instance.SwitchToCharacter(slotIndex);
                NativePlayerSwitchBridge.SwitchToSquadIndex(slotIndex);
            }
        }
        catch (Exception ex)
        {
            SingleDog.MainFile.Logger.Warn($"[SquadRewards] reward context sync failed: {ex.Message}");
        }
    }

    private static bool ShouldSyncForReward(Reward reward)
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

    private static int FindSquadSlotIndex(ulong netId)
    {
        for (int i = 0; i < SquadController.Instance.SquadMembers.Count; i++)
        {
            var slot = SquadController.Instance.SquadMembers[i];
            if (slot.RuntimeNetId == netId)
            {
                return i;
            }

            if (slot.PlayerInstance is Player player && player.NetId == netId)
            {
                return i;
            }
        }

        return -1;
    }
}
