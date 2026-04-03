using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Runs;
using System;

namespace SingleDog.Util;

internal static class LocalPlayerContextHelper
{
    public static bool TrySyncLocalContextToTrueLocalPlayer(string tag)
    {
        try
        {
            ulong trueLocalNetId = RunManager.Instance.NetService.NetId;
            LocalContext.NetId = trueLocalNetId;
            SingleDog.MainFile.Logger.Info($"{tag}: LocalContext.NetId={trueLocalNetId}");
            return true;
        }
        catch (Exception ex)
        {
            SingleDog.MainFile.Logger.Warn($"{tag} failed: {ex.Message}");
            return false;
        }
    }
}
