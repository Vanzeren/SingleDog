using System;
using System.Collections.Generic;

namespace SingleDog.Util;

internal static class CharacterRosterHelper
{
    public static IReadOnlyList<string> SupportedClasses { get; } = new[]
    {
        "Ironclad",
        "Silent",
        "Defect",
        "Regent",
        "Necrobinder"
    };

    public static string NormalizeClassName(string characterClass)
    {
        return characterClass.Trim().ToLowerInvariant() switch
        {
            "ironclad" => "Ironclad",
            "silent" => "Silent",
            "defect" => "Defect",
            "regent" => "Regent",
            "necrobinder" => "Necrobinder",
            _ => "Ironclad"
        };
    }

    public static int GetStartingHp(string characterClass)
    {
        return NormalizeClassName(characterClass) switch
        {
            "Ironclad" => 80,
            "Silent" => 70,
            "Defect" => 75,
            "Regent" => 75,
            "Necrobinder" => 66,
            _ => 80
        };
    }
}
