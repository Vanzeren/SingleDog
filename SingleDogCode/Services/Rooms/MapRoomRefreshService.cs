using Godot;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Merchant;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.RestSite;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using SingleDog.Controllers;
using SingleDog.Policies;
using SingleDog.Services;
using SingleDog.Util;
using System;
using System.Collections.Generic;
using System.Reflection;

namespace SingleDog.Services;

internal static class MapRoomRefreshService
{
    private static readonly Dictionary<ulong, MerchantInventory> MerchantInventoryByPlayer = new();
    private static MerchantRoom? CachedMerchantRoom;

    public static void RebuildMerchantRoomForActivePlayer()
    {
        if (!RoomInteractionPolicy.ShouldRebuildMerchantRoomPerCharacter())
        {
            return;
        }

        try
        {
            if (NRun.Instance?.MerchantRoom is not NMerchantRoom currentRoom)
            {
                return;
            }

            var room = currentRoom.Room;
            var players = room?.Inventory?.Player?.RunState?.Players;
            if (room == null || players == null)
            {
                return;
            }

            EnsureMerchantCacheBoundToCurrentRoom(room);

            bool reopenInventory = currentRoom.Inventory?.IsOpen == true;
            var activePlayer = SquadPlayerResolverService.ResolveActiveRunPlayer(players);
            if (activePlayer == null)
            {
                return;
            }

            LocalContext.NetId = activePlayer.NetId;
            NativePlayerSwitchBridge.TrySetLocalContextNetIdPublic(activePlayer.NetId);

            CacheCurrentMerchantInventory(room);

            if (!MerchantInventoryByPlayer.TryGetValue(activePlayer.NetId, out MerchantInventory? rebuiltInventory))
            {
                rebuiltInventory = MerchantInventory.CreateForNormalMerchant(activePlayer);
                MerchantInventoryByPlayer[activePlayer.NetId] = rebuiltInventory;
            }

            PropertyInfo? inventoryProperty = room.GetType().GetProperty("Inventory", BindingFlags.Public | BindingFlags.Instance);
            inventoryProperty?.SetValue(room, rebuiltInventory);

            NMerchantRoom? rebuiltRoom = NMerchantRoom.Create(room, players);
            if (rebuiltRoom == null)
            {
                return;
            }

            NRun.Instance.SetCurrentRoom(rebuiltRoom);
            if (reopenInventory)
            {
                rebuiltRoom.CallDeferred(nameof(NMerchantRoom.OpenInventory));
            }

            SingleDog.MainFile.Logger.Info("[MapSwitch] merchant room rebuilt for active squad character.");
        }
        catch (Exception ex)
        {
            SingleDog.MainFile.Logger.Warn($"[MapSwitch] merchant room rebuild failed: {ex.Message}");
        }
    }

    public static void RebuildRestSiteRoomForActivePlayer()
    {
        if (!RoomInteractionPolicy.ShouldRebuildRestSiteRoomPerCharacter())
        {
            return;
        }

        try
        {
            if (NRun.Instance?.RestSiteRoom is not NRestSiteRoom currentRoom)
            {
                return;
            }

            var room = currentRoom.GetType().GetField("_room", BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(currentRoom) as RestSiteRoom;
            var runState = currentRoom.GetType().GetField("_runState", BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(currentRoom) as IRunState;
            var players = runState?.Players;
            if (room == null || runState == null || players == null)
            {
                return;
            }

            var activePlayer = SquadPlayerResolverService.ResolveActiveRunPlayer(players);
            if (activePlayer == null)
            {
                return;
            }

            LocalContext.NetId = activePlayer.NetId;
            NativePlayerSwitchBridge.TrySetLocalContextNetIdPublic(activePlayer.NetId);

            NRestSiteRoom? rebuiltRoom = NRestSiteRoom.Create(room, runState);
            if (rebuiltRoom == null)
            {
                return;
            }

            NRun.Instance.SetCurrentRoom(rebuiltRoom);
            SingleDog.MainFile.Logger.Info("[MapSwitch] rest site room rebuilt for active squad character.");
        }
        catch (Exception ex)
        {
            SingleDog.MainFile.Logger.Warn($"[MapSwitch] rest site room rebuild failed: {ex.Message}");
        }
    }

    public static void RefreshTreasureRoomForActivePlayer(Node treasureRoomNode)
    {
        try
        {
            var runState = treasureRoomNode.GetType().GetField("_runState", BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(treasureRoomNode) as IRunState;
            if (runState == null)
            {
                return;
            }

            Player? activePlayer = SquadPlayerResolverService.ResolveActiveRunPlayer(runState.Players);
            if (activePlayer == null)
            {
                return;
            }

            LocalContext.NetId = activePlayer.NetId;
            NativePlayerSwitchBridge.TrySetLocalContextNetIdPublic(activePlayer.NetId);

            object? relicCollection = treasureRoomNode.GetType().GetField("_relicCollection", BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(treasureRoomNode);
            if (relicCollection == null)
            {
                return;
            }

            bool isRelicCollectionOpen = treasureRoomNode.GetType().GetField("_isRelicCollectionOpen", BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(treasureRoomNode) as bool? == true;
            if (!RoomInteractionPolicy.ShouldRefreshTreasureRoomPerCharacter(isRelicCollectionOpen))
            {
                return;
            }

            relicCollection.GetType().GetMethod("InitializeRelics", BindingFlags.Public | BindingFlags.Instance)?.Invoke(relicCollection, null);

            var activeScreenContextType = ReflectionHelper.FindType("MegaCrit.Sts2.Core.Nodes.Screens.ScreenContext.ActiveScreenContext", logFailures: false)
                ?? ReflectionHelper.FindType("MegaCrit.Sts2.Core.ScreenState.ActiveScreenContext", logFailures: false);
            var activeScreenContext = activeScreenContextType?.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static)?.GetValue(null);
            activeScreenContext?.GetType().GetMethod("Update", BindingFlags.Public | BindingFlags.Instance)?.Invoke(activeScreenContext, null);

            SingleDog.MainFile.Logger.Info($"[MapSwitch] treasure room vote view refreshed for slot={SquadController.Instance.ActiveCharacterIndex}");
        }
        catch (Exception ex)
        {
            SingleDog.MainFile.Logger.Warn($"[MapSwitch] treasure room refresh failed: {ex.Message}");
        }
    }

    private static void CacheCurrentMerchantInventory(MerchantRoom room)
    {
        MerchantInventory? inventory = room.Inventory;
        if (inventory?.Player == null)
        {
            return;
        }

        MerchantInventoryByPlayer[inventory.Player.NetId] = inventory;
    }

    private static void EnsureMerchantCacheBoundToCurrentRoom(MerchantRoom room)
    {
        if (ReferenceEquals(CachedMerchantRoom, room))
        {
            return;
        }

        CachedMerchantRoom = room;
        MerchantInventoryByPlayer.Clear();
        SingleDog.MainFile.Logger.Info("[MapSwitch] detected new merchant room; cleared per-player merchant inventory cache.");
    }
}
