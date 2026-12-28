// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI.Xaml.Controls;
using Snap.Hutao.Remastered.Core.Database;
using Snap.Hutao.Remastered.Core.ExceptionService;
using Snap.Hutao.Remastered.Core.Logging;
using Snap.Hutao.Remastered.Factory.ContentDialog;
using Snap.Hutao.Remastered.Factory.Progress;
using Snap.Hutao.Remastered.Factory.Picker;
using Snap.Hutao.Remastered.Model.Entity;
using Snap.Hutao.Remastered.Service;
using Snap.Hutao.Remastered.Service.GachaLog;
using Snap.Hutao.Remastered.Service.GachaLog.QueryProvider;
using Snap.Hutao.Remastered.Service.Metadata;
using Snap.Hutao.Remastered.Service.Metadata.ContextAbstraction;
using Snap.Hutao.Remastered.Service.Navigation;
using Snap.Hutao.Remastered.Service.Notification;
using Snap.Hutao.Remastered.UI.Xaml.Data;
using Snap.Hutao.Remastered.UI.Xaml.View.Dialog;
using Snap.Hutao.Remastered.UI.Xaml.View.Window;
using Snap.Hutao.Remastered.UI.Xaml.View.Page;
using Snap.Hutao.Remastered.ViewModel.Setting;
using Snap.Hutao.Remastered.Win32.Foundation;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.IO;

namespace Snap.Hutao.Remastered.ViewModel.GachaLog;

[BindableCustomPropertyProvider]
[Service(ServiceLifetime.Scoped)]
public sealed partial class GachaLogViewModel : Abstraction.ViewModel
{
    private readonly IContentDialogFactory contentDialogFactory;
    private readonly IServiceProvider serviceProvider;
    private readonly IProgressFactory progressFactory;
    private readonly IFileSystemPickerInteraction fileSystemPickerInteraction;
    private readonly IGachaLogRepository gachaLogRepository;
    private readonly IGachaLogService gachaLogService;
    private readonly IMetadataService metadataService;
    private readonly ITaskContext taskContext;
    private readonly IMessenger messenger;
    private readonly ILogger<GachaLogViewModel> logger;

    private bool suppressCurrentItemChangedHandling;
    private GachaLogServiceMetadataContext? metadataContext;
    private AppOptions? appOptions;

    [GeneratedConstructor]
    public partial GachaLogViewModel(IServiceProvider serviceProvider);

    public partial WishCountdownViewModel WishCountdownViewModel { get; }

    public IAdvancedDbCollectionView<GachaArchive>? Archives
    {
        get;
        set
        {
            AdvancedCollectionViewCurrentChanged.Detach(field, OnCurrentArchiveChanged);
            SetProperty(ref field, value);
            AdvancedCollectionViewCurrentChanged.Attach(field, OnCurrentArchiveChanged);
        }
    }

    public GachaStatistics? Statistics
    {
        get;
        set
        {
            if (SetProperty(ref field, value))
            {
                field?.HistoryWishes.MoveCurrentToFirst();
                UpdateCardVisibility();
            }
        }
    }

    [ObservableProperty]
    public partial bool IsAggressiveRefresh { get; set; }

    private AppOptions AppOptions => appOptions ??= serviceProvider.GetRequiredService<AppOptions>();

    [ObservableProperty]
    public partial bool IsAvatarWishCardVisible { get; set; } = true;

    [ObservableProperty]
    public partial bool IsWeaponWishCardVisible { get; set; } = true;

    [ObservableProperty]
    public partial bool IsStandardWishCardVisible { get; set; } = true;

    [ObservableProperty]
    public partial bool IsChronicledWishCardVisible { get; set; } = true;

    [ObservableProperty]
    public partial bool IsNoviceWishCardVisible { get; set; } = true;

