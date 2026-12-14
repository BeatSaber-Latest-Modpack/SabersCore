using Newtonsoft.Json;

namespace SabersCore.Models.Legacy;

/// <summary>
/// The package.json of a .whacker file
/// </summary>
internal class WhackerModel
{
    public string? FileName { get; }
    public WhackerDescriptor? Descriptor { get; }
    public WhackerConfig? Config { get; }

    [JsonConstructor]
    public WhackerModel(string? pcFileName, WhackerDescriptor? descriptor, WhackerConfig? config)
    {
        FileName = pcFileName;
        Descriptor = descriptor;
        Config = config;
    }
}

internal class WhackerDescriptor
{
    public string? Name { get; }
    public string? Author { get; }
    public string? IconFileName { get; }

    [JsonConstructor]
    public WhackerDescriptor(string? objectName, string? author, string? coverImage)
    {
        Name = objectName;
        Author = author;
        IconFileName = coverImage;
    }
}

internal class WhackerConfig
{
    /// <summary>
    /// Whether it's for the first version of Qosmetics, which only had files for Quest
    /// </summary>
    public bool IsLegacy { get; }

    [JsonConstructor]
    public WhackerConfig(bool isLegacy)
    {
        IsLegacy = isLegacy;
    }
}
