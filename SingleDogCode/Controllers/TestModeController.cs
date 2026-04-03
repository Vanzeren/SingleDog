namespace SingleDog.Controllers;

public static class TestModeController
{
    public static bool IsInstantWinEnabled { get; set; }

    public static void Reset()
    {
        IsInstantWinEnabled = false;
    }
}
