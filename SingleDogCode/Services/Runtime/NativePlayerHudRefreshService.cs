using SingleDog.Controllers;

namespace SingleDog.Services;

internal static class NativePlayerHudRefreshService
{
    public static void RefreshForActiveLocalPlayer(ulong playerId, int squadIndex)
    {
        NativePlayerSwitchBridge.TryRefreshHudForActiveLocalPlayer(playerId, squadIndex);
    }
}
