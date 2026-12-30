// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Snap.Hutao.Remastered.Core.IO;
using Snap.Hutao.Remastered.Factory.IO;
using Snap.Hutao.Remastered.Service.Game;
using Snap.Hutao.Remastered.Web.Hoyolab.Hk4e.Event.GachaInfo;
using Snap.Hutao.Remastered.Web.Response;
using System.Buffers;
using System.IO;

namespace Snap.Hutao.Remastered.Service.GachaLog.QueryProvider;

/// <summary>
/// Multi-source wish URL provider aligned with biuuu/genshin-wish-export:
/// 1. Configured game path webCaches/**/Cache/Cache_Data/data_2 (sorted newest first)
/// 2. Unity output_log.txt discovery for CN (原神) and Oversea (Genshin Impact)
/// 3. Cloud Genshin MiHoYoSDK.log fallback
/// Candidate URLs are normalized (authkey encoding repair + host/region detection) and
/// lightly validated before returning so stale cache entries do not shadow a fresher valid link.
/// </summary>
[Service(ServiceLifetime.Transient, typeof(IGachaLogQueryProvider), Key = RefreshOptionKind.WebCache)]
public sealed partial class GachaLogQueryWebCacheProvider : IGachaLogQueryProvider
{
    private readonly IMemoryStreamFactory memoryStreamFactory;
    private readonly IServiceProvider serviceProvider;
    private readonly IGameService gameService;
    private readonly CultureOptions cultureOptions;
    private readonly ILogger<GachaLogQueryWebCacheProvider> logger;

    [GeneratedConstructor]
    public partial GachaLogQueryWebCacheProvider(IServiceProvider serviceProvider);

    public static string GetCacheFile(string path)
    {
        string exeName = Path.GetFileName(path);
        string dataFolderName = exeName is GameConstants.GenshinImpactFileName
            ? GameConstants.GenshinImpactData
            : GameConstants.YuanShenData;

        string? directory = Path.GetDirectoryName(path);
        ArgumentNullException.ThrowIfNull(directory);
        return GetNewestCacheFileFromDataFolder(Path.Combine(directory, dataFolderName)) ?? string.Empty;
    }

    public async ValueTask<ValueResult<bool, GachaLogQuery>> GetQueryAsync()
    {
        List<FileInfo> cacheFiles = [];
        HashSet<string> seenCachePaths = new(StringComparer.OrdinalIgnoreCase);

        // Source 1: Configured game path in toolbox
        (bool hasGamePath, string gamePath) = await gameService.GetGamePathAsync().ConfigureAwait(false);
        if (hasGamePath && !string.IsNullOrEmpty(gamePath))
        {
            string? directory = Path.GetDirectoryName(gamePath);
            if (!string.IsNullOrEmpty(directory))
            {
                string exeName = Path.GetFileName(gamePath);
                string dataFolderName = exeName is GameConstants.GenshinImpactFileName
                    ? GameConstants.GenshinImpactData
                    : GameConstants.YuanShenData;
                CollectCacheFilesFromDataFolder(Path.Combine(directory, dataFolderName), cacheFiles, seenCachePaths);
            }
        }

        // Source 2: Unity output_log.txt fallback (GWE pattern, works even before game path is configured)
        foreach (string dataFolder in DiscoverDataFoldersFromOutputLogs())
        {
            CollectCacheFilesFromDataFolder(dataFolder, cacheFiles, seenCachePaths);
        }

        // Newest data_2 first
        cacheFiles.Sort(static (left, right) => right.LastWriteTimeUtc.CompareTo(left.LastWriteTimeUtc));

        List<GachaLogQuery> candidates = [];
        HashSet<string> seenQueries = new(StringComparer.Ordinal);
        bool hadUnauthorizedAccess = false;

        foreach (FileInfo cacheFile in cacheFiles)
        {
            try
            {
                using TempFileStream fileStream = TempFileStream.CopyFrom(cacheFile.FullName, FileMode.Open, FileAccess.Read);
                using MemoryStream memoryStream = await memoryStreamFactory.GetStreamAsync(fileStream).ConfigureAwait(false);
                if (memoryStream.Length is <= 0 or > int.MaxValue)
                {
                    continue;
                }

                using IMemoryOwner<byte> memoryOwner = MemoryPool<byte>.Shared.RentExactly((int)memoryStream.Length);

                Span<byte> span = memoryOwner.Memory.Span;
                memoryStream.ReadExactly(span);

                foreach (string rawUrl in GachaLogUrlParser.ExtractUrlsFromCacheBytes(span))
                {
                    if (GachaLogUrlParser.TryNormalizeQuery(rawUrl, cultureOptions.LanguageCode, out GachaLogQuery normalized)
                        && seenQueries.Add(normalized.Query))
                    {
                        candidates.Add(normalized);
                    }
                }
            }
            catch (UnauthorizedAccessException)
            {
                hadUnauthorizedAccess = true;
            }
            catch (IOException ex)
            {
                logger.LogDebug(ex, "Skipped unreadable webCache file {Path}", cacheFile.FullName);
            }
        }

        // Source 3: Cloud Genshin MiHoYoSDK.log fallback (GWE pattern)
        foreach (string rawUrl in ReadCloudGenshinLogUrls())
        {
            if (GachaLogUrlParser.TryNormalizeQuery(rawUrl, cultureOptions.LanguageCode, out GachaLogQuery normalized)
                && seenQueries.Add(normalized.Query))
            {
                candidates.Add(normalized);
            }
        }

        if (candidates.Count is 0)
        {
            if (hadUnauthorizedAccess)
            {
                return new(false, GachaLogQuery.Invalid(SH.ServiceGachaLogUrlProviderCopyWebCacheUnauthorizedAccess));
            }

            if (cacheFiles.Count is 0)
            {
                return new(false, GachaLogQuery.Invalid(SH.ServiceGachaLogUrlProviderCachePathInvalid));
            }

            return new(false, GachaLogQuery.Invalid(SH.ServiceGachaLogUrlProviderCacheUrlNotFound));
        }

        if (candidates.Count is 1)
        {
            return new(true, candidates[0]);
        }

        // Multiple candidates discovered across cache versions / logs: lightly probe up to 3 freshest URLs
        // so an expired link in an unused cache does not shadow a fresh valid link.
        GachaLogQuery? validated = await SelectFirstValidCandidateAsync(candidates).ConfigureAwait(false);
        return new(true, validated ?? candidates[0]);
    }

