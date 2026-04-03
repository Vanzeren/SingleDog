using SingleDog.Controllers;

namespace SingleDog.Services;

internal static class NativePlayerCombatUiRefreshService
{
    public static void RefreshForActiveLocalPlayer(ulong playerId, int squadIndex)
    {
        NativePlayerSwitchBridge.TryRefreshCombatUiForActiveLocalPlayer(playerId, squadIndex);
    }
}