    protected override async ValueTask<bool> LoadOverrideAsync(CancellationToken token)
    {
        long loadStart = Stopwatch.GetTimestamp();
        logger.LogInformation("GachaLogPage LoadOverrideAsync started");

        AppOptions.IsEmptyOverviewVisible.PropertyChanged -= OnIsEmptyOverviewVisibleChanged;
        AppOptions.IsEmptyOverviewVisible.PropertyChanged += OnIsEmptyOverviewVisibleChanged;

        using CancellationTokenSource metadataTimeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        metadataTimeout.CancelAfter(TimeSpan.FromSeconds(45));

        try
        {
            long metadataStart = Stopwatch.GetTimestamp();
            logger.LogInformation("GachaLogPage stage [MetadataInit] starting");

            // Enforce the caller timeout with WaitAsync so an in-flight attempt or blocking
            // native git clone cannot keep StandardView hidden indefinitely.
            bool metadataReady = await metadataService
                .InitializeInternalAsync(metadataTimeout.Token)
                .AsTask()
                .WaitAsync(metadataTimeout.Token)
                .ConfigureAwait(false);

            logger.LogInformation(
                "GachaLogPage stage [MetadataInit] finished: Ready={Ready}, ElapsedMs={ElapsedMs:F0}",
                metadataReady,
                Stopwatch.GetElapsedTime(metadataStart).TotalMilliseconds);

            if (!metadataReady)
            {
                await taskContext.SwitchToMainThreadAsync();
                IsInitialized = true;
                messenger.Send(InfoBarMessage.Warning("祈愿记录所需的游戏数据初始化失败。请检查网络后重新进入此页面。"));
                return true;
            }

            long contextStart = Stopwatch.GetTimestamp();
            metadataContext = await metadataService
                .GetContextAsync<GachaLogServiceMetadataContext>(metadataTimeout.Token)
                .AsTask()
                .WaitAsync(metadataTimeout.Token)
                .ConfigureAwait(false);
            logger.LogInformation(
                "GachaLogPage stage [MetadataContext] loaded in {ElapsedMs:F0} ms (Events={Events}, Avatars={Avatars}, Weapons={Weapons})",
                Stopwatch.GetElapsedTime(contextStart).TotalMilliseconds,
                metadataContext.GachaEvents.Length,
                metadataContext.IdAvatarMap.Count,
                metadataContext.IdWeaponMap.Count);

            long dbStart = Stopwatch.GetTimestamp();
            using (await EnterCriticalSectionAsync().ConfigureAwait(false))
            {
                IAdvancedDbCollectionView<GachaArchive> archives = await gachaLogService.GetArchiveCollectionAsync().ConfigureAwait(false);
                logger.LogInformation(
                    "GachaLogPage stage [Archives] loaded {Count} archives in {ElapsedMs:F0} ms",
                    archives.Source.Count,
                    Stopwatch.GetElapsedTime(dbStart).TotalMilliseconds);
                await taskContext.SwitchToMainThreadAsync();

                // Selecting the initial archive may not raise CurrentChanged when the selected
                // item is already current. Suppress the event and initialize statistics explicitly.
                suppressCurrentItemChangedHandling = true;
                try
                {
                    Archives = archives;
                    Archives.MoveCurrentTo(Archives.Source.SelectedOrFirstOrDefault());
                }
                finally
                {
                    suppressCurrentItemChangedHandling = false;
                }
            }

            if (Archives.CurrentItem is not { } currentArchive)
            {
                // No local archive is a valid empty state, not an unfinished page load.
                logger.LogInformation("GachaLogPage loaded empty state (no local archives) in {ElapsedMs:F0} ms", Stopwatch.GetElapsedTime(loadStart).TotalMilliseconds);
                IsInitialized = true;
                return true;
            }

            await UpdateStatisticsAsync(currentArchive).ConfigureAwait(false);
            logger.LogInformation("GachaLogPage loaded archive statistics in {ElapsedMs:F0} ms", Stopwatch.GetElapsedTime(loadStart).TotalMilliseconds);
            return IsInitialized;
        }
        catch (OperationCanceledException) when (metadataTimeout.IsCancellationRequested && !token.IsCancellationRequested)
        {
            // Do not leave StandardView hidden when metadata initialization or category mapping stalls.
            logger.LogWarning("GachaLogPage initialization timed out after {ElapsedMs:F0} ms", Stopwatch.GetElapsedTime(loadStart).TotalMilliseconds);
            await taskContext.SwitchToMainThreadAsync();
            IsInitialized = true;
            messenger.Send(InfoBarMessage.Warning("祈愿记录初始化超时。请检查网络连接后重试。"));
            return true;
        }
        catch (OperationCanceledException)
        {
            logger.LogInformation("GachaLogPage initialization cancelled by navigation after {ElapsedMs:F0} ms", Stopwatch.GetElapsedTime(loadStart).TotalMilliseconds);
            // Navigation cancellation should leave initialization pending for the next visit.
            return false;
        }
        catch (Exception ex)
        {
            // A metadata/database/network failure must not leave StandardView hidden forever.
            logger.LogError(ex, "GachaLogPage initialization failed after {ElapsedMs:F0} ms", Stopwatch.GetElapsedTime(loadStart).TotalMilliseconds);
            await taskContext.SwitchToMainThreadAsync();
            IsInitialized = true;
            messenger.Send(InfoBarMessage.Error(ex));
            return true;
        }
    }

