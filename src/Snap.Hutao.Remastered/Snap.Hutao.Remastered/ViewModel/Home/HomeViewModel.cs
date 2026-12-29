// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Snap.Hutao.Remastered.Core.Database;
using Snap.Hutao.Remastered.Core.ExceptionService;
using Snap.Hutao.Remastered.Factory.ContentDialog;
using Snap.Hutao.Remastered.Factory.Progress;
using Snap.Hutao.Remastered.Model.Entity;
using Snap.Hutao.Remastered.Model.InterChange.GachaLog;
using Snap.Hutao.Remastered.Model.Intrinsic;
using Snap.Hutao.Remastered.Model.Metadata.Abstraction;
using Snap.Hutao.Remastered.Service.GachaLog;
using Snap.Hutao.Remastered.Service.GachaLog.QueryProvider;
using Snap.Hutao.Remastered.Service.Game;
using Snap.Hutao.Remastered.Service.Game.Package;
using Snap.Hutao.Remastered.Service.Game.PathAbstraction;
using Snap.Hutao.Remastered.Service.Game.Scheme;
using Snap.Hutao.Remastered.Service.Metadata;
using Snap.Hutao.Remastered.Service.Metadata.ContextAbstraction;
using Snap.Hutao.Remastered.Service.Navigation;
using Snap.Hutao.Remastered.Service.Notification;
using Snap.Hutao.Remastered.Service.SignIn;
using Snap.Hutao.Remastered.Service.UIGF;
using Snap.Hutao.Remastered.Service.User;
using Snap.Hutao.Remastered.UI.Xaml.Data;
using Snap.Hutao.Remastered.UI.Xaml.View.Dialog;
using Snap.Hutao.Remastered.UI.Xaml.View.Page;
using Snap.Hutao.Remastered.ViewModel.GachaLog;
using Snap.Hutao.Remastered.ViewModel.Game;
using Snap.Hutao.Remastered.ViewModel.User;
using Snap.Hutao.Remastered.Web.Hoyolab.Hk4e.Event.GachaInfo;
using Snap.Hutao.Remastered.Web.Hoyolab.Takumi.Binding;
using Snap.Hutao.Remastered.Win32.Foundation;
using System.Collections.Immutable;
using System.Collections.ObjectModel;
using System.Runtime.InteropServices;
using Windows.UI;
using BindingUser = Snap.Hutao.Remastered.ViewModel.User.User;
using EntityUser = Snap.Hutao.Remastered.Model.Entity.User;

namespace Snap.Hutao.Remastered.ViewModel.Home;