    private async ValueTask<GachaLogQuery?> SelectFirstValidCandidateAsync(List<GachaLogQuery> candidates)
    {
        using IServiceScope scope = serviceProvider.CreateScope();
        GachaInfoClient client = scope.ServiceProvider.GetRequiredService<GachaInfoClient>();

        int probeLimit = Math.Min(candidates.Count, 3);
        for (int i = 0; i < probeLimit; i++)
        {
            GachaLogQuery candidate = candidates[i];
            try
            {
                GachaLogTypedQueryOptions probeOptions = new(candidate, GachaType.ActivityAvatar)
                {
                    EndId = 0,
                };
                Response<GachaLogPage> response = await client.GetGachaLogPageAsync(probeOptions).ConfigureAwait(false);
                if (response.ReturnCode is (int)KnownReturnCode.RET_SUCCESS)
                {
                    return candidate;
                }

                if (response.ReturnCode is (int)KnownReturnCode.VisitTooFrequently)
                {
                    // Rate-limited implies authkey is still live; avoid burning extra probes.
                    return candidate;
                }
            }
            catch
            {
                return candidate;
            }
        }

        return null;
    }

    private static string? GetNewestCacheFileFromDataFolder(string dataFolderPath)
    {
        List<FileInfo> files = [];
        CollectCacheFilesFromDataFolder(dataFolderPath, files, new HashSet<string>(StringComparer.OrdinalIgnoreCase));
        return files.MaxBy(static file => file.LastWriteTimeUtc)?.FullName;
    }

    private static void CollectCacheFilesFromDataFolder(string dataFolderPath, List<FileInfo> results, HashSet<string> seenPaths)
    {
        DirectoryInfo webCacheFolder = new(Path.Combine(dataFolderPath, "webCaches"));
        if (!webCacheFolder.Exists)
        {
            return;
        }

        TryAddCacheFile(Path.Combine(webCacheFolder.FullName, "Cache", "Cache_Data", "data_2"), results, seenPaths);

        try
        {
            foreach (DirectoryInfo versionFolder in webCacheFolder.EnumerateDirectories())
            {
                TryAddCacheFile(Path.Combine(versionFolder.FullName, "Cache", "Cache_Data", "data_2"), results, seenPaths);
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private static void TryAddCacheFile(string filePath, List<FileInfo> results, HashSet<string> seenPaths)
    {
        if (File.Exists(filePath) && seenPaths.Add(filePath))
        {
            results.Add(new FileInfo(filePath));
        }
    }

    private static IEnumerable<string> DiscoverDataFoldersFromOutputLogs()
    {
        string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (string.IsNullOrEmpty(userProfile))
        {
            yield break;
        }

        string[] logPaths =
        [
            Path.Combine(userProfile, "AppData", "LocalLow", "miHoYo", "原神", "output_log.txt"),
            Path.Combine(userProfile, "AppData", "LocalLow", "miHoYo", "Genshin Impact", "output_log.txt"),
        ];

        foreach (string logPath in logPaths)
        {
            if (!File.Exists(logPath))
            {
                continue;
            }

            string? dataFolder = null;
            try
            {
                using FileStream stream = new(logPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                using StreamReader reader = new(stream);
                string text = reader.ReadToEnd();
                GachaLogUrlParser.TryExtractGameDataFolderFromOutputLog(text, out dataFolder);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }

            if (!string.IsNullOrEmpty(dataFolder))
            {
                yield return dataFolder;
            }
        }
    }

    private static IReadOnlyList<string> ReadCloudGenshinLogUrls()
    {
        string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrEmpty(localAppData))
        {
            return [];
        }

        string cloudLogPath = Path.Combine(localAppData, "miHoYo", "GenshinImpactCloudGame", "config", "logs", "MiHoYoSDK.log");
        if (!File.Exists(cloudLogPath))
        {
            return [];
        }

        try
        {
            using FileStream stream = new(cloudLogPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using StreamReader reader = new(stream);
            return GachaLogUrlParser.ExtractUrlsFromText(reader.ReadToEnd());
        }
        catch (IOException)
        {
            return [];
        }
        catch (UnauthorizedAccessException)
        {
            return [];
        }
    }
}
