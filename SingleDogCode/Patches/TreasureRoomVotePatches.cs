using HarmonyLib;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.GameActions;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Runs;
using SingleDog.Controllers;
using SingleDog.Policies;
using SingleDog.Services;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;

namespace SingleDog.Patches;

[HarmonyPatch]
public static class TreasureRoomVotePatches
{
    private static readonly Dictionary<TreasureRoomRelicSynchronizer, ulong> PredictedVoterBySynchronizer = new();

    [HarmonyPatch(typeof(TreasureRoomRelicSynchronizer), nameof(TreasureRoomRelicSynchronizer.BeginRelicPicking))]
    [HarmonyPostfix]
    public static void AfterBeginRelicPicking(TreasureRoomRelicSynchronizer __instance)
    {
        if (!ShouldUseManualTreasureVoting())
        {
            return;
        }

        try
        {
            PredictedVoterBySynchronizer.Remove(__instance);

            if (__instance.CurrentRelics == null || __instance.CurrentRelics.Count == 0)
            {
                return;
            }

            if (GetVotesList(__instance) is not IList votes)
            {
                return;
            }

            for (int i = 0; i < votes.Count; i++)
            {
                votes[i] = null;
            }

            SetPredictedVote(__instance, null);
            InvokeVotesChanged(__instance);
            SingleDog.MainFile.Logger.Info("[TreasureVotes] switched treasure voting to manual squad mode.");
        }
        catch (Exception ex)
        {
            SingleDog.MainFile.Logger.Warn($"[TreasureVotes] failed to prepare manual voting: {ex.Message}");
        }
    }

    [HarmonyPatch(typeof(TreasureRoomRelicSynchronizer), nameof(TreasureRoomRelicSynchronizer.PickRelicLocally))]
    [HarmonyPrefix]
    public static bool BeforePickRelicLocally(TreasureRoomRelicSynchronizer __instance, int index)
    {
        if (!ShouldUseManualTreasureVoting())
        {
            return true;
        }

        try
        {
            if (__instance.CurrentRelics == null)
            {
                throw new InvalidOperationException("Attempted to pick relic while relic picking is not active.");
            }

            object? playerCollectionObject = GetFieldValue(__instance, "_playerCollection");
            if (playerCollectionObject is not IPlayerCollection playerCollection)
            {
                return true;
            }

            Player? currentVotingPlayer = LocalContext.GetMe(playerCollection);
            if (currentVotingPlayer == null)
            {
                return true;
            }

            object? actionQueueSynchronizer = GetFieldValue(__instance, "_actionQueueSynchronizer");
            MethodInfo? requestEnqueue = actionQueueSynchronizer?.GetType().GetMethod("RequestEnqueue", BindingFlags.Public | BindingFlags.Instance);
            if (requestEnqueue == null)
            {
                return true;
            }

            PredictedVoterBySynchronizer[__instance] = currentVotingPlayer.NetId;
            SetPredictedVote(__instance, index);
            requestEnqueue.Invoke(actionQueueSynchronizer, new object[] { new PickRelicAction(currentVotingPlayer, index) });
            InvokeVotesChanged(__instance);

            SingleDog.MainFile.Logger.Info($"[TreasureVotes] queued vote for netId={currentVotingPlayer.NetId}, relicIndex={index}");
            return false;
        }
        catch (Exception ex)
        {
            SingleDog.MainFile.Logger.Warn($"[TreasureVotes] failed to queue manual treasure vote: {ex.Message}");
            return true;
        }
    }

    [HarmonyPatch(typeof(TreasureRoomRelicSynchronizer), nameof(TreasureRoomRelicSynchronizer.GetPlayerVote))]
    [HarmonyPrefix]
    public static bool BeforeGetPlayerVote(TreasureRoomRelicSynchronizer __instance, Player player, ref int? __result)
    {
        if (!ShouldUseManualTreasureVoting())
        {
            return true;
        }

        try
        {
            if (PredictedVoterBySynchronizer.TryGetValue(__instance, out ulong predictedVoterNetId)
                && predictedVoterNetId == player.NetId)
            {
                int? predictedVote = GetPredictedVote(__instance);
                if (predictedVote.HasValue)
                {
                    __result = predictedVote;
                    return false;
                }
            }
        }
        catch (Exception ex)
        {
            SingleDog.MainFile.Logger.Warn($"[TreasureVotes] failed to read predicted vote: {ex.Message}");
        }

        return true;
    }

    [HarmonyPatch(typeof(TreasureRoomRelicSynchronizer), nameof(TreasureRoomRelicSynchronizer.OnPicked))]
    [HarmonyPostfix]
    public static void AfterOnPicked(TreasureRoomRelicSynchronizer __instance, Player player)
    {
        if (!ShouldUseManualTreasureVoting())
        {
            return;
        }

        if (PredictedVoterBySynchronizer.TryGetValue(__instance, out ulong predictedVoterNetId)
            && predictedVoterNetId == player.NetId)
        {
            PredictedVoterBySynchronizer.Remove(__instance);
        }
    }

    private static bool ShouldUseManualTreasureVoting()
    {
        return RoomInteractionPolicy.ShouldUseManualTreasureVoting();
    }

    private static IList? GetVotesList(TreasureRoomRelicSynchronizer synchronizer)
    {
        return GetFieldValue(synchronizer, "_votes") as IList;
    }

    private static int? GetPredictedVote(TreasureRoomRelicSynchronizer synchronizer)
    {
        return GetFieldValue(synchronizer, "_predictedVote") as int?;
    }

    private static void SetPredictedVote(TreasureRoomRelicSynchronizer synchronizer, int? value)
    {
        FieldInfo? field = typeof(TreasureRoomRelicSynchronizer).GetField("_predictedVote", BindingFlags.Instance | BindingFlags.NonPublic);
        field?.SetValue(synchronizer, value);
    }

    private static void InvokeVotesChanged(TreasureRoomRelicSynchronizer synchronizer)
    {
        FieldInfo? field = typeof(TreasureRoomRelicSynchronizer).GetField("VotesChanged", BindingFlags.Instance | BindingFlags.NonPublic);
        if (field?.GetValue(synchronizer) is Action action)
        {
            action.Invoke();
        }
    }

    private static object? GetFieldValue(object instance, string fieldName)
    {
        FieldInfo? field = instance.GetType().GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic);
        return field?.GetValue(instance);
    }
}
