using HarmonyLib;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.GameActions;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Runs;
using SingleDog.Controllers;
using SingleDog.Util;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace SingleDog.Patches;

[HarmonyPatch]
public static class ActTransitionPatches
{
    [HarmonyPatch(typeof(ActChangeSynchronizer), nameof(ActChangeSynchronizer.IsWaitingForOtherPlayers))]
    [HarmonyPrefix]
    public static void BeforeIsWaitingForOtherPlayers()
    {
        LocalPlayerContextHelper.TrySyncLocalContextToTrueLocalPlayer("[ActTransition] before IsWaitingForOtherPlayers");
    }

    [HarmonyPatch(typeof(ActChangeSynchronizer), nameof(ActChangeSynchronizer.IsWaitingForOtherPlayers))]
    [HarmonyPostfix]
    public static void AfterIsWaitingForOtherPlayers(ref bool __result)
    {
        if (IsSingleDogSquadRun())
        {
            __result = false;
        }
    }

    [HarmonyPatch(typeof(ActChangeSynchronizer), nameof(ActChangeSynchronizer.SetLocalPlayerReady))]
    [HarmonyPrefix]
    public static bool BeforeSetLocalPlayerReady(ActChangeSynchronizer __instance)
    {
        LocalPlayerContextHelper.TrySyncLocalContextToTrueLocalPlayer("[ActTransition] before SetLocalPlayerReady");
        if (!IsSingleDogSquadRun())
        {
            return true;
        }

        try
        {
            List<Player> players = ResolveRunPlayers(__instance);
            if (players.Count == 0)
            {
                return true;
            }

            RunManager? runManager = RunManager.Instance;
            foreach (Player player in players)
            {
                runManager.ActionQueueSynchronizer.RequestEnqueue(new VoteToMoveToNextActAction(player));
            }

            SingleDog.MainFile.Logger.Info($"[ActTransition] enqueued next-act votes for whole squad, players={players.Count}");
            return false;
        }
        catch (Exception ex)
        {
            SingleDog.MainFile.Logger.Warn($"[ActTransition] failed to enqueue whole squad next-act votes: {ex.Message}");
            return true;
        }
    }

    [HarmonyPatch(typeof(ActChangeSynchronizer), nameof(ActChangeSynchronizer.OnPlayerReady))]
    [HarmonyPrefix]
    public static void BeforeOnPlayerReady()
    {
        LocalPlayerContextHelper.TrySyncLocalContextToTrueLocalPlayer("[ActTransition] before OnPlayerReady");
    }

    private static bool IsSingleDogSquadRun()
    {
        return SquadController.Instance.SquadMembers.Count > 1;
    }

    private static List<Player> ResolveRunPlayers(ActChangeSynchronizer synchronizer)
    {
        FieldInfo? runStateField = typeof(ActChangeSynchronizer).GetField("_runState", BindingFlags.Instance | BindingFlags.NonPublic);
        object? runState = runStateField?.GetValue(synchronizer);
        if (runState == null)
        {
            return new List<Player>();
        }

        PropertyInfo? playersProperty = runState.GetType().GetProperty("Players", BindingFlags.Instance | BindingFlags.Public);
        if (playersProperty?.GetValue(runState) is IEnumerable<Player> players)
        {
            return players.ToList();
        }

        return new List<Player>();
    }
}