    protected override void UninitializeOverride()
    {
        if (appOptions is not null)
        {
            appOptions.IsEmptyOverviewVisible.PropertyChanged -= OnIsEmptyOverviewVisibleChanged;
        }

        using (Archives?.SuppressChangeCurrentItem())
        {
            Archives = default;
        }
    }

    private void OnCurrentArchiveChanged(object? sender, object? e)
    {
        if (suppressCurrentItemChangedHandling)
        {
            return;
        }

        UpdateStatisticsAsync(Archives?.CurrentItem).SafeForget();
    }

    [Command("RefreshByWebCacheCommand")]
    private async Task RefreshByWebCacheAsync()
    {
        SentrySdk.AddBreadcrumb(BreadcrumbFactory2.CreateUI("Refresh gachalog", "GachaLogViewModel.Command", [("source", "WebCache")]));

        await PrivateRefreshAsync(RefreshOptionKind.WebCache).ConfigureAwait(false);
    }

    private void OnIsEmptyOverviewVisibleChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is "Value")
        {
            UpdateCardVisibility();
        }
    }

    private void UpdateCardVisibility()
    {
        if (Statistics is null)
        {
            return;
        }

        bool showEmpty = AppOptions.IsEmptyOverviewVisible.Value;

        IsAvatarWishCardVisible = (showEmpty || Statistics.AvatarWish.TotalCount > 0);
        IsWeaponWishCardVisible = (showEmpty || Statistics.WeaponWish.TotalCount > 0);
        IsStandardWishCardVisible = (showEmpty || Statistics.StandardWish.TotalCount > 0);
        IsChronicledWishCardVisible = (showEmpty || Statistics.ChronicledWish.TotalCount > 0);
        IsNoviceWishCardVisible = (showEmpty || Statistics.NoviceWish.TotalCount > 0);

    }

    private async ValueTask PrivateRefreshAsync(RefreshOptionKind optionKind)
    {
        if (metadataContext is null)
        {
            using CancellationTokenSource metadataTimeout = CancellationTokenSource.CreateLinkedTokenSource(CancellationToken);
            metadataTimeout.CancelAfter(TimeSpan.FromSeconds(45));
            try
            {
                if (!await metadataService.InitializeInternalAsync(metadataTimeout.Token).AsTask().WaitAsync(metadataTimeout.Token).ConfigureAwait(false))
                {
                    await taskContext.SwitchToMainThreadAsync();
                    messenger.Send(InfoBarMessage.Warning("游戏元数据尚未就绪，无法刷新祈愿记录。请检查网络后重试。"));
                    return;
                }

                metadataContext = await metadataService.GetContextAsync<GachaLogServiceMetadataContext>(metadataTimeout.Token).AsTask().WaitAsync(metadataTimeout.Token).ConfigureAwait(false);
                if (Archives is null)
                {
                    IAdvancedDbCollectionView<GachaArchive> archives = await gachaLogService.GetArchiveCollectionAsync().ConfigureAwait(false);
                    await taskContext.SwitchToMainThreadAsync();
                    suppressCurrentItemChangedHandling = true;
                    try
                    {
                        Archives = archives;
                        Archives.MoveCurrentTo(Archives.Source.SelectedOrFirstOrDefault());
                    }
                    finally
                    {
                        suppressCurrentItemChangedHandling = false;
                    }
                }
            }
            catch (OperationCanceledException) when (metadataTimeout.IsCancellationRequested && !CancellationToken.IsCancellationRequested)
            {
                await taskContext.SwitchToMainThreadAsync();
                messenger.Send(InfoBarMessage.Warning("初始化游戏元数据超时，无法刷新祈愿记录。请检查网络后重试。"));
                return;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "On-demand metadata initialization failed before wish refresh");
                await taskContext.SwitchToMainThreadAsync();
                messenger.Send(InfoBarMessage.Error(ex));
                return;
            }
        }

        GachaLogQuery query;
        using (IServiceScope scope = serviceProvider.CreateScope())
        {
            IGachaLogQueryProvider provider = scope.ServiceProvider.GetRequiredKeyedService<IGachaLogQueryProvider>(optionKind);
            (bool isOk, query) = await provider.GetQueryAsync().ConfigureAwait(false);

            if (!isOk)
            {
                if (!string.IsNullOrEmpty(query.Message))
                {
                    messenger.Send(InfoBarMessage.Warning(query.Message));
                }

                return;
            }
        }

        RefreshStrategyKind strategy = IsAggressiveRefresh ? RefreshStrategyKind.AggressiveMerge : RefreshStrategyKind.LazyMerge;

        GachaLogRefreshProgressDialog dialog;
        try
        {
            dialog = await contentDialogFactory.CreateInstanceAsync<GachaLogRefreshProgressDialog>(serviceProvider).ConfigureAwait(false);
        }
        catch (ObjectDisposedException)
        {
            // Previous query provider operation toke too long, and the service provider is disposed.
            // The cache query provider may take time to scan a large local WebView2 cache.
            return;
        }

        BlockDeferral hideToken;
        try
        {
            hideToken = await contentDialogFactory.BlockAsync(dialog).ConfigureAwait(false);
        }
        catch (COMException ex)
        {
            if (ex.HResult is HRESULT.E_ASYNC_OPERATION_NOT_STARTED)
            {
                messenger.Send(InfoBarMessage.Error(ex));
                return;
            }

            throw;
        }

        IProgress<GachaLogFetchStatus> progress = progressFactory.CreateForMainThread<GachaLogFetchStatus>(dialog.OnReport);
        bool authkeyValid;

        try
        {
            using (await EnterCriticalSectionAsync().ConfigureAwait(false))
            {
                try
                {
                    try
                    {
                        suppressCurrentItemChangedHandling = true;
                        ArgumentNullException.ThrowIfNull(metadataContext);
                        
                        authkeyValid = await gachaLogService.RefreshGachaLogAsync(metadataContext, query, strategy, progress, CancellationToken).ConfigureAwait(false);
                    }
                    finally
                    {
                        suppressCurrentItemChangedHandling = false;
                        await UpdateStatisticsAsync(Archives?.CurrentItem).ConfigureAwait(false);
                    }
                }
                catch (HutaoException ex)
                {
                    authkeyValid = false;
                    messenger.Send(InfoBarMessage.Error(ex));
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    authkeyValid = false;
                    logger.LogError(ex, "Wish log refresh failed unexpectedly");
                    messenger.Send(InfoBarMessage.Error(ex));
                }
            }
        }
        catch (OperationCanceledException)
        {
            // We set true here in order to hide the dialog.
            authkeyValid = true;
            messenger.Send(InfoBarMessage.Warning(SH.ViewModelGachaLogRefreshOperationCancel));
        }

        await taskContext.SwitchToMainThreadAsync();
        if (authkeyValid)
        {
            hideToken.Dispose();
        }
        else
        {
            // User needs to manually close the dialog
            dialog.Title = SH.ViewModelGachaLogRefreshFail;
            dialog.PrimaryButtonText = SH.ContentDialogConfirmPrimaryButtonText;
            dialog.DefaultButton = ContentDialogButton.Primary;
        }
    }

    [Command("RemoveArchiveCommand")]
    private async Task RemoveArchiveAsync()
    {
        SentrySdk.AddBreadcrumb(BreadcrumbFactory.CreateUI("Remove archive", "GachaLogViewModel.Command"));

        if (Archives?.CurrentItem is null)
        {
            return;
        }

        ContentDialogResult result = await contentDialogFactory
            .CreateForConfirmCancelAsync(
                SH.FormatViewModelGachaLogRemoveArchiveTitle(Archives.CurrentItem.Uid),
                SH.ViewModelGachaLogRemoveArchiveDescription)
            .ConfigureAwait(false);

        if (result is not ContentDialogResult.Primary)
        {
            return;
        }

        using (await EnterCriticalSectionAsync().ConfigureAwait(false))
        {
            await gachaLogService.RemoveArchiveAsync(Archives.CurrentItem).ConfigureAwait(false);
        }
    }

    [Command("ExportExcelCommand")]
    private async Task ExportExcelAsync()
    {
        if (Archives?.CurrentItem is not { } archive)
        {
            return;
        }

        FileSystemPickerOptions pickerOptions = new()
        {
            Title = "导出祈愿记录",
            DefaultFileName = $"GenshinWish-{archive.Uid}.xlsx",
            FilterName = "Excel 工作簿",
            FilterType = "*.xlsx",
        };

        if (fileSystemPickerInteraction.SaveFile(pickerOptions) is not (true, { HasValue: true } file))
        {
            return;
        }

        try
        {
            GachaLogServiceMetadataContext context = metadataContext
                ?? await metadataService.GetContextAsync<GachaLogServiceMetadataContext>(CancellationToken).ConfigureAwait(false);
            byte[] workbook = GachaLogExcelExporter.CreateWorkbook(
                gachaLogRepository.GetGachaItemImmutableArrayByArchiveId(archive.InnerId),
                context);

            await File.WriteAllBytesAsync(file, workbook, CancellationToken).ConfigureAwait(false);
            await taskContext.SwitchToMainThreadAsync();
            messenger.Send(InfoBarMessage.Success("祈愿记录已导出为 Excel。"));
        }
        catch (OperationCanceledException) when (CancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            await taskContext.SwitchToMainThreadAsync();
            messenger.Send(InfoBarMessage.Error("Excel 导出失败", exception));
        }
    }

    [Command("ImportExportCommand")]
    private void ImportExport()
    {
        SentrySdk.AddBreadcrumb(BreadcrumbFactory.CreateUI("Navigate (Import/Export)", "GachaLogViewModel.Command"));

        INavigationCompletionSource navigationAwaiter = new NavigationExtraData(SettingViewModel.UIGFImportExport);
        serviceProvider.GetRequiredService<INavigationService>().Navigate<SettingPage>(navigationAwaiter, true);
    }

    private async ValueTask UpdateStatisticsAsync(GachaArchive? archive)
    {
        if (archive is null)
        {
            Statistics = default;
            return;
        }

        try
        {
            ArgumentNullException.ThrowIfNull(metadataContext);
            
            GachaStatistics statistics = await gachaLogService.GetStatisticsAsync(metadataContext, archive).ConfigureAwait(false);
            await taskContext.SwitchToMainThreadAsync();
            Statistics = statistics;
            IsInitialized = true;
        }
        catch (Exception ex)
        {
            await taskContext.SwitchToMainThreadAsync();
            messenger.Send(InfoBarMessage.Error(ex));
            IsInitialized = true;
        }
    }
}