[BindableCustomPropertyProvider]
[Service(ServiceLifetime.Transient)]
public sealed partial class HomeViewModel : Abstraction.ViewModel,
    IViewModelSupportLaunchExecution,
    IRecipient<SignInStatusChangedMessage>,
    IRecipient<UserAndUidChangedMessage>,
    IRecipient<UserRemovedMessage>
{
    private const int AvatarSoftPityThreshold = 74;
    private const int WeaponSoftPityThreshold = 63;
    private const int StandardSoftPityThreshold = 74;

    private readonly IContentDialogFactory contentDialogFactory;
    private readonly IUIGFExportInteraction uigfExportInteraction;
    private readonly IGachaLogRepository gachaLogRepository;
    private readonly INavigationService navigationService;
    private readonly IServiceProvider serviceProvider;
    private readonly IMetadataService metadataService;
    private readonly IProgressFactory progressFactory;
    private readonly IUserRepository userRepository;
    private readonly ISignInService signInService;
    private readonly IUserService userService;
    private readonly ITaskContext taskContext;
    private readonly IMessenger messenger;
    private readonly ILogger<HomeViewModel> logger;

    private bool isSubscribed;
    private bool suppressGachaUidChange;
    private int localSavedUserCount;
    private string? localPreferredUid;
    private AdvancedDbCollectionView<BindingUser, EntityUser>? observedUsers;
    private LaunchScheme? cachedCurrentScheme;

    [GeneratedConstructor]
    public partial HomeViewModel(IServiceProvider serviceProvider);

    public partial LaunchStatusOptions LaunchStatusOptions { get; }

    public partial LaunchOptions LaunchOptions { get; }

    public partial LaunchGameShared Shared { get; }

    public partial HomeShowcaseState Showcase { get; }

    public partial UserViewModel UserViewModel { get; }

    // Hero Launch Card properties
    [ObservableProperty]
    public partial string LaunchStateBadgeText { get; private set; } = "就绪";

    [ObservableProperty]
    public partial Brush? LaunchStateBadgeBrush { get; private set; }

    [ObservableProperty]
    public partial string CurrentSchemeDisplayName { get; private set; } = "未识别游戏渠道";

    [ObservableProperty]
    public partial string GamePathSummary { get; private set; } = "尚未配置游戏路径，请前往启动配置页定位游戏目录";

    [ObservableProperty]
    public partial string LaunchStatusDescription { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial bool HasLaunchStatusDescription { get; private set; }

    // Account Quick-Switch properties (strictly zero auto-network on startup)
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAnyHoyolabAccount))]
    [NotifyPropertyChangedFor(nameof(HasNoHoyolabUsers))]
    public partial bool HasSyncedHoyolabUsers { get; private set; }

    [ObservableProperty]
    public partial bool HasCurrentHoyolabRoles { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAnyHoyolabAccount))]
    [NotifyPropertyChangedFor(nameof(HasNoHoyolabUsers))]
    public partial bool HasLocalUnsyncedUsers { get; private set; }

    [ObservableProperty]
    public partial string LocalUnsyncedUsersHint { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsSyncingUsers { get; private set; }

    public bool HasAnyHoyolabAccount { get => HasSyncedHoyolabUsers || HasLocalUnsyncedUsers; }

    public bool HasNoHoyolabUsers { get => !HasSyncedHoyolabUsers && !HasLocalUnsyncedUsers; }

    // Daily Sign-In Card properties
    [ObservableProperty]
    public partial string SignInBadgeText { get; private set; } = "未登录";

    [ObservableProperty]
    public partial Brush? SignInBadgeBrush { get; private set; }

    [ObservableProperty]
    public partial string SignInTotalDaysText { get; private set; } = "--";

    [ObservableProperty]
    public partial string SignInTodayAwardText { get; private set; } = "--";

    [ObservableProperty]
    public partial string SignInMessageText { get; private set; } = "离线未校验（点击刷新或立即签到）";

    [ObservableProperty]
    public partial string SignInActionButtonText { get; private set; } = "校验并签到";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanClickClaimSignIn))]
    [NotifyPropertyChangedFor(nameof(IsNotSignInBusy))]
    public partial bool IsSignInBusy { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanClickClaimSignIn))]
    public partial bool IsSignInClaimable { get; private set; }

    public bool IsNotSignInBusy { get => !IsSignInBusy; }

    public bool CanClickClaimSignIn { get => !IsSignInBusy && IsSignInClaimable && HasAnyHoyolabAccount; }

    // Local Gacha Overview Card properties
    public ObservableCollection<string> AvailableGachaUids { get; } = [];

    private string? selectedGachaUid;

    public string? SelectedGachaUid
    {
        get => selectedGachaUid;
        set
        {
            if (!SetProperty(ref selectedGachaUid, value) || suppressGachaUidChange)
            {
                return;
            }

            LoadSelectedArchiveSummaryAsync(value, CancellationToken).SafeForget();
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowGachaPityBars))]
    [NotifyPropertyChangedFor(nameof(ShowGachaOfflineNotice))]
    [NotifyPropertyChangedFor(nameof(ShowGachaEmptyState))]
    [NotifyPropertyChangedFor(nameof(CanExportUIGF))]
    public partial bool HasGachaArchives { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowGachaPityBars))]
    [NotifyPropertyChangedFor(nameof(ShowGachaOfflineNotice))]
    public partial bool IsGachaMetadataReady { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsNotRefreshingGacha))]
    [NotifyPropertyChangedFor(nameof(CanExportUIGF))]
    public partial bool IsRefreshingGacha { get; private set; }

    public bool ShowGachaPityBars { get => HasGachaArchives && IsGachaMetadataReady; }

    public bool ShowGachaOfflineNotice { get => HasGachaArchives && !IsGachaMetadataReady; }

    public bool ShowGachaEmptyState { get => !HasGachaArchives; }

    public bool IsNotRefreshingGacha { get => !IsRefreshingGacha; }

    public bool CanExportUIGF { get => HasGachaArchives && !IsRefreshingGacha; }

    [ObservableProperty]
    public partial GachaStatisticsSlim? StatisticsSlim { get; private set; }

    // 1:1 display values derived from GachaStatisticsSlim (AvatarWish / 90, WeaponWish / 80, StandardWish / 90)
    [ObservableProperty]
    public partial double AvatarWishPity { get; private set; }

    [ObservableProperty]
    public partial string AvatarWishCountText { get; private set; } = "0 / 90";

    [ObservableProperty]
    public partial string AvatarWishSubtext { get; private set; } = "距 4★ 10 抽";

    [ObservableProperty]
    public partial Brush? AvatarWishBarBrush { get; private set; }

    [ObservableProperty]
    public partial double WeaponWishPity { get; private set; }

    [ObservableProperty]
    public partial string WeaponWishCountText { get; private set; } = "0 / 80";

    [ObservableProperty]
    public partial string WeaponWishSubtext { get; private set; } = "距 4★ 10 抽";

    [ObservableProperty]
    public partial Brush? WeaponWishBarBrush { get; private set; }

    [ObservableProperty]
    public partial double StandardWishPity { get; private set; }

    [ObservableProperty]
    public partial string StandardWishCountText { get; private set; } = "0 / 90";

    [ObservableProperty]
    public partial string StandardWishSubtext { get; private set; } = "距 4★ 10 抽";

    [ObservableProperty]
    public partial Brush? StandardWishBarBrush { get; private set; }

    [ObservableProperty]
    public partial string GachaOfflineSummaryTitle { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string GachaOfflineSummaryDetail { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string GachaLatestTimeText { get; private set; } = string.Empty;

    LaunchScheme? IViewModelSupportLaunchExecution.TargetScheme { get => cachedCurrentScheme; }

    LaunchScheme? IViewModelSupportLaunchExecution.CurrentScheme { get => Shared.GetCurrentLaunchSchemeFromConfigurationFile(showInfo: true); }

    GameAccount? IViewModelSupportLaunchExecution.GameAccount { get => null; }

    ValueTask<BlockDeferral<PackageConvertStatus>> IViewModelSupportLaunchExecution.CreateConvertBlockDeferralAsync()
    {
        return BlockDeferral<PackageConvertStatus>.CreateAsync<LaunchGamePackageConvertDialog>(serviceProvider, static (state, dialog) => dialog.State = state);
    }

    protected override async ValueTask<bool> LoadOverrideAsync(CancellationToken token)
    {
        // Strictly offline startup: local process check, local registry/disk scan, local SQLite read,
        // and in-memory SignInStateCache read only. Zero automatic network requests.
        GameLifeCycle.ObserveGameRunningAsync(taskContext, token).SafeForget();
        Showcase.EnsureLocalPortraitLoaded();

        if (LaunchOptions.GamePathEntries.Value.IsDefaultOrEmpty)
        {
            await serviceProvider.GetRequiredService<IGamePathService>().SilentLocateAllGamePathAsync().ConfigureAwait(false);
        }

        await taskContext.SwitchToBackgroundAsync();
        if (!metadataService.IsInitialized)
        {
            await metadataService.InitializeOfflineAsync(token).ConfigureAwait(false);
        }

        ImmutableArray<EntityUser> localEntities = userRepository.GetUserImmutableArray();
        localSavedUserCount = localEntities.Length;
        EntityUser? preferredEntity = localEntities.FirstOrDefault(static u => u.IsSelected) ?? localEntities.FirstOrDefault();
        localPreferredUid = preferredEntity?.PreferredUid;

        LaunchScheme? currentScheme = LaunchOptions.GamePathEntry.Value is not null
            ? Shared.GetCurrentLaunchSchemeFromConfigurationFile(showInfo: false)
            : null;
        cachedCurrentScheme = currentScheme;

        await taskContext.SwitchToMainThreadAsync();
        EnsureSubscriptionsOnMainThread();
        UpdateLaunchSummaryOnMainThread(currentScheme);
        UpdateAccountAndSignInStateOnMainThread();

        await LoadLocalGachaArchivesAsync(GetPreferredGachaUid(), token).ConfigureAwait(false);
        return true;
    }

    protected override void UninitializeOverride()
    {
        messenger.UnregisterAll(this);

        if (isSubscribed)
        {
            LaunchOptions.IsGameRunning.PropertyChanged -= OnLaunchOptionChanged;
            LaunchOptions.GamePathEntry.PropertyChanged -= OnGamePathEntryChanged;
            LaunchStatusOptions.PropertyChanged -= OnLaunchStatusOptionsChanged;
            UserViewModel.PropertyChanged -= OnUserViewModelPropertyChanged;
            AdvancedCollectionViewCurrentChanged.Detach(observedUsers, OnObservedUsersCurrentChanged);
            observedUsers = null;
            isSubscribed = false;
        }
    }

    public void Receive(SignInStatusChangedMessage message)
    {
        taskContext.BeginInvokeOnMainThread(() =>
        {
            if (UserViewModel.Users?.CurrentItem is { } currentUser
                && currentUser.Entity.InnerId == message.UserAndUid.User.InnerId
                && currentUser.UserGameRoles?.CurrentItem is { } role
                && string.Equals(role.GameUid, message.UserAndUid.Uid.Value, StringComparison.Ordinal))
            {
                ApplySignInStatusOnMainThread(message.Status);
            }
        });
    }

    public void Receive(UserAndUidChangedMessage message)
    {
        taskContext.BeginInvokeOnMainThread(() =>
        {
            AttachObservedUsersOnMainThread(UserViewModel.Users);
            UpdateAccountAndSignInStateOnMainThread();
            SyncGachaUidToPreferredOnMainThread(GetPreferredGachaUid());
        });
    }

    public void Receive(UserRemovedMessage message)
    {
        taskContext.BeginInvokeOnMainThread(() =>
        {
            localSavedUserCount = Math.Max(0, localSavedUserCount - 1);
            AttachObservedUsersOnMainThread(UserViewModel.Users);
            UpdateAccountAndSignInStateOnMainThread();
        });
    }

    [Command("LaunchOrKillGameProcessCommand")]
    private void LaunchOrKillGameProcess()
    {
        Shared.LaunchOrKillGameProcess(this);
    }

    [Command("NavigateToLaunchGameCommand")]
    private void NavigateToLaunchGame()
    {
        navigationService.Navigate<LaunchGamePage>(NavigationExtraData.Default, true);
    }

    [Command("NavigateToGachaLogCommand")]
    private void NavigateToGachaLog()
    {
        navigationService.Navigate<UI.Xaml.View.Page.GachaLogPage>(NavigationExtraData.Default, true);
    }

    [Command("SyncHoyolabUsersCommand")]
    private async Task SyncHoyolabUsersAsync()
    {
        if (IsSyncingUsers)
        {
            return;
        }

        await taskContext.SwitchToMainThreadAsync();
        IsSyncingUsers = true;
        try
        {
            await UserViewModel.EnsureLoadedAsync().ConfigureAwait(false);
            await taskContext.SwitchToMainThreadAsync();
            AttachObservedUsersOnMainThread(UserViewModel.Users);
            UpdateAccountAndSignInStateOnMainThread();
            SyncGachaUidToPreferredOnMainThread(GetPreferredGachaUid());
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            messenger.Send(InfoBarMessage.Error(ex));
        }
        finally
        {
            await taskContext.SwitchToMainThreadAsync();
            IsSyncingUsers = false;
        }
    }

    [Command("RefreshSignInCommand")]
    private async Task RefreshSignInAsync()
    {
        if (IsSignInBusy)
        {
            return;
        }

        await taskContext.SwitchToMainThreadAsync();
        IsSignInBusy = true;
        SignInMessageText = "正在向米游社服务端校验今日签到状态…";

        try
        {
            UserAndUid? userAndUid = await EnsureCurrentUserAndUidAsync().ConfigureAwait(false);
            if (userAndUid is null)
            {
                messenger.Send(InfoBarMessage.Warning(SH.MustSelectUserAndUid));
                await taskContext.SwitchToMainThreadAsync();
                UpdateAccountAndSignInStateOnMainThread();
                return;
            }

            SignInStatus status = await signInService.GetSignInStatusAsync(userAndUid, CancellationToken).ConfigureAwait(false);
            await taskContext.SwitchToMainThreadAsync();
            ApplySignInStatusOnMainThread(status);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            await taskContext.SwitchToMainThreadAsync();
            SignInMessageText = $"校验签到状态失败：{ex.Message}";
            IsSignInClaimable = true;
            SignInActionButtonText = "重试签到";
        }
        finally
        {
            await taskContext.SwitchToMainThreadAsync();
            IsSignInBusy = false;
        }
    }

    [Command("ClaimSignInCommand")]
    private async Task ClaimSignInAsync()
    {
        if (IsSignInBusy)
        {
            return;
        }

        await taskContext.SwitchToMainThreadAsync();
        IsSignInBusy = true;
        SignInActionButtonText = "签到中…";
        SignInMessageText = "正在请求米游社签到并向服务端核验结果…";

        try
        {
            UserAndUid? userAndUid = await EnsureCurrentUserAndUidAsync().ConfigureAwait(false);
            if (userAndUid is null)
            {
                messenger.Send(InfoBarMessage.Warning(SH.MustSelectUserAndUid));
                await taskContext.SwitchToMainThreadAsync();
                UpdateAccountAndSignInStateOnMainThread();
                return;
            }

            SignInStatus status = await signInService
                .ClaimSignInRewardDetailedAsync(
                    userAndUid,
                    fallbackToWebView2: true,
                    showNotification: true,
                    showAlreadySignedNotification: true,
                    token: CancellationToken)
                .ConfigureAwait(false);

            await taskContext.SwitchToMainThreadAsync();
            ApplySignInStatusOnMainThread(status);
        }
        catch (OperationCanceledException)
        {
            await taskContext.SwitchToMainThreadAsync();
            IsSignInClaimable = true;
            SignInActionButtonText = "立即签到";
        }
        catch (Exception ex)
        {
            await taskContext.SwitchToMainThreadAsync();
            IsSignInClaimable = true;
            SignInActionButtonText = "重试签到";
            SignInMessageText = $"签到异常：{ex.Message}";
            messenger.Send(InfoBarMessage.Error(ex));
        }
        finally
        {
            await taskContext.SwitchToMainThreadAsync();
            IsSignInBusy = false;
        }
    }

    [Command("OpenSignInWebPageCommand")]
    private async Task OpenSignInWebPageAsync()
    {
        if (await EnsureCurrentUserAndUidAsync().ConfigureAwait(false) is null)
        {
            messenger.Send(InfoBarMessage.Warning(SH.MustSelectUserAndUid));
            return;
        }

        await signInService.OpenWebView2SignInAsync().ConfigureAwait(false);
    }

    [Command("RefreshGachaByWebCacheCommand")]
    private async Task RefreshGachaByWebCacheAsync()
    {
        if (IsRefreshingGacha)
        {
            return;
        }

        await taskContext.SwitchToMainThreadAsync();
        IsRefreshingGacha = true;

        try
        {
            using CancellationTokenSource metadataTimeout = CancellationTokenSource.CreateLinkedTokenSource(CancellationToken);
            metadataTimeout.CancelAfter(TimeSpan.FromSeconds(45));

            GachaLogServiceMetadataContext metadataContext;
            try
            {
                if (!metadataService.IsInitialized
                    && !await metadataService.InitializeInternalAsync(metadataTimeout.Token).AsTask().WaitAsync(metadataTimeout.Token).ConfigureAwait(false))
                {
                    await taskContext.SwitchToMainThreadAsync();
                    messenger.Send(InfoBarMessage.Warning("游戏元数据尚未就绪，无法刷新祈愿记录。请检查网络后重试。"));
                    return;
                }

                metadataContext = await metadataService
                    .GetContextAsync<GachaLogServiceMetadataContext>(metadataTimeout.Token)
                    .AsTask()
                    .WaitAsync(metadataTimeout.Token)
                    .ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (metadataTimeout.IsCancellationRequested && !CancellationToken.IsCancellationRequested)
            {
                await taskContext.SwitchToMainThreadAsync();
                messenger.Send(InfoBarMessage.Warning("初始化游戏元数据超时，无法刷新祈愿记录。请检查网络后重试。"));
                return;
            }

            GachaLogQuery query;
            using (IServiceScope queryScope = serviceProvider.CreateScope())
            {
                IGachaLogQueryProvider provider = queryScope.ServiceProvider.GetRequiredKeyedService<IGachaLogQueryProvider>(RefreshOptionKind.WebCache);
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

            GachaLogRefreshProgressDialog dialog;
            try
            {
                dialog = await contentDialogFactory.CreateInstanceAsync<GachaLogRefreshProgressDialog>(serviceProvider).ConfigureAwait(false);
            }
            catch (ObjectDisposedException)
            {
                return;
            }

            BlockDeferral hideToken;
            try
            {
                hideToken = await contentDialogFactory.BlockAsync(dialog).ConfigureAwait(false);
            }
            catch (COMException ex) when (ex.HResult is HRESULT.E_ASYNC_OPERATION_NOT_STARTED)
            {
                messenger.Send(InfoBarMessage.Error(ex));
                return;
            }

            IProgress<GachaLogFetchStatus> progress = progressFactory.CreateForMainThread<GachaLogFetchStatus>(dialog.OnReport);
            bool authkeyValid;
            try
            {
                using (IServiceScope refreshScope = serviceProvider.CreateScope())
                {
                    IGachaLogService gachaLogService = refreshScope.ServiceProvider.GetRequiredService<IGachaLogService>();
                    authkeyValid = await gachaLogService
                        .RefreshGachaLogAsync(metadataContext, query, RefreshStrategyKind.LazyMerge, progress, CancellationToken)
                        .ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException)
            {
                authkeyValid = true;
                messenger.Send(InfoBarMessage.Warning(SH.ViewModelGachaLogRefreshOperationCancel));
            }
            catch (HutaoException ex)
            {
                authkeyValid = false;
                messenger.Send(InfoBarMessage.Error(ex));
            }
            catch (Exception ex)
            {
                authkeyValid = false;
                logger.LogError(ex, "HomePage wish cache refresh failed unexpectedly");
                messenger.Send(InfoBarMessage.Error(ex));
            }

            await taskContext.SwitchToMainThreadAsync();
            if (authkeyValid)
            {
                hideToken.Dispose();
            }
            else
            {
                dialog.Title = SH.ViewModelGachaLogRefreshFail;
                dialog.PrimaryButtonText = SH.ContentDialogConfirmPrimaryButtonText;
                dialog.DefaultButton = ContentDialogButton.Primary;
            }

            await LoadLocalGachaArchivesAsync(SelectedGachaUid ?? GetPreferredGachaUid(), CancellationToken).ConfigureAwait(false);
        }
        finally
        {
            await taskContext.SwitchToMainThreadAsync();
            IsRefreshingGacha = false;
        }
    }

    [Command("ExportUIGFJsonCommand")]
    private async Task ExportUIGFJsonAsync()
    {
        uint? preselectedUid = uint.TryParse(SelectedGachaUid, out uint parsedUid) ? parsedUid : null;
        await uigfExportInteraction.ExportAsync(UIGFVersion.UIGF42, preselectedUid, CancellationToken).ConfigureAwait(false);

        if (metadataService.IsInitialized && !IsGachaMetadataReady)
        {
            await LoadSelectedArchiveSummaryAsync(SelectedGachaUid, CancellationToken).ConfigureAwait(false);
        }
    }

    private async ValueTask<UserAndUid?> EnsureCurrentUserAndUidAsync()
    {
        if (UserViewModel.Users is null)
        {
            await UserViewModel.EnsureLoadedAsync().ConfigureAwait(false);
            await taskContext.SwitchToMainThreadAsync();
            AttachObservedUsersOnMainThread(UserViewModel.Users);
            UpdateAccountAndSignInStateOnMainThread();
        }

        return await userService.GetCurrentUserAndUidAsync().ConfigureAwait(false);
    }

    private void EnsureSubscriptionsOnMainThread()
    {
        if (isSubscribed)
        {
            return;
        }

        LaunchOptions.IsGameRunning.PropertyChanged += OnLaunchOptionChanged;
        LaunchOptions.GamePathEntry.PropertyChanged += OnGamePathEntryChanged;
        LaunchStatusOptions.PropertyChanged += OnLaunchStatusOptionsChanged;
        UserViewModel.PropertyChanged += OnUserViewModelPropertyChanged;
        AttachObservedUsersOnMainThread(UserViewModel.Users);
        isSubscribed = true;
    }

    private void AttachObservedUsersOnMainThread(AdvancedDbCollectionView<BindingUser, EntityUser>? users)
    {
        if (ReferenceEquals(observedUsers, users))
        {
            return;
        }

        AdvancedCollectionViewCurrentChanged.Detach(observedUsers, OnObservedUsersCurrentChanged);
        observedUsers = users;
        AdvancedCollectionViewCurrentChanged.Attach(observedUsers, OnObservedUsersCurrentChanged);
    }

    private void OnLaunchOptionChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(LaunchOptions.IsGameRunning.Value))
        {
            taskContext.BeginInvokeOnMainThread(() => UpdateLaunchSummaryOnMainThread(cachedCurrentScheme));
        }
    }

    private void OnGamePathEntryChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(LaunchOptions.GamePathEntry.Value))
        {
            LaunchScheme? scheme = LaunchOptions.GamePathEntry.Value is not null
                ? Shared.GetCurrentLaunchSchemeFromConfigurationFile(showInfo: false)
                : null;
            cachedCurrentScheme = scheme;
            taskContext.BeginInvokeOnMainThread(() => UpdateLaunchSummaryOnMainThread(scheme));
        }
    }

    private void OnLaunchStatusOptionsChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(LaunchStatusOptions.LaunchStatus))
        {
            taskContext.BeginInvokeOnMainThread(UpdateLaunchStatusDescriptionOnMainThread);
        }
    }

    private void OnUserViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(UserViewModel.Users))
        {
            taskContext.BeginInvokeOnMainThread(() =>
            {
                AttachObservedUsersOnMainThread(UserViewModel.Users);
                UpdateAccountAndSignInStateOnMainThread();
                SyncGachaUidToPreferredOnMainThread(GetPreferredGachaUid());
            });
        }
    }

    private void OnObservedUsersCurrentChanged(object? sender, object? e)
    {
        taskContext.BeginInvokeOnMainThread(() =>
        {
            UpdateAccountAndSignInStateOnMainThread();
            SyncGachaUidToPreferredOnMainThread(GetPreferredGachaUid());
        });
    }

    private void UpdateLaunchSummaryOnMainThread(LaunchScheme? scheme)
    {
        GamePathEntry? entry = LaunchOptions.GamePathEntry.Value;
        bool hasPath = !string.IsNullOrWhiteSpace(entry?.Path);

        if (LaunchOptions.IsGameRunning.Value)
        {
            LaunchStateBadgeText = "游戏运行中";
            LaunchStateBadgeBrush = new SolidColorBrush(Color.FromArgb(0xFF, 0x2E, 0xA0, 0x43));
        }
        else if (hasPath)
        {
            LaunchStateBadgeText = "就绪";
            LaunchStateBadgeBrush = new SolidColorBrush(Color.FromArgb(0xFF, 0x00, 0x78, 0xD4));
        }
        else
        {
            LaunchStateBadgeText = "未配置路径";
            LaunchStateBadgeBrush = new SolidColorBrush(Color.FromArgb(0xFF, 0xD8, 0x3B, 0x01));
        }

        CurrentSchemeDisplayName = scheme?.DisplayName ?? (hasPath ? "已配置本地游戏目录" : "未配置游戏渠道");
        GamePathSummary = hasPath
            ? entry!.Path
            : "尚未配置游戏路径，点击「启动配置 →」定位或添加游戏目录";

        UpdateLaunchStatusDescriptionOnMainThread();
    }

    private void UpdateLaunchStatusDescriptionOnMainThread()
    {
        string description = LaunchStatusOptions.LaunchStatus?.Description ?? string.Empty;
        LaunchStatusDescription = description;
        HasLaunchStatusDescription = !string.IsNullOrWhiteSpace(description);
    }

    private void UpdateAccountAndSignInStateOnMainThread()
    {
        AdvancedDbCollectionView<BindingUser, EntityUser>? users = UserViewModel.Users;
        if (users is { Count: > 0 })
        {
            HasSyncedHoyolabUsers = true;
            HasLocalUnsyncedUsers = false;
            LocalUnsyncedUsersHint = string.Empty;

            BindingUser? currentUser = users.CurrentItem;
            UserGameRole? currentRole = currentUser?.UserGameRoles?.CurrentItem;
            HasCurrentHoyolabRoles = currentUser?.UserGameRoles is { Count: > 0 };

            if (currentUser is not null && currentRole is not null)
            {
                Showcase.UpdateRoleCapsuleOnMainThread($"{currentRole.Nickname} · {currentRole.GameUid}", currentRole.Description);

                if (signInService.TryGetCachedStatus(currentRole.GameUid, out SignInStatus? cachedStatus))
                {
                    ApplySignInStatusOnMainThread(cachedStatus);
                }
                else
                {
                    ApplyUncachedSignInStateOnMainThread();
                }
            }
            else if (currentUser is not null)
            {
                Showcase.UpdateRoleCapsuleOnMainThread(currentUser.DisplayName, currentUser.DisplayDetail);
                SignInBadgeText = "无角色";
                SignInBadgeBrush = new SolidColorBrush(Color.FromArgb(0xFF, 0x8A, 0x88, 0x86));
                SignInTotalDaysText = "--";
                SignInTodayAwardText = "--";
                SignInMessageText = "当前账号尚未加载游戏角色";
                SignInActionButtonText = "校验并签到";
                IsSignInClaimable = false;
            }

            return;
        }

        HasSyncedHoyolabUsers = false;
        HasCurrentHoyolabRoles = false;

        if (localSavedUserCount > 0)
        {
            HasLocalUnsyncedUsers = true;
            LocalUnsyncedUsersHint = $"本地已保存 {localSavedUserCount} 个米游社账号（离线未同步）";

            string capsulePrimary = !string.IsNullOrEmpty(localPreferredUid) ? $"UID {localPreferredUid}" : $"已保存 {localSavedUserCount} 个账号";
            Showcase.UpdateRoleCapsuleOnMainThread(capsulePrimary, "离线未同步 · 点击签到或同步加载");

            if (!string.IsNullOrEmpty(localPreferredUid) && signInService.TryGetCachedStatus(localPreferredUid, out SignInStatus? cachedStatus))
            {
                ApplySignInStatusOnMainThread(cachedStatus);
            }
            else
            {
                ApplyUncachedSignInStateOnMainThread();
            }

            return;
        }

        HasLocalUnsyncedUsers = false;
        LocalUnsyncedUsersHint = string.Empty;
        Showcase.UpdateRoleCapsuleOnMainThread("纯本地启动模式", "未登录米游社账号");
        SignInBadgeText = "未登录";
        SignInBadgeBrush = new SolidColorBrush(Color.FromArgb(0xFF, 0x8A, 0x88, 0x86));
        SignInTotalDaysText = "--";
        SignInTodayAwardText = "--";
        SignInMessageText = "尚未登录米游社账号";
        SignInActionButtonText = "立即签到";
        IsSignInClaimable = false;
    }

    private void ApplyUncachedSignInStateOnMainThread()
    {
        SignInBadgeText = "离线未校验";
        SignInBadgeBrush = new SolidColorBrush(Color.FromArgb(0xFF, 0x60, 0x5E, 0x5C));
        SignInTotalDaysText = "--";
        SignInTodayAwardText = "--";
        SignInMessageText = "启动零联网，尚未向米游社查询今日签到状态";
        SignInActionButtonText = "校验并签到";
        IsSignInClaimable = true;
    }

    private void ApplySignInStatusOnMainThread(SignInStatus status)
    {
        SignInTotalDaysText = status.TotalSignDay > 0 ? $"{status.TotalSignDay} 天" : "--";
        SignInTodayAwardText = !string.IsNullOrWhiteSpace(status.AwardName)
            ? $"{status.AwardName} × {status.AwardCount}"
            : "--";
        SignInMessageText = string.IsNullOrWhiteSpace(status.Message)
            ? "已完成服务端状态校验"
            : status.Message;

        if (status.IsSignedIn)
        {
            SignInBadgeText = "今日已签";
            SignInBadgeBrush = new SolidColorBrush(Color.FromArgb(0xFF, 0x2E, 0xA0, 0x43));
            SignInActionButtonText = "今日已领取";
            IsSignInClaimable = false;
        }
        else if (status.IsRequestSucceeded)
        {
            SignInBadgeText = "待签到";
            SignInBadgeBrush = new SolidColorBrush(Color.FromArgb(0xFF, 0xD8, 0x3B, 0x01));
            SignInActionButtonText = "立即签到";
            IsSignInClaimable = true;
        }
        else
        {
            SignInBadgeText = "校验失败";
            SignInBadgeBrush = new SolidColorBrush(Color.FromArgb(0xFF, 0xC4, 0x2B, 0x1C));
            SignInActionButtonText = "重试签到";
            IsSignInClaimable = true;
        }
    }

    private string? GetPreferredGachaUid()
    {
        return UserViewModel.Users?.CurrentItem?.UserGameRoles?.CurrentItem?.GameUid ?? localPreferredUid;
    }

    private void SyncGachaUidToPreferredOnMainThread(string? preferredUid)
    {
        if (string.IsNullOrEmpty(preferredUid) || AvailableGachaUids.Count is 0)
        {
            return;
        }

        if (AvailableGachaUids.Contains(preferredUid) && !string.Equals(SelectedGachaUid, preferredUid, StringComparison.Ordinal))
        {
            SelectedGachaUid = preferredUid;
        }
    }

    private async Task LoadLocalGachaArchivesAsync(string? preferredUid, CancellationToken token)
    {
        await taskContext.SwitchToBackgroundAsync();
        ImmutableArray<string> uids = gachaLogRepository.GetGachaArchiveUidImmutableArray();

        string? initialUid = null;
        if (!uids.IsDefaultOrEmpty)
        {
            if (!string.IsNullOrEmpty(preferredUid) && uids.Contains(preferredUid))
            {
                initialUid = preferredUid;
            }
            else
            {
                initialUid = uids[0];
            }
        }

        await taskContext.SwitchToMainThreadAsync();
        suppressGachaUidChange = true;
        try
        {
            AvailableGachaUids.Clear();
            foreach (string uid in uids)
            {
                AvailableGachaUids.Add(uid);
            }

            HasGachaArchives = AvailableGachaUids.Count > 0;
            SelectedGachaUid = initialUid;
        }
        finally
        {
            suppressGachaUidChange = false;
        }

        if (initialUid is null)
        {
            IsGachaMetadataReady = false;
            StatisticsSlim = null;
            GachaLatestTimeText = string.Empty;
            Showcase.UpdateRecentFiveStarsOnMainThread([], 0, "暂无本地祈愿存档");
            return;
        }

        await LoadSelectedArchiveSummaryAsync(initialUid, token).ConfigureAwait(false);
    }

    private async Task LoadSelectedArchiveSummaryAsync(string? uid, CancellationToken token)
    {
        if (string.IsNullOrEmpty(uid))
        {
            return;
        }

        await taskContext.SwitchToBackgroundAsync();
        GachaArchive? archive = gachaLogRepository.GetGachaArchiveByUid(uid);
        if (archive is null)
        {
            await taskContext.SwitchToMainThreadAsync();
            HasGachaArchives = AvailableGachaUids.Count > 0;
            IsGachaMetadataReady = false;
            GachaLatestTimeText = string.Empty;
            Showcase.UpdateRecentFiveStarsOnMainThread([], 0, "暂无本地祈愿存档");
            return;
        }

        ImmutableArray<GachaItem> items = gachaLogRepository.GetGachaItemImmutableArrayByArchiveId(archive.InnerId);
        DateTimeOffset latestTime = default;
        foreach (ref readonly GachaItem item in items.AsSpan())
        {
            if (item.Time > latestTime)
            {
                latestTime = item.Time;
            }
        }

        string latestTimeText = latestTime != default
            ? $"最新记录 {latestTime.ToLocalTime():yyyy-MM-dd HH:mm}"
            : string.Empty;

        // Offline startup redline: never trigger metadataService.InitializeAsync() automatically.
        if (!metadataService.IsInitialized)
        {
            int count = items.Length;
            await taskContext.SwitchToMainThreadAsync();
            IsGachaMetadataReady = false;
            StatisticsSlim = null;
            GachaLatestTimeText = latestTimeText;
            GachaOfflineSummaryTitle = $"本地已归档 {count} 条祈愿记录";
            GachaOfflineSummaryDetail = "静态元数据尚未初始化（启动零联网）。点击「完整统计 →」前往祈愿页初始化元数据，或直接刷新/导出。";
            Showcase.UpdateRecentFiveStarsOnMainThread([], 0, $"本地已归档 {count} 条，前往祈愿页初始化元数据后展示最近出金");
            return;
        }

        GachaLogServiceMetadataContext metadataContext = await metadataService
            .GetContextAsync<GachaLogServiceMetadataContext>(token)
            .ConfigureAwait(false);

        (GachaStatisticsSlim slim, List<RecentFiveStarSnapshot> recentFiveStars, double avgFiveStar) = ComputeSinglePassSummary(metadataContext, items, uid);

        await taskContext.SwitchToMainThreadAsync();
        StatisticsSlim = slim;
        IsGachaMetadataReady = true;
        GachaLatestTimeText = latestTimeText;
        ApplyStatisticsSlimOnMainThread(slim);
        Showcase.UpdateRecentFiveStarsOnMainThread(
            recentFiveStars,
            avgFiveStar,
            items.Length > 0 ? "当前存档暂无五星出货记录" : "暂无本地祈愿存档");
    }

    private void ApplyStatisticsSlimOnMainThread(GachaStatisticsSlim slim)
    {
        SolidColorBrush normalBrush = new(Color.FromArgb(0xFF, 0x00, 0x78, 0xD4));
        SolidColorBrush softPityBrush = new(Color.FromArgb(0xFF, 0xE6, 0x7E, 0x22));

        TypedWishSummarySlim avatar = slim.AvatarWish;
        AvatarWishPity = Math.Clamp(avatar.LastOrangePull, 0, avatar.GuaranteeOrangeThreshold);
        AvatarWishCountText = $"{avatar.LastOrangePull} / {avatar.GuaranteeOrangeThreshold}";
        bool avatarSoft = avatar.LastOrangePull >= AvatarSoftPityThreshold;
        AvatarWishSubtext = avatarSoft
            ? "已进入软保底"
            : $"距 4★ {Math.Max(1, avatar.GuaranteePurpleThreshold - avatar.LastPurplePull)} 抽";
        AvatarWishBarBrush = avatarSoft ? softPityBrush : normalBrush;

        TypedWishSummarySlim weapon = slim.WeaponWish;
        WeaponWishPity = Math.Clamp(weapon.LastOrangePull, 0, weapon.GuaranteeOrangeThreshold);
        WeaponWishCountText = $"{weapon.LastOrangePull} / {weapon.GuaranteeOrangeThreshold}";
        bool weaponSoft = weapon.LastOrangePull >= WeaponSoftPityThreshold;
        WeaponWishSubtext = weaponSoft
            ? "已进入软保底"
            : $"距 4★ {Math.Max(1, weapon.GuaranteePurpleThreshold - weapon.LastPurplePull)} 抽";
        WeaponWishBarBrush = weaponSoft ? softPityBrush : normalBrush;

        TypedWishSummarySlim standard = slim.StandardWish;
        StandardWishPity = Math.Clamp(standard.LastOrangePull, 0, standard.GuaranteeOrangeThreshold);
        StandardWishCountText = $"{standard.LastOrangePull} / {standard.GuaranteeOrangeThreshold}";
        bool standardSoft = standard.LastOrangePull >= StandardSoftPityThreshold;
        StandardWishSubtext = standardSoft
            ? "已进入软保底"
            : $"距 4★ {Math.Max(1, standard.GuaranteePurpleThreshold - standard.LastPurplePull)} 抽";
        StandardWishBarBrush = standardSoft ? softPityBrush : normalBrush;
    }

    private static (GachaStatisticsSlim Slim, List<RecentFiveStarSnapshot> RecentFiveStars, double AverageFiveStarPulls) ComputeSinglePassSummary(
        GachaLogServiceMetadataContext context,
        ImmutableArray<GachaItem> items,
        string uid)
    {
        int standardOrange = 0;
        int standardPurple = 0;
        int avatarOrange = 0;
        int avatarPurple = 0;
        int weaponOrange = 0;
        int weaponPurple = 0;
        int chronicledOrange = 0;
        int chronicledPurple = 0;

        List<RecentFiveStarSnapshot> allFiveStars = [];
        int totalFiveStarPulls = 0;

        foreach (ref readonly GachaItem item in items.AsSpan())
        {
            INameQualityAccess nameQuality = context.GetNameQualityByItemId(item.ItemId);
            switch (item.QueryType)
            {
                case GachaType.Standard:
                    TrackItem(nameQuality, item.QueryType, ref standardOrange, ref standardPurple, allFiveStars, ref totalFiveStarPulls);
                    break;
                case GachaType.ActivityAvatar:
                case GachaType.SpecialActivityAvatar:
                    TrackItem(nameQuality, item.QueryType, ref avatarOrange, ref avatarPurple, allFiveStars, ref totalFiveStarPulls);
                    break;
                case GachaType.ActivityWeapon:
                    TrackItem(nameQuality, item.QueryType, ref weaponOrange, ref weaponPurple, allFiveStars, ref totalFiveStarPulls);
                    break;
                case GachaType.ActivityCity:
                    TrackItem(nameQuality, item.QueryType, ref chronicledOrange, ref chronicledPurple, allFiveStars, ref totalFiveStarPulls);
                    break;
            }
        }

        TypedWishSummarySlim avatarWish = new(SH.ServiceGachaLogFactoryAvatarWishName, 90, 10)
        {
            LastOrangePull = avatarOrange,
            LastPurplePull = avatarPurple,
        };
        TypedWishSummarySlim weaponWish = new(SH.ServiceGachaLogFactoryWeaponWishName, 80, 10)
        {
            LastOrangePull = weaponOrange,
            LastPurplePull = weaponPurple,
        };
        TypedWishSummarySlim standardWish = new(SH.ServiceGachaLogFactoryPermanentWishName, 90, 10)
        {
            LastOrangePull = standardOrange,
            LastPurplePull = standardPurple,
        };

        GachaStatisticsSlim slim = new()
        {
            Uid = uid,
            AvatarWish = avatarWish,
            WeaponWish = weaponWish,
            StandardWish = standardWish,
        };

        List<RecentFiveStarSnapshot> recent = new(4);
        for (int i = allFiveStars.Count - 1; i >= 0 && recent.Count < 4; --i)
        {
            recent.Add(allFiveStars[i]);
        }

        double average = allFiveStars.Count > 0
            ? (double)totalFiveStarPulls / allFiveStars.Count
            : 0;

        return (slim, recent, average);
    }

    private static void TrackItem(
        INameQualityAccess nameQuality,
        GachaType queryType,
        ref int orangeTracker,
        ref int purpleTracker,
        List<RecentFiveStarSnapshot> fiveStars,
        ref int totalFiveStarPulls)
    {
        switch (nameQuality.Quality)
        {
            case QualityType.QUALITY_ORANGE:
                int pullCount = orangeTracker + 1;
                fiveStars.Add(new(nameQuality.Name, pullCount, queryType));
                totalFiveStarPulls += pullCount;
                orangeTracker = 0;
                ++purpleTracker;
                break;
            case QualityType.QUALITY_PURPLE:
                ++orangeTracker;
                purpleTracker = 0;
                break;
            case QualityType.QUALITY_BLUE:
                ++orangeTracker;
                ++purpleTracker;
                break;
        }
    }
}
