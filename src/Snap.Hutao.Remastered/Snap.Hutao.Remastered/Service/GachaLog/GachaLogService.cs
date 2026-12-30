// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Snap.Hutao.Remastered.Core.Database;
using Snap.Hutao.Remastered.Core.Diagnostics;
using Snap.Hutao.Remastered.Core.ExceptionService;
using Snap.Hutao.Remastered.Model.Entity;
using Snap.Hutao.Remastered.Service.GachaLog.Factory;
using Snap.Hutao.Remastered.Service.GachaLog.QueryProvider;
using Snap.Hutao.Remastered.Service.Notification;
using Snap.Hutao.Remastered.ViewModel.GachaLog;
using Snap.Hutao.Remastered.Web.Hoyolab.Hk4e.Event.GachaInfo;
using Snap.Hutao.Remastered.Web.Response;
using System.Collections.Immutable;
using System.Net.Http;

namespace Snap.Hutao.Remastered.Service.GachaLog;

[Service(ServiceLifetime.Scoped, typeof(IGachaLogService))]
public sealed partial class GachaLogService : IGachaLogService
{
    private const int MaxPageRetries = 5;
    private static readonly TimeSpan RetryBackoffDelay = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan PageIntervalDelay = TimeSpan.FromMilliseconds(300);
    private static readonly TimeSpan TenPageThrottleDelay = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan QueryTypeDelay = TimeSpan.FromMilliseconds(500);

    private readonly IUigfItemIdDictionaryService uigfItemIdDictionaryService;
    private readonly IGachaStatisticsSlimFactory gachaStatisticsSlimFactory;
    private readonly IGachaStatisticsFactory gachaStatisticsFactory;
    private readonly IGachaLogRepository gachaLogRepository;
    private readonly IServiceProvider serviceProvider;
    private readonly ILogger<GachaLogService> logger;
    private readonly ITaskContext taskContext;
    private readonly IMessenger messenger;

    private readonly AsyncLock archivesLock = new();
    private IAdvancedDbCollectionView<GachaArchive>? archives;

    [GeneratedConstructor]
    public partial GachaLogService(IServiceProvider serviceProvider);

    public async ValueTask<IAdvancedDbCollectionView<GachaArchive>> GetArchiveCollectionAsync()
    {
        using (await archivesLock.LockAsync().ConfigureAwait(false))
        {
            return archives ??= gachaLogRepository.GetGachaArchiveCollection().ToAdvancedDbCollectionView(serviceProvider);
        }
    }

    public async ValueTask<GachaStatistics> GetStatisticsAsync(GachaLogServiceMetadataContext context, GachaArchive archive)
    {
        using (ValueStopwatch.MeasureExecution(logger))
        {
            ImmutableArray<GachaItem> items = gachaLogRepository.GetGachaItemImmutableArrayByArchiveId(archive.InnerId);
            return await gachaStatisticsFactory.CreateAsync(context, items, default!).ConfigureAwait(false);
        }
    }

    public async ValueTask<ImmutableArray<GachaStatisticsSlim>> GetStatisticsSlimImmutableArrayAsync(GachaLogServiceMetadataContext context, CancellationToken token = default)
    {
        ImmutableArray<GachaStatisticsSlim>.Builder statistics = ImmutableArray.CreateBuilder<GachaStatisticsSlim>();
        foreach (GachaArchive archive in await GetArchiveCollectionAsync().ConfigureAwait(false))
        {
            ImmutableArray<GachaItem> items = gachaLogRepository.GetGachaItemImmutableArrayByArchiveId(archive.InnerId);
            GachaStatisticsSlim slim = await gachaStatisticsSlimFactory.CreateAsync(context, items, archive.Uid).ConfigureAwait(false);
            statistics.Add(slim);
        }

        return statistics.ToImmutable();
    }

