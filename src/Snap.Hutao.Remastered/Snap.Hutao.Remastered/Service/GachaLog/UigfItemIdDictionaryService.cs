// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Snap.Hutao.Remastered.Core;
using System.Collections.Concurrent;
using System.Collections.Frozen;
using System.IO;
using System.Net.Http;

namespace Snap.Hutao.Remastered.Service.GachaLog;

public interface IUigfItemIdDictionaryService
{
    ValueTask<uint?> TryResolveItemIdAsync(string itemName, string? gachaLang, CancellationToken token = default);
}

/// <summary>
/// On-demand item name -> UIGF item ID lookup inspired by biuuu/genshin-wish-export (UIGFJson.js).
/// Never runs at startup; only invoked during an explicit wish refresh when a newly released
/// character/weapon is missing from bundled offline metadata and the official API omits item_id.
/// </summary>
[Service(ServiceLifetime.Singleton, typeof(IUigfItemIdDictionaryService))]
public sealed partial class UigfItemIdDictionaryService : IUigfItemIdDictionaryService
{
    private static readonly FrozenDictionary<string, string> GachaLangToUigfDict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["zh-cn"] = "chs",
        ["zh-tw"] = "cht",
        ["de-de"] = "de",
        ["en-us"] = "en",
        ["es-es"] = "es",
        ["fr-fr"] = "fr",
        ["id-id"] = "id",
        ["ja-jp"] = "jp",
        ["ko-kr"] = "kr",
        ["pt-pt"] = "pt",
        ["ru-ru"] = "ru",
        ["th-th"] = "th",
        ["vi-vn"] = "vi",
        ["chs"] = "chs",
        ["cht"] = "cht",
        ["en"] = "en",
    }.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);

    private readonly IHttpClientFactory httpClientFactory;
    private readonly ILogger<UigfItemIdDictionaryService> logger;

    private readonly ConcurrentDictionary<string, Dictionary<string, uint>> memoryCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, SemaphoreSlim> langGates = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, bool> remoteFetchedThisSession = new(StringComparer.OrdinalIgnoreCase);

    [GeneratedConstructor]
    public partial UigfItemIdDictionaryService(IServiceProvider serviceProvider);

    public async ValueTask<uint?> TryResolveItemIdAsync(string itemName, string? gachaLang, CancellationToken token = default)
    {
        if (string.IsNullOrWhiteSpace(itemName))
        {
            return null;
        }

        string dictLang = NormalizeDictLanguage(gachaLang);

        if (memoryCache.TryGetValue(dictLang, out Dictionary<string, uint>? cached)
            && cached.TryGetValue(itemName, out uint cachedId))
        {
            return cachedId;
        }

        SemaphoreSlim gate = langGates.GetOrAdd(dictLang, static _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            if (memoryCache.TryGetValue(dictLang, out Dictionary<string, uint>? current))
            {
                if (current.TryGetValue(itemName, out uint existingId))
                {
                    return existingId;
                }
            }
            else
            {
                Dictionary<string, uint>? diskDict = await TryLoadFromDiskAsync(dictLang, token).ConfigureAwait(false);
                if (diskDict is not null)
                {
                    memoryCache[dictLang] = diskDict;
                    if (diskDict.TryGetValue(itemName, out uint diskId))
                    {
                        return diskId;
                    }
                }
            }

            // Still missing (either no disk cache yet, or a newly released item not in disk cache).
            // Fetch remote UIGF dict at most once per language per app session.
            if (remoteFetchedThisSession.TryAdd(dictLang, true))
            {
                Dictionary<string, uint>? remoteDict = await TryFetchFromUigfApiAsync(dictLang, token).ConfigureAwait(false);
                if (remoteDict is not null)
                {
                    memoryCache[dictLang] = remoteDict;
                    if (remoteDict.TryGetValue(itemName, out uint remoteId))
                    {
                        return remoteId;
                    }
                }
            }

            return null;
        }
        finally
        {
            gate.Release();
        }
    }

    public static string NormalizeDictLanguage(string? gachaLang)
    {
        if (!string.IsNullOrWhiteSpace(gachaLang) && GachaLangToUigfDict.TryGetValue(gachaLang.Trim(), out string? mapped))
        {
            return mapped;
        }

        return "chs";
    }

    public static Dictionary<string, uint> ParseNameToIdJson(string json)
    {
        Dictionary<string, uint> map = new(StringComparer.Ordinal);
        using JsonDocument doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind is not JsonValueKind.Object)
        {
            return map;
        }

        foreach (JsonProperty property in doc.RootElement.EnumerateObject())
        {
            if (property.Value.ValueKind is JsonValueKind.Number && property.Value.TryGetUInt32(out uint numericId))
            {
                map[property.Name] = numericId;
            }
            else if (property.Value.ValueKind is JsonValueKind.String
                && uint.TryParse(property.Value.GetString(), out uint stringId))
            {
                map[property.Name] = stringId;
            }
        }

        return map;
    }

    private async ValueTask<Dictionary<string, uint>?> TryLoadFromDiskAsync(string dictLang, CancellationToken token)
    {
        string path = GetCacheFilePath(dictLang);
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            string json = await File.ReadAllTextAsync(path, token).ConfigureAwait(false);
            return ParseNameToIdJson(json);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Failed to read local UIGF item dictionary cache {Path}", path);
            return null;
        }
    }

    private async ValueTask<Dictionary<string, uint>?> TryFetchFromUigfApiAsync(string dictLang, CancellationToken token)
    {
        string url = $"https://api.uigf.org/dict/genshin/{dictLang}.json";
        using CancellationTokenSource timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(10));

        try
        {
            using HttpClient client = httpClientFactory.CreateClient();
            using HttpResponseMessage response = await client.GetAsync(url, timeoutCts.Token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                logger.LogWarning("UIGF item dictionary request returned HTTP {StatusCode} for {Url}", (int)response.StatusCode, url);
                return null;
            }

            string json = await response.Content.ReadAsStringAsync(timeoutCts.Token).ConfigureAwait(false);
            Dictionary<string, uint> parsed = ParseNameToIdJson(json);
            if (parsed.Count is 0)
            {
                return null;
            }

            try
            {
                string cachePath = GetCacheFilePath(dictLang);
                string? directory = Path.GetDirectoryName(cachePath);
                if (!string.IsNullOrEmpty(directory))
                {
                    Directory.CreateDirectory(directory);
                }

                await File.WriteAllTextAsync(cachePath, json, token).ConfigureAwait(false);
            }
            catch (IOException ex)
            {
                logger.LogDebug(ex, "Failed to persist UIGF item dictionary cache for {Lang}", dictLang);
            }

            logger.LogInformation("Loaded {Count} entries from UIGF item dictionary ({Lang})", parsed.Count, dictLang);
            return parsed;
        }
        catch (OperationCanceledException) when (timeoutCts.IsCancellationRequested && !token.IsCancellationRequested)
        {
            logger.LogWarning("Timed out fetching UIGF item dictionary ({Lang})", dictLang);
            return null;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Failed fetching UIGF item dictionary ({Lang})", dictLang);
            return null;
        }
    }

    private static string GetCacheFilePath(string dictLang)
    {
        return Path.Combine(HutaoRuntime.DataDirectory, "ServerCache", $"uigf-item-id-dict-{dictLang}.json");
    }
}
