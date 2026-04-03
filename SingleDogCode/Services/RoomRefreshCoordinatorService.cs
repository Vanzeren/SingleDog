using Godot;
using System;

namespace SingleDog.Services;

internal static class RoomRefreshCoordinatorService
{
    public static void RefreshForActivePlayer(Node owner)
    {
        try
        {
            var root = owner.GetTree()?.Root;
            if (root == null)
            {
                return;
            }

            RefreshForActivePlayerFromRoot(root);
        }
        catch (Exception ex)
        {
            SingleDog.MainFile.Logger.Warn($"[RoomRefreshCoordinator] refresh failed: {ex.Message}");
        }
    }

    public static void RefreshForActivePlayerFromRoot(Node root)
    {
        var eventRoom = MapSwitchContextService.FindFirstNodeByTypeName(root, "NEventRoom");
        if (eventRoom != null)
        {
            MapEventRefreshService.RebindEventRoomToLocalEvent(eventRoom);
        }

        var merchantRoom = MapSwitchContextService.FindFirstNodeByTypeName(root, "NMerchantRoom");
        if (merchantRoom != null)
        {
            MapRoomRefreshService.RebuildMerchantRoomForActivePlayer();
        }

        var restSiteRoom = MapSwitchContextService.FindFirstNodeByTypeName(root, "NRestSiteRoom");
        if (restSiteRoom != null)
        {
            MapRoomRefreshService.RebuildRestSiteRoomForActivePlayer();
        }

        var treasureRoom = MapSwitchContextService.FindFirstNodeByTypeName(root, "NTreasureRoom");
        if (treasureRoom != null)
        {
            MapRoomRefreshService.RefreshTreasureRoomForActivePlayer(treasureRoom);
        }
    }
}