    public async ValueTask<bool> RefreshGachaLogAsync(GachaLogServiceMetadataContext context, GachaLogQuery query, RefreshStrategyKind kind, IProgress<GachaLogFetchStatus> progress, CancellationToken token)
    {
        bool isLazy = kind switch
        {
            RefreshStrategyKind.AggressiveMerge => false,
            RefreshStrategyKind.LazyMerge => true,
            _ => throw HutaoException.NotSupported(),
        };

        (bool authkeyValid, GachaArchive? target) = await FetchGachaLogsAsync(context, query, isLazy, progress, token).ConfigureAwait(false);

        if (target is not null)
        {
            IAdvancedDbCollectionView<GachaArchive> localArchives = await GetArchiveCollectionAsync().ConfigureAwait(false);
            await taskContext.SwitchToMainThreadAsync();
            localArchives.MoveCurrentTo(target);
        }

        return authkeyValid;
    }

    public async ValueTask RemoveArchiveAsync(GachaArchive archive)
    {
        // Sync database
        await taskContext.SwitchToBackgroundAsync();
        gachaLogRepository.RemoveGachaArchiveById(archive.InnerId);

        // Sync cache
        IAdvancedDbCollectionView<GachaArchive> localArchives = await GetArchiveCollectionAsync().ConfigureAwait(false);
        await taskContext.SwitchToMainThreadAsync();
        localArchives.Remove(archive);
        localArchives.MoveCurrentToFirst();
    }

    public async ValueTask<GachaArchive> EnsureArchiveInCollectionAsync(Guid archiveId, CancellationToken token = default)
    {
        IAdvancedDbCollectionView<GachaArchive> localArchives = await GetArchiveCollectionAsync().ConfigureAwait(false);
        if (localArchives.Source.SingleOrDefault(a => a.InnerId == archiveId) is { } archive)
        {
            return archive;
        }

        GachaArchive? newArchive = gachaLogRepository.GetGachaArchiveById(archiveId);
        ArgumentNullException.ThrowIfNull(newArchive);

        await taskContext.SwitchToMainThreadAsync();
        localArchives.Add(newArchive);
        return newArchive;
    }

    private async ValueTask<ValueResult<bool, GachaArchive?>> FetchGachaLogsAsync(GachaLogServiceMetadataContext context, GachaLogQuery query, bool isLazy, IProgress<GachaLogFetchStatus> progress, CancellationToken token)
    {
        IAdvancedDbCollectionView<GachaArchive> localArchives = await GetArchiveCollectionAsync().ConfigureAwait(false);
        GachaLogFetchContext fetchContext = new(gachaLogRepository, context, isLazy);
        bool fetchAborted = false;

        using (IServiceScope scope = serviceProvider.CreateScope())
        {
            GachaInfoClient gachaInfoClient = scope.ServiceProvider.GetRequiredService<GachaInfoClient>();

            foreach (GachaType configType in GachaLog.QueryTypes)
            {
                fetchContext.ResetType(configType, query);
                int pageNumber = 0;

                do
                {
                    pageNumber++;
                    if (pageNumber > 1 && pageNumber % 10 is 0)
                    {
                        await Task.Delay(TenPageThrottleDelay, token).ConfigureAwait(false);
                    }

                    (bool pageOk, bool authKeyTimeout, GachaLogPage? page) = await GetGachaLogPageWithRetryAsync(
                        gachaInfoClient,
                        fetchContext.TypedQueryOptions,
                        configType,
                        pageNumber,
                        token).ConfigureAwait(false);

                    if (!pageOk || page is null)
                    {
                        fetchContext.Report(progress, isAuthKeyTimeout: authKeyTimeout);
                        fetchAborted = true;
                        if (!authKeyTimeout)
                        {
                            messenger.Send(InfoBarMessage.Warning("拉取祈愿记录失败（网络波动或请求过于频繁），已保留之前已完成卡池的记录，请稍后重试。"));
                        }

                        break;
                    }

                    fetchContext.ResetCurrentPage();
                    ImmutableArray<GachaLogItem> items = page.List;

                    foreach (GachaLogItem item in items)
                    {
                        fetchContext.EnsureArchiveAndEndId(item, localArchives, gachaLogRepository);

                        if (fetchContext.ShouldAddItem(item))
                        {
                            uint? fallbackItemId = null;
                            if (fetchContext.NeedsExternalItemIdLookup(item))
                            {
                                fallbackItemId = await uigfItemIdDictionaryService
                                    .TryResolveItemIdAsync(item.Name, item.Language, token)
                                    .ConfigureAwait(false);
                            }

                            fetchContext.AddItem(item, fallbackItemId);
                        }
                        else
                        {
                            fetchContext.CompleteCurrentTypeAdding();
                            break;
                        }
                    }

                    fetchContext.Report(progress);

                    if (fetchContext.HasReachCurrentTypeEnd(items))
                    {
                        // Exit current type fetch loop
                        break;
                    }

                    await Task.Delay(PageIntervalDelay, token).ConfigureAwait(false);
                }
                while (true);

                // Fast break query type loop if authkey timeout or unrecoverable fetch failure
                if (fetchAborted)
                {
                    break;
                }

                // Save items per query type so completed pools are safely persisted immediately
                token.ThrowIfCancellationRequested();
                fetchContext.SaveItems();

                // Brief delay between query types
                await Task.Delay(QueryTypeDelay, token).ConfigureAwait(false);
            }
        }

        if (fetchContext.MissingMetadataNames.Count > 0)
        {
            messenger.Send(InfoBarMessage.Warning(SH.FormatServiceGachaLogFetchMetadataMissing(string.Join(", ", fetchContext.MissingMetadataNames))));
        }

        return new(!fetchAborted, fetchContext.TargetArchive);
    }

