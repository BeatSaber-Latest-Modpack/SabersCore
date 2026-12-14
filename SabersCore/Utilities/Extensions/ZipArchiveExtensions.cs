using System.IO;
using System.IO.Compression;
using System.Threading.Tasks;
using UnityEngine;

namespace SabersCore.Utilities.Extensions;

internal static class ZipArchiveExtensions
{
    public static async Task<byte[]> ReadAllBytesAsync(this ZipArchiveEntry entry)
    {
        using var memoryStream = new MemoryStream();
        await using var entryStream = entry.Open();
        await entryStream.CopyToAsync(memoryStream);
        return memoryStream.ToArray();
    }

    /// <summary>
    /// Loads an image file from the archive as a small sprite, or returns null if there isn't a valid one.
    /// </summary>
    public static async Task<Sprite?> LoadDownscaledIcon(this ZipArchive archive, string? path, string? name)
    {
        if (string.IsNullOrEmpty(path)) return null;

        var iconEntry = archive.GetEntry(path);
        if (iconEntry is null) return null;

        var icon = new Texture2D(2, 2).ToSprite(await iconEntry.ReadAllBytesAsync());
        if (icon == null)
        {
            return null;
        }
        if (icon.texture == null)
        {
            Object.Destroy(icon);
            return null;
        }
        var downscaledIcon = icon.texture.Downscale(128, 128).ToSprite(rename: name);
        Object.Destroy(icon);
        return downscaledIcon;
    }
}
