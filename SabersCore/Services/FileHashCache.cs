using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SabersCore.Utilities.Common;

namespace SabersCore.Services;

/// <summary>
/// Remembers the hashes of saber files, so that files that haven't changed don't have to be read entirely on every launch
/// </summary>
internal class FileHashCache
{
    private const int Version = 1;

    private readonly string cachePath;
    private readonly Dictionary<string, Entry> oldEntries = [];
    private readonly ConcurrentDictionary<string, Entry> entries = [];

    public FileHashCache(string cachePath)
    {
        this.cachePath = cachePath;
        Load();
    }

    /// <summary>
    /// Can be called from multiple threads
    /// </summary>
    public string GetHash(FileInfo file)
    {
        var length = file.Length;
        var lastWriteTicks = file.LastWriteTimeUtc.Ticks;

        if (!oldEntries.TryGetValue(file.FullName, out var entry) || entry.Length != length || entry.LastWriteTicks != lastWriteTicks)
        {
            entry = new(length, lastWriteTicks, SaberHashing.GetSaberHash(file));
        }

        entries[file.FullName] = entry;
        return entry.Hash;
    }

    /// <summary>
    /// Writes the hashes of the files that were used, if they're different from what's in the cache
    /// </summary>
    public void Save()
    {
        if (entries.Count == oldEntries.Count && entries.All(e => oldEntries.TryGetValue(e.Key, out var old) && old == e.Value)) return;

        try
        {
            var temporaryPath = cachePath + ".tmp";
            using (var writer = new BinaryWriter(File.Create(temporaryPath)))
            {
                writer.Write(Version);
                writer.Write(entries.Count);
                foreach (var (path, entry) in entries)
                {
                    writer.Write(path);
                    writer.Write(entry.Length);
                    writer.Write(entry.LastWriteTicks);
                    writer.Write(entry.Hash);
                }
            }

            File.Delete(cachePath);
            File.Move(temporaryPath, cachePath);
        }
        catch (Exception ex)
        {
            Plugin.Log.Warn($"Couldn't save the saber file hashes\n{ex}");
        }
    }

    private void Load()
    {
        if (!File.Exists(cachePath)) return;

        try
        {
            using var reader = new BinaryReader(File.OpenRead(cachePath));
            if (reader.ReadInt32() != Version) return;

            for (var i = reader.ReadInt32(); i > 0; i--)
            {
                oldEntries[reader.ReadString()] = new(reader.ReadInt64(), reader.ReadInt64(), reader.ReadString());
            }
        }
        catch (Exception ex)
        {
            oldEntries.Clear();
            Plugin.Log.Warn($"Couldn't read the saber file hashes, every file will be read again\n{ex}");
        }
    }

    private record Entry(long Length, long LastWriteTicks, string Hash);
}
