using System;

namespace NextCraftLauncher.Core.Settings;

/// <summary>默认离线玩家名：随机单词 + 下划线 + 4 位随机数字，如 <c>falcon_4821</c>。</summary>
public static class DefaultPlayerNames
{
    private static readonly string[] Words =
    {
        "acorn", "alpine", "amber", "anchor", "apple", "arrow", "aspen", "atlas",
        "badger", "bamboo", "beacon", "berry", "bison", "blaze", "bloom", "breeze",
        "brook", "cactus", "canyon", "cedar", "cinder", "clover", "cobalt", "comet",
        "copper", "coral", "crane", "crystal", "dawn", "delta", "dusk", "eagle",
        "ember", "falcon", "feather", "fern", "flint", "flora", "forest", "frost",
        "galaxy", "garnet", "ginger", "glacier", "grove", "harbor", "hazel", "heron",
        "hollow", "indigo", "island", "ivory", "jade", "jasper", "jungle", "kestrel",
        "lagoon", "lantern", "larch", "lichen", "linden", "lotus", "lunar", "maple",
        "meadow", "meteor", "mint", "moon", "moss", "nebula", "nectar", "ocean",
        "olive", "onyx", "opal", "orbit", "otter", "pebble", "pepper", "pine",
        "plume", "pollen", "prism", "quartz", "quill", "raven", "reef", "river",
        "robin", "saffron", "sage", "sand", "shadow", "silver", "slate", "snow",
        "solar", "sparrow", "spruce", "star", "stone", "storm", "summit", "sunset",
        "swift", "thistle", "thunder", "timber", "topaz", "trail", "tulip", "valley",
        "velvet", "violet", "willow", "winter", "wolf", "wren", "zenith",
    };

    public static string Create()
        => $"{Words[Random.Shared.Next(Words.Length)]}_{Random.Shared.Next(1000, 10000)}";
}
