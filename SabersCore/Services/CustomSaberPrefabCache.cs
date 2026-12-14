using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using AssetBundleLoadingTools.Utilities;
using SabersCore.Models;

namespace SabersCore.Services;

/// <summary>
/// Keeps the sabers that were used last, so the same ones don't have to be loaded for every level
/// </summary>
internal class CustomSaberPrefabCache : IDisposable, IPrefabCache
{
    private const int MaxPrefabs = 4;

    private readonly List<CustomSaberData> cache = [];

    public bool AddPrefab(ISaberData saberData)
    {
        if (saberData is not CustomSaberData customSaberData || Find(customSaberData.Metadata.SaberFile.Hash) != null) return false;

        cache.Add(customSaberData);
        if (cache.Count > MaxPrefabs) Unload(cache[0]);
        return true;
    }

    public bool TryGetPrefab(string saberHash, [NotNullWhen(true)] out ISaberData? saberData)
    {
        var cached = Find(saberHash);
        if (cached == null)
        {
            saberData = null;
            return false;
        }

        cache.Remove(cached);
        cache.Add(cached);
        saberData = cached;
        return true;
    }

    public void UnloadPrefab(string saberHash)
    {
        var saberData = Find(saberHash);
        if (saberData != null) Unload(saberData);
    }

    public void Dispose()
    {
        Clear();
    }
    
    public void Clear()
    {
        while (cache.Count > 0) Unload(cache[0]);
    }

    private CustomSaberData? Find(string saberHash) => cache.FirstOrDefault(saberData => saberData.Metadata.SaberFile.Hash == saberHash);

    private void Unload(CustomSaberData saberData)
    {
        cache.Remove(saberData);
        saberData.Dispose();
        AssetCleanup.Schedule();
    }
}