    private async ValueTask<(bool IsOk, bool AuthKeyTimeout, GachaLogPage? Page)> GetGachaLogPageWithRetryAsync(
        GachaInfoClient client,
        GachaLogTypedQueryOptions options,
        GachaType configType,
        int pageNumber,
        CancellationToken token)
    {
        for (int attempt = 0; attempt <= MaxPageRetries; attempt++)
        {
            try
            {
                Response<GachaLogPage> response = await client
                    .GetGachaLogPageAsync(options, token)
                    .ConfigureAwait(false);

                if (ResponseValidator.TryValidateWithoutUINotification(response, out GachaLogPage? page))
                {
                    return (true, false, page);
                }

                if (IsAuthKeyExpired(response))
                {
                    logger.LogWarning("Gacha authkey expired on pool {Pool} page {Page} (retcode={RetCode}, message={Message})", configType, pageNumber, response.ReturnCode, response.Message);
                    return (false, true, null);
                }

                if (attempt >= MaxPageRetries)
                {
                    logger.LogWarning("Gacha fetch failed on pool {Pool} page {Page} after {Attempt} retries (retcode={RetCode}, message={Message})", configType, pageNumber, attempt, response.ReturnCode, response.Message);
                    return (false, false, null);
                }

                logger.LogInformation("Gacha fetch retcode={RetCode} on pool {Pool} page {Page}; retrying ({Retry}/{Max}) after 5s", response.ReturnCode, configType, pageNumber, attempt + 1, MaxPageRetries);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (HttpRequestException ex) when (attempt < MaxPageRetries)
            {
                logger.LogWarning(ex, "Gacha HTTP error on pool {Pool} page {Page}; retrying ({Retry}/{Max}) after 5s", configType, pageNumber, attempt + 1, MaxPageRetries);
            }

            await Task.Delay(RetryBackoffDelay, token).ConfigureAwait(false);
        }

        return (false, false, null);
    }

    private static bool IsAuthKeyExpired(Response<GachaLogPage> response)
    {
        return response.ReturnCode is (int)KnownReturnCode.AuthKeyTimeOut or -100
            || (!string.IsNullOrEmpty(response.Message) && response.Message.Contains("authkey", StringComparison.OrdinalIgnoreCase));
    }
}
