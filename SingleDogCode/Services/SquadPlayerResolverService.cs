using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Players;
using SingleDog.Controllers;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace SingleDog.Services;

internal static class SquadPlayerResolverService
{
    public static ulong? GetPlayerNetId(object? playerObj)
    {
        if (playerObj == null)
        {
            return null;
        }

        var type = playerObj.GetType();
        var property = type.GetProperty("NetId", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
            ?? type.GetProperty("Id", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        if (property?.GetValue(playerObj) is ulong propertyNetId)
        {
            return propertyNetId;
        }

        var field = type.GetField("netId", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
            ?? type.GetField("id", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        if (field?.GetValue(playerObj) is ulong fieldNetId)
        {
            return fieldNetId;
        }

        return null;
    }

    public static int FindSquadSlotIndex(ulong netId)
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

    public static int ResolveSlotByPlayerObject(object? playerObj)
    {
        if (playerObj == null)
        {
            return -1;
        }

        ulong? netId = GetPlayerNetId(playerObj);
        if (netId.HasValue)
        {
            int slotIndex = FindSquadSlotIndex(netId.Value);
            if (slotIndex >= 0)
            {
                return slotIndex;
            }
        }

        for (int i = 0; i < SquadController.Instance.SquadMembers.Count; i++)
        {
            if (ReferenceEquals(SquadController.Instance.SquadMembers[i].PlayerInstance, playerObj))
            {
                return i;
            }
        }

        return -1;
    }

    public static ulong? ResolveActiveSlotNetId()
    {
        var activeSlot = SquadController.Instance.ActiveCharacter;
        if (activeSlot == null)
        {
            return null;
        }

        if (activeSlot.RuntimeNetId != 0)
        {
            return activeSlot.RuntimeNetId;
        }

        return GetPlayerNetId(activeSlot.PlayerInstance);
    }

    public static Player? ResolveActiveRunPlayer(IReadOnlyList<Player> players)
    {
        ulong? targetNetId = ResolveActiveSlotNetId();
        if (targetNetId.HasValue)
        {
            foreach (var player in players)
            {
                if (player.NetId == targetNetId.Value)
                {
                    return player;
                }
            }
        }

        return LocalContext.GetMe(players);
    }

    public static List<Player> ResolveOrderedSquadPlayers(Player fallbackPlayer)
    {
        var byNetId = fallbackPlayer.RunState.Players.ToDictionary(player => player.NetId, player => player);
        List<Player> result = new();

        foreach (var slot in SquadController.Instance.SquadMembers)
        {
            if (slot.PlayerInstance is Player player)
            {
                if (!result.Contains(player))
                {
                    result.Add(player);
                }

                continue;
            }

            if (slot.RuntimeNetId != 0 && byNetId.TryGetValue(slot.RuntimeNetId, out var mappedPlayer))
            {
                result.Add(mappedPlayer);
            }
        }

        if (!result.Contains(fallbackPlayer))
        {
            result.Add(fallbackPlayer);
        }

        return result.Distinct().ToList();
    }
}
