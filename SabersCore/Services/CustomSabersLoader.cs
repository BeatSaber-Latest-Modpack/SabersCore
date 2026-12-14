using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using AssetBundleLoadingTools.Utilities;
using SabersCore.Models;

namespace SabersCore.Services;

/// <summary>
/// Class for loading different kinds of custom saber assets
/// </summary>
internal class CustomSabersLoader : ISabersLoader
{
    private readonly IPrefabCache prefabCache;
    private readonly Saber2Loader saber2Loader;
    private readonly LegacySaberLoader legacySaberLoader;
    private readonly WhackerLoader whackerLoader;

    public CustomSabersLoader(
        IPrefabCache prefabCache, Saber2Loader saber2Loader, LegacySaberLoader legacySaberLoader, WhackerLoader whackerLoader)
    {
        this.prefabCache = prefabCache;
        this.saber2Loader = saber2Loader;
        this.legacySaberLoader = legacySaberLoader;
        this.whackerLoader = whackerLoader;
    }

    private readonly Dictionary<SaberFileInfo, Task<ISaberData>> runningTasks = [];

    public async Task<ISaberData> GetSaberData(SaberFileInfo saberFile, bool keepSaberInstance, CancellationToken token)
    {
        if (prefabCache.TryGetPrefab(saberFile.Hash, out var cachedSaberData))
        {
            return cachedSaberData;
        }
        
        if (runningTasks.TryGetValue(saberFile, out var task))
        {
            return await task;
        }

        try
        {
            var loadSaberDataTask = LoadSaberDataAsync(saberFile);
            runningTasks.Add(saberFile, loadSaberDataTask);

            var saberData = await loadSaberDataTask;

            if (token.IsCancellationRequested)
            {
                saberData.Dispose();
                throw new OperationCanceledException();
            }

            if (keepSaberInstance)
            {
                prefabCache.AddPrefab(saberData);
            }

            return saberData;
        }
        catch (DirectoryNotFoundException)
        {
            return new NoSaberData(saberFile, SaberLoaderError.FileNotFound);
        }
        finally
        {
            runningTasks.Remove(saberFile);
        }
    }

    private async Task<ISaberData> LoadSaberDataAsync(SaberFileInfo saberFile)
    {
        using var load = await AssetCleanup.BeginLoadAsync();

        return saberFile.FileInfo.Extension switch
        {
            ".saber2" => await saber2Loader.LoadSaber2Async(saberFile),
            ".saber" => await legacySaberLoader.LoadCustomSaberAsync(saberFile),
            ".whacker" => await whackerLoader.LoadWhackerAsync(saberFile),
            _ => new NoSaberData(saberFile, SaberLoaderError.InvalidFileType)
        };
    }
}
