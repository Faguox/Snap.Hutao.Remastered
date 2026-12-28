// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.
// Copyright (c) Millennium-Science-Technology-R-D-Inst. All rights reserved.
// Licensed under the MIT license.

using CommunityToolkit.Mvvm.ComponentModel;
using Snap.Hutao.Remastered.Core.Database;
using Snap.Hutao.Remastered.Core.ExceptionService;
using Snap.Hutao.Remastered.Core.IO;
using Snap.Hutao.Remastered.Core.Logging;
using Snap.Hutao.Remastered.Core.Shell;
using Snap.Hutao.Remastered.Core.Property;
using Snap.Hutao.Remastered.Core.Setting;
using Snap.Hutao.Remastered.Factory.ContentDialog;
using Snap.Hutao.Remastered.Factory.Picker;
using Snap.Hutao.Remastered.Model;
using Snap.Hutao.Remastered.Model.Entity;
using Snap.Hutao.Remastered.Model.Intrinsic;
using Snap.Hutao.Remastered.Service.Game;
using Snap.Hutao.Remastered.Service.Game.AdvancedStart;
using Snap.Hutao.Remastered.Service.Game.AdvancedStart.Model;
using Snap.Hutao.Remastered.Service.Game.FileSystem;
using Snap.Hutao.Remastered.Service.Game.Launching.Invoker;
using Snap.Hutao.Remastered.Service.Game.Locator;
using Snap.Hutao.Remastered.Service.Game.Package;
using Snap.Hutao.Remastered.Service.Game.PathAbstraction;
using Snap.Hutao.Remastered.Service.Game.Preset;
using Snap.Hutao.Remastered.Service.Game.Scheme;
using Snap.Hutao.Remastered.Service.Hutao;
using Snap.Hutao.Remastered.Service.Navigation;
using Snap.Hutao.Remastered.Service.Notification;
using Snap.Hutao.Remastered.Service.SignIn;
using Snap.Hutao.Remastered.Service.User;
using Snap.Hutao.Remastered.UI.Input.LowLevel;
using Snap.Hutao.Remastered.UI.Xaml.Data;
using Snap.Hutao.Remastered.UI.Xaml.View.Dialog;
using Snap.Hutao.Remastered.UI.Xaml.View.Window;
using Snap.Hutao.Remastered.ViewModel.User;
using System.Collections.Immutable;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.IO;
using BindingUser = Snap.Hutao.Remastered.ViewModel.User.User;
using EntityUser = Snap.Hutao.Remastered.Model.Entity.User;

namespace Snap.Hutao.Remastered.ViewModel.Game;

[BindableCustomPropertyProvider]
[Service(ServiceLifetime.Singleton)]
public sealed partial class LaunchGameViewModel : Abstraction.ViewModel,
    IViewModelSupportLaunchExecution,
    INavigationRecipient,
    IRecipient<UserAndUidChangedMessage>,
    IRecipient<UserRemovedMessage>,
    IRecipient<SignInStatusChangedMessage>
{
    private readonly IGameLocatorFactory gameLocatorFactory;
    private readonly IServiceProvider serviceProvider;
    private readonly IGameService gameService;
    private readonly IUserService userService;
    private readonly ISignInService signInService;
    private readonly UserViewModel userViewModel;
    private readonly ITaskContext taskContext;
    private readonly IMessenger messenger;
    private readonly HutaoUserOptions hutaoUserOptions;
    private readonly IFileSystemPickerInteraction fileSystemPickerInteraction;
    private readonly AdvancedStartDelayedProgramStore store;
    private readonly IShellLinkInterop shellLinkInterop;
    private readonly ILaunchGamePresetService launchGamePresetService;
    private readonly IAdvancedStartProgramLauncher advancedStartProgramLauncher;

    private bool isHoyolabAccountSubscribed;
    private AdvancedDbCollectionView<BindingUser, EntityUser>? observedHoyolabUsers;
    private string? lastQueriedSignInKey;
    private CancellationTokenSource? signInQueryCts;

    [GeneratedConstructor]
    public partial LaunchGameViewModel(IServiceProvider serviceProvider);

    public partial GamePackageInstallViewModel GamePackageInstallViewModel { get; }

    public partial GamePackageViewModel GamePackageViewModel { get; }

    public partial LaunchStatusOptions LaunchStatusOptions { get; }

    public partial LowLevelKeyOptions LowLevelKeyOptions { get; }

    public partial LaunchOptions LaunchOptions { get; }

    public partial LaunchGameShared Shared { get; }

    public UserViewModel UserViewModel { get => userViewModel; }

    [ObservableProperty]
    public partial bool HasHoyolabUsers { get; private set; }

    [ObservableProperty]
    public partial bool HasCurrentHoyolabAccount { get; private set; }

    [ObservableProperty]
    public partial bool HasCurrentHoyolabGameRoles { get; private set; }

    [ObservableProperty]
    public partial string CurrentHoyolabAccountName { get; private set; } = "尚未登录米游社账号";

    [ObservableProperty]
    public partial string CurrentHoyolabAccountDetail { get; private set; } = "点击上方「登录米游社账号」扫码登录后，即可在此查看当前账号并选择启动登录账号。";

    [ObservableProperty]
    public partial string CurrentHoyolabAccountStatus { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string SignInStatusText { get; private set; } = "正在等待账号信息…";

    [ObservableProperty]
    public partial string SignInButtonText { get; private set; } = "立即签到";

    [ObservableProperty]
    public partial bool CanClaimSignIn { get; private set; }

    [ObservableProperty]
    public partial bool IsSignInBusy { get; private set; }

    public ImmutableArray<LaunchScheme> KnownSchemes
    {
        get => field;
        private set => SetProperty(ref field, value);
    } = KnownLaunchSchemes.SelectableValues;

    public string AdvancedStartProgramPath
    {
        get => field;
        private set => SetProperty(ref field, value);
    } = string.Empty;

    LaunchScheme? IViewModelSupportLaunchExecution.TargetScheme { get => TargetSchemeFilteredGameAccountsView.Scheme; }

    LaunchScheme? IViewModelSupportLaunchExecution.CurrentScheme { get => Shared.GetCurrentLaunchSchemeFromConfigurationFile(); }

    GameAccount? IViewModelSupportLaunchExecution.GameAccount { get => TargetSchemeFilteredGameAccountsView.View?.CurrentItem; }

    public LaunchSchemeFilteredGameAccountsView TargetSchemeFilteredGameAccountsView { get => field ??= new(IsViewUnloaded, gameService, taskContext, messenger); private set; }

    public IObservableProperty<NameValue<PlatformType>?> SelectedPlatformType { get => field ??= LaunchOptions.PlatformType.AsNameValue(LaunchOptions.PlatformTypes); }

    public IObservableProperty<GamePathEntry?> GamePathEntry { get => field ??= LaunchOptions.GamePathEntry.SetWithCondition(static (value, unloaded) => !unloaded.Value && value is not null, IsViewUnloaded); }

    public IReadOnlyObservableProperty<string> DisplayGamePath { get => field ??= Property.Observe(LaunchOptions.GamePathEntry, static entry => SH.FormatViewModelLaunchGameDisplayGamePath(entry?.Path)); }

    public IReadOnlyObservableProperty<bool> GamePathEntryValid { get => field ??= Property.Observe(LaunchOptions.GamePathEntry, static entry => !string.IsNullOrEmpty(entry?.Path)).WithValueChangedCallback(static (v, vm) => vm.HandleGamePathEntryChangeAsync().SafeForget(), this); }


    [ObservableProperty]
    public partial ImmutableArray<LaunchGamePresetConfig> PresetConfigs { get; private set; } = [];

    private LaunchGamePresetConfig? selectedPresetConfig;
    private bool isApplyingPreset;
    private bool isPresetOptionSubscribed;

    public LaunchGamePresetConfig? SelectedPresetConfig
    {
        get => selectedPresetConfig;
        set
        {
            if (!SetProperty(ref selectedPresetConfig, value))
            {
                return;
            }

            if (isApplyingPreset || value is null)
            {
                return;
            }

            ApplyPresetConfig(value);
        }
    }

    // Delayed programs
    public ObservableCollection<AdvancedStartDelayedProgramEntry> Entries { get; private set => SetProperty(ref field, value); } = [];

    private AdvancedStartDelayedProgramEntry? selectedDelayedProgramEntry;

    public AdvancedStartDelayedProgramEntry? SelectedDelayedProgramEntry
    {
        get => selectedDelayedProgramEntry;
        set => SetProperty(ref selectedDelayedProgramEntry, value);
    }

    public bool IsDeveloperAndLoggedIn => hutaoUserOptions.IsLoggedIn && hutaoUserOptions.IsDeveloper;

    public async ValueTask<bool> ReceiveAsync(INavigationExtraData data, CancellationToken token)
    {
        if (!await Initialization.Task.ConfigureAwait(false))
        {
            return false;
        }

        if (data is LaunchGameExtraData { TypedData: { } uid })
        {
            return await userService.SetCurrentUserByUidAsync(uid).ConfigureAwait(false);
        }

        if (data is LaunchGameAutoLaunchData { TypedData: { } uidData })
        {
            if (uidData.Length > 0)
            {
                bool result = await userService.SetCurrentUserByUidAsync(uidData).ConfigureAwait(false);
                if (!result)
                {
                    return false;
                }
            }

            // Initialization is complete; fire-and-forget the auto-launch
            LaunchAsync().SafeForget();
            return true;
        }

        return false;
    }

    [SuppressMessage("", "SH003")]
    public async Task HandleGamePathEntryChangeAsync()
    {
        try
        {
            using (await EnterCriticalSectionAsync().ConfigureAwait(false))
            {
                LaunchScheme? currentScheme = GamePathEntry.Value is not null
                    ? Shared.GetCurrentLaunchSchemeFromConfigurationFile()
                    : default;

                await taskContext.SwitchToMainThreadAsync();

                // Keep the installed compat-only scheme listed, otherwise the ComboBox would clear the selection.
                KnownSchemes = currentScheme is { IsNotCompatOnly: false }
                    ? [currentScheme, .. KnownLaunchSchemes.SelectableValues]
                    : KnownLaunchSchemes.SelectableValues;
                await TargetSchemeFilteredGameAccountsView.SetAsync(currentScheme).ConfigureAwait(true);
            }
        }
        catch (HutaoException ex)
        {
            messenger.Send(InfoBarMessage.Error(ex));
        }
    }

    ValueTask<BlockDeferral<PackageConvertStatus>> IViewModelSupportLaunchExecution.CreateConvertBlockDeferralAsync()
    {
        return BlockDeferral<PackageConvertStatus>.CreateAsync<LaunchGamePackageConvertDialog>(serviceProvider, static (state, dialog) => dialog.State = state);
    }

    private readonly object delayedSaveGate = new();
    private CancellationTokenSource? delayedSaveCts;
    protected override async ValueTask<bool> LoadOverrideAsync(CancellationToken token)
    {
        GameLifeCycle.ObserveGameRunningAsync(taskContext, token).SafeForget();
        AdvancedStartProgramPath = LocalSetting.Get(SettingKeys.LaunchAdvancedStartProgramPath, string.Empty);

        // Load delayed program entries
        try
        {
            Entries = store.Load();
        }
        catch
        {
            Entries = [];
        }

        WireEntries(Entries);

        if (LaunchOptions.GamePathEntries.Value.IsDefaultOrEmpty)
        {
            await serviceProvider.GetRequiredService<IGamePathService>().SilentLocateAllGamePathAsync().ConfigureAwait(false);
        }

        await HandleGamePathEntryChangeAsync().ConfigureAwait(false);
        await LoadPresetConfigsAsync().ConfigureAwait(false);
        await EnsureHoyolabAccountSubscriptionsAsync().ConfigureAwait(false);
        LoadHoyolabUsersAsync().SafeForget();
        Shared.ResumeLaunchExecutionAsync(this).SafeForget();

        return true;
    }

    public void Receive(UserAndUidChangedMessage message)
    {
        ScheduleHoyolabAccountSummaryRefresh();
    }

    public void Receive(UserRemovedMessage message)
    {
        ScheduleHoyolabAccountSummaryRefresh();
    }

    public void Receive(SignInStatusChangedMessage message)
    {
        taskContext.BeginInvokeOnMainThread(() =>
        {
            if (userViewModel.Users?.CurrentItem is { } currentUser
                && currentUser.Entity.InnerId == message.UserAndUid.User.InnerId
                && currentUser.UserGameRoles?.CurrentItem is { } role
                && string.Equals(role.GameUid, message.UserAndUid.Uid.Value, StringComparison.Ordinal))
            {
                ApplySignInStatusOnMainThread(message.Status);
            }
        });
    }

    private async Task EnsureHoyolabAccountSubscriptionsAsync()
    {
        await taskContext.SwitchToMainThreadAsync();
        if (!isHoyolabAccountSubscribed)
        {
            userViewModel.PropertyChanged += OnUserViewModelPropertyChanged;
            LaunchOptions.UsingHoyolabAccount.PropertyChanged += OnUsingHoyolabAccountChanged;
            isHoyolabAccountSubscribed = true;
        }

        AttachObservedHoyolabUsers(userViewModel.Users);
        UpdateHoyolabAccountSummaryOnMainThread();
    }

    private async Task LoadHoyolabUsersAsync()
    {
        try
        {
            await userViewModel.EnsureLoadedAsync().ConfigureAwait(false);
            await taskContext.SwitchToMainThreadAsync();
            AttachObservedHoyolabUsers(userViewModel.Users);
            UpdateHoyolabAccountSummaryOnMainThread();
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            messenger.Send(InfoBarMessage.Error(ex));
        }
    }

    private void OnUserViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(UserViewModel.Users))
        {
            ScheduleHoyolabAccountSummaryRefresh();
        }
    }

    private void OnUsingHoyolabAccountChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(IObservableProperty<bool>.Value))
        {
            ScheduleHoyolabAccountSummaryRefresh();
        }
    }

    private void OnObservedHoyolabUsersCurrentChanged(object? sender, object? e)
    {
        ScheduleHoyolabAccountSummaryRefresh();
    }

    private void AttachObservedHoyolabUsers(AdvancedDbCollectionView<BindingUser, EntityUser>? users)
    {
        if (ReferenceEquals(observedHoyolabUsers, users))
        {
            return;
        }

        AdvancedCollectionViewCurrentChanged.Detach(observedHoyolabUsers, OnObservedHoyolabUsersCurrentChanged);
        observedHoyolabUsers = users;
        AdvancedCollectionViewCurrentChanged.Attach(observedHoyolabUsers, OnObservedHoyolabUsersCurrentChanged);
    }

    private void ScheduleHoyolabAccountSummaryRefresh()
    {
        taskContext.BeginInvokeOnMainThread(() =>
        {
            AttachObservedHoyolabUsers(userViewModel.Users);
            UpdateHoyolabAccountSummaryOnMainThread();
        });
    }

    private void UpdateHoyolabAccountSummaryOnMainThread()
    {
        AdvancedDbCollectionView<BindingUser, EntityUser>? users = userViewModel.Users;
        int userCount = users?.Count ?? 0;
        BindingUser? currentUser = users?.CurrentItem;

        HasHoyolabUsers = userCount > 0;
        HasCurrentHoyolabAccount = currentUser is not null;
        HasCurrentHoyolabGameRoles = currentUser?.UserGameRoles is { Count: > 0 };

        if (currentUser is null)
        {
            CurrentHoyolabAccountName = "尚未登录米游社账号";
            CurrentHoyolabAccountDetail = "点击上方「登录米游社账号」扫码登录后，即可在此查看当前账号并选择启动登录账号。";
            CurrentHoyolabAccountStatus = LaunchOptions.UsingHoyolabAccount.Value
                ? "已开启米游社用户登录，但当前没有已登录的账号。"
                : string.Empty;
            ResetSignInStatusOnMainThread("请先登录米游社账号");
            return;
        }

        string regionTag = currentUser.IsOversea ? "HoYoLAB" : "米游社";
        CurrentHoyolabAccountName = $"{currentUser.DisplayName}（{regionTag}）";

        string bbsUid = currentUser.UserInfo?.Uid ?? currentUser.Entity.Aid ?? "-";
        if (currentUser.UserGameRoles?.CurrentItem is { } role)
        {
            CurrentHoyolabAccountDetail = $"通行证 UID: {bbsUid} · 当前角色: {role.Nickname}（UID {role.GameUid} · {role.Description}）";
            string signInKey = $"{currentUser.Entity.InnerId:N}:{role.GameUid}";
            if (!string.Equals(lastQueriedSignInKey, signInKey, StringComparison.Ordinal))
            {
                lastQueriedSignInKey = signInKey;
                QuerySignInStatusAsync(UserAndUid.From(currentUser.Entity, role)).SafeForget();
            }
        }
        else
        {
            CurrentHoyolabAccountDetail = $"通行证 UID: {bbsUid} · 共保存 {userCount} 个账号";
            ResetSignInStatusOnMainThread("当前账号尚未加载游戏角色");
        }

        CurrentHoyolabAccountStatus = LaunchOptions.UsingHoyolabAccount.Value
            ? "启动游戏时将使用此账号自动登录"
            : "已选中账号；开启上方「使用 米游社 / HoYoLAB 用户登录」后将使用此账号启动";
    }

    private void ResetSignInStatusOnMainThread(string statusText)
    {
        lastQueriedSignInKey = null;
        signInQueryCts?.Cancel();
        signInQueryCts?.Dispose();
        signInQueryCts = null;
        IsSignInBusy = false;
        CanClaimSignIn = false;
        SignInButtonText = "立即签到";
        SignInStatusText = statusText;
    }

    private async Task QuerySignInStatusAsync(UserAndUid userAndUid)
    {
        signInQueryCts?.Cancel();
        signInQueryCts?.Dispose();
        CancellationTokenSource cts = CancellationTokenSource.CreateLinkedTokenSource(CancellationToken);
        signInQueryCts = cts;

        await taskContext.SwitchToMainThreadAsync();
        IsSignInBusy = true;
        CanClaimSignIn = false;
        SignInStatusText = "正在向米游社服务端查询今日签到状态…";

        try
        {
            SignInStatus status = await signInService.GetSignInStatusAsync(userAndUid, cts.Token).ConfigureAwait(false);
            if (cts.Token.IsCancellationRequested)
            {
                return;
            }

            await taskContext.SwitchToMainThreadAsync();
            ApplySignInStatusOnMainThread(status);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            await taskContext.SwitchToMainThreadAsync();
            IsSignInBusy = false;
            CanClaimSignIn = true;
            SignInButtonText = "立即签到";
            SignInStatusText = $"查询签到状态失败：{ex.Message}";
        }
    }

    private void ApplySignInStatusOnMainThread(SignInStatus status)
    {
        IsSignInBusy = false;
        if (status.IsSignedIn)
        {
            CanClaimSignIn = false;
            SignInButtonText = "今日已签到";
            SignInStatusText = status.Message;
        }
        else if (status.IsRequestSucceeded)
        {
            CanClaimSignIn = true;
            SignInButtonText = "立即签到";
            SignInStatusText = status.Message;
        }
        else
        {
            CanClaimSignIn = true;
            SignInButtonText = "重试签到";
            SignInStatusText = string.IsNullOrWhiteSpace(status.Message) ? "未能确认签到状态，可点击重试或使用网页签到" : status.Message;
        }
    }

    private async Task LoadPresetConfigsAsync()
    {
        ImmutableArray<LaunchGamePresetConfig> configs = launchGamePresetService.GetAllPresetConfigs();
        LaunchGamePresetConfig? active = launchGamePresetService.GetActivePresetConfig();

        await taskContext.SwitchToMainThreadAsync();
        if (!isPresetOptionSubscribed)
        {
            LaunchGamePresetSettings.Subscribe(LaunchOptions, OnPresetScopedOptionChanged);
            isPresetOptionSubscribed = true;
        }

        ApplyPresetConfigs(configs, active?.InnerId);
    }

    private void OnPresetScopedOptionChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (isApplyingPreset || selectedPresetConfig is not { } config || config.InnerId == Guid.Empty)
        {
            return;
        }

        try
        {
            string settingsJson = LaunchGamePresetSettings.Capture(LaunchOptions).ToJson();
            if (string.Equals(config.SettingsJson, settingsJson, StringComparison.Ordinal))
            {
                return;
            }

            config.SettingsJson = settingsJson;
            launchGamePresetService.SavePresetConfig(config);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            messenger.Send(InfoBarMessage.Error(ex));
        }
    }

    private void RefreshPresetConfigs(Guid? selectedId)
    {
        ImmutableArray<LaunchGamePresetConfig> configs = launchGamePresetService.GetAllPresetConfigs();
        ApplyPresetConfigs(configs, selectedId);
    }

    private void ApplyPresetConfigs(ImmutableArray<LaunchGamePresetConfig> configs, Guid? selectedId)
    {
        isApplyingPreset = true;
        try
        {
            SelectedPresetConfig = null;
            PresetConfigs = configs;
            SelectedPresetConfig = selectedId is { } id && id != Guid.Empty
                ? configs.FirstOrDefault(c => c.InnerId == id)
                : null;
        }
        finally
        {
            isApplyingPreset = false;
        }
    }

    private void ApplyPresetConfig(LaunchGamePresetConfig config)
    {
        try
        {
            LaunchGamePresetSettings? settings = LaunchGamePresetSettings.TryFromJson(config.SettingsJson);
            if (settings is null)
            {
                return;
            }

            isApplyingPreset = true;
            try
            {
                settings.ApplyTo(LaunchOptions);
            }
            finally
            {
                isApplyingPreset = false;
            }

            if (config.InnerId != Guid.Empty)
            {
                launchGamePresetService.SavePresetConfig(config);
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            messenger.Send(InfoBarMessage.Error(ex));
        }
    }

    [Command("ConfigureLaunchPresetCommand")]
    private async Task ConfigureLaunchPresetAsync()
    {
        SentrySdk.AddBreadcrumb(BreadcrumbFactory.CreateUI("Configure launch preset", "LaunchGameViewModel.Command"));

        ImmutableArray<LaunchGamePresetConfig> configs = launchGamePresetService.GetAllPresetConfigs();
        LaunchGamePresetConfig? active = SelectedPresetConfig ?? launchGamePresetService.GetActivePresetConfig();
        string currentSettingsJson = LaunchGamePresetSettings.Capture(LaunchOptions).ToJson();

        LaunchGamePresetConfig? result;
        using (IServiceScope scope = serviceProvider.CreateScope())
        {
            LaunchGamePresetConfigDialog dialog = await scope.ServiceProvider
                .GetRequiredService<IContentDialogFactory>()
                .CreateInstanceAsync<LaunchGamePresetConfigDialog>(scope.ServiceProvider)
                .ConfigureAwait(false);
            result = await dialog.GetInputAsync(configs, active, currentSettingsJson, launchGamePresetService.DeletePresetConfig).ConfigureAwait(false);
        }

        if (result is null)
        {
            return;
        }

        if (!result.IsTransient)
        {
            result = launchGamePresetService.SavePresetConfig(result);
        }

        await taskContext.SwitchToMainThreadAsync();
        LaunchGamePresetSettings? settings = LaunchGamePresetSettings.TryFromJson(result.SettingsJson);
        if (settings is not null)
        {
            isApplyingPreset = true;
            try
            {
                settings.ApplyTo(LaunchOptions);
            }
            finally
            {
                isApplyingPreset = false;
            }
        }

        RefreshPresetConfigs(result.InnerId == Guid.Empty ? null : result.InnerId);
    }

    private void WireEntries(ObservableCollection<AdvancedStartDelayedProgramEntry> entries)
    {
        entries.CollectionChanged += Entries_CollectionChanged;

        foreach (AdvancedStartDelayedProgramEntry entry in entries)
        {
            entry.PropertyChanged += Entry_PropertyChanged;
        }
    }

    private void Entries_CollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.NewItems is not null)
        {
            foreach (object item in e.NewItems)
            {
                if (item is AdvancedStartDelayedProgramEntry added)
                {
                    added.PropertyChanged += Entry_PropertyChanged;
                }
            }
        }

        if (e.OldItems is not null)
        {
            foreach (object item in e.OldItems)
            {
                if (item is AdvancedStartDelayedProgramEntry removed)
                {
                    removed.PropertyChanged -= Entry_PropertyChanged;
                }
            }
        }

        ScheduleDelayedSave();
    }

    private void Entry_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        // Name / Path / DelaySeconds 任一变化都触发保存
        ScheduleDelayedSave();
    }

    private void ScheduleDelayedSave()
    {
        CancellationTokenSource? previous;

        lock (delayedSaveGate)
        {
            previous = delayedSaveCts;
            delayedSaveCts = new CancellationTokenSource();
        }

        previous?.Cancel();

        CancellationToken token = delayedSaveCts!.Token;

        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(TimeSpan.FromMilliseconds(500), token).ConfigureAwait(false);
                store.Save(Entries);
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                messenger.Send(InfoBarMessage.Error(ex));
            }
        });
    }

    [Command("IdentifyMonitorsCommand")]
    private static async Task IdentifyMonitorsAsync()
    {
        SentrySdk.AddBreadcrumb(BreadcrumbFactory.CreateUI("Identify monitors", "LaunchGameViewModel.Command"));
        await IdentifyMonitorWindow.IdentifyAllMonitorsAsync(3).ConfigureAwait(false);
    }

    [Command("PickGamePathCommand")]
    private async Task PickGamePathAsync()
    {
        SentrySdk.AddBreadcrumb(BreadcrumbFactory.CreateUI("Set game path by picker", "LaunchGameViewModel.Command"));
        if (await gameLocatorFactory.LocateSingleAsync(GameLocationSourceKind.Manual).ConfigureAwait(false) is not (true, var path))
        {
            return;
        }

        await taskContext.SwitchToMainThreadAsync();
        LaunchOptions.PerformGamePathEntrySynchronization(path);
    }

    [Command("ResetGamePathCommand")]
    private void ResetGamePath()
    {
        SentrySdk.AddBreadcrumb(BreadcrumbFactory.CreateUI("Reset game path", "LaunchGameViewModel.Command"));
        LaunchOptions.GamePathEntry.Value = default;
        _ = 1;
    }

    [Command("RemoveGamePathEntryCommand")]
    private void RemoveGamePathEntry(GamePathEntry? entry)
    {
        SentrySdk.AddBreadcrumb(BreadcrumbFactory.CreateUI("Remove game path", "LaunchGameViewModel.Command"));
        LaunchOptions.RemoveGamePathEntry(entry);
    }

    [Command("RemoveAspectRatioCommand")]
    private void RemoveAspectRatio(AspectRatio? aspectRatio)
    {
        SentrySdk.AddBreadcrumb(BreadcrumbFactory.CreateUI("Remove aspect ratio", "LaunchGameViewModel.Command"));
        if (aspectRatio is null)
        {
            return;
        }

        if (aspectRatio.Equals(LaunchOptions.SelectedAspectRatio))
        {
            LaunchOptions.SelectedAspectRatio = default;
        }

        LaunchOptions.AspectRatios.Remove(aspectRatio);
    }

    [Command("LaunchCommand")]
    private async Task LaunchAsync()
    {
        SentrySdk.AddBreadcrumb(BreadcrumbFactory.CreateUI("Launch game", "LaunchGameViewModel.Command"));

        if (LaunchOptions.AdvancedStartDelayedOnGameLaunch.Value)
        {
            Shared.LaunchAdvancedDelayedAsync().SafeForget();
        }

        UserAndUid? userAndUid = await userService.GetCurrentUserAndUidAsync().ConfigureAwait(false);
        await Shared.DefaultLaunchExecutionAsync(this, userAndUid).ConfigureAwait(false);
        await RemoveConvertedCompatSchemeAsync().ConfigureAwait(false);
    }

    [Command("CreateGameLaunchShortcutCommand")]
    private void CreateGameLaunchShortcut()
    {
        SentrySdk.AddBreadcrumb(BreadcrumbFactory.CreateUI("Create game launch shortcut", "LaunchGameViewModel.Command"));

        _ = shellLinkInterop.TryCreateGameLaunchShortcut()
            ? messenger.Send(InfoBarMessage.Success(SH.ViewModelSettingActionComplete))
            : messenger.Send(InfoBarMessage.Warning(SH.ViewModelSettingCreateDesktopShortcutFailed));
    }

    [Command("ConvertCommand")]
    private async Task ConvertAsync()
    {
        SentrySdk.AddBreadcrumb(BreadcrumbFactory.CreateUI("Convert game server", "LaunchGameViewModel.Command"));
        await Shared.ConvertLaunchExecutionAsync(this).ConfigureAwait(false);
        await RemoveConvertedCompatSchemeAsync().ConfigureAwait(false);
    }

    // A same-region conversion does not change the game path, so the list is not refreshed by HandleGamePathEntryChangeAsync.
    private async ValueTask RemoveConvertedCompatSchemeAsync()
    {
        if (KnownSchemes == KnownLaunchSchemes.SelectableValues)
        {
            return;
        }

        try
        {
            using (await EnterCriticalSectionAsync().ConfigureAwait(false))
            {
                if (Shared.GetCurrentLaunchSchemeFromConfigurationFile(false) is not { IsNotCompatOnly: true } currentScheme)
                {
                    return;
                }

                await taskContext.SwitchToMainThreadAsync();

                // Replacing the list clears the ComboBox selection, so restore it afterwards.
                LaunchScheme targetScheme = TargetSchemeFilteredGameAccountsView.Scheme is { IsNotCompatOnly: true } scheme ? scheme : currentScheme;
                KnownSchemes = KnownLaunchSchemes.SelectableValues;
                await TargetSchemeFilteredGameAccountsView.SetAsync(targetScheme).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            // The view has been unloaded, the list is rebuilt on next load.
        }
        catch (HutaoException ex)
        {
            messenger.Send(InfoBarMessage.Error(ex));
        }
    }

    [Command("LoginByHoyolabCommand")]
    private async Task LoginByHoyolabAsync()
    {
        SentrySdk.AddBreadcrumb(BreadcrumbFactory.CreateUI("Login by HoYoLAB QR code", "LaunchGameViewModel.Command"));
        await userViewModel.LoginByQRCodeFromLaunchPageAsync().ConfigureAwait(false);
        ScheduleHoyolabAccountSummaryRefresh();
    }

    [Command("RefreshHoyolabUsersCommand")]
    private async Task RefreshHoyolabUsersAsync()
    {
        SentrySdk.AddBreadcrumb(BreadcrumbFactory.CreateUI("Refresh HoYoLAB users", "LaunchGameViewModel.Command"));
        await userViewModel.RefreshUsersFromLaunchPageAsync().ConfigureAwait(false);
        ScheduleHoyolabAccountSummaryRefresh();
    }

    [Command("RemoveHoyolabUserCommand")]
    private async Task RemoveHoyolabUserAsync(BindingUser? user)
    {
        SentrySdk.AddBreadcrumb(BreadcrumbFactory.CreateUI("Remove HoYoLAB user", "LaunchGameViewModel.Command"));
        if (user is null)
        {
            return;
        }

        await userViewModel.RemoveUserFromLaunchPageAsync(user).ConfigureAwait(false);
        ScheduleHoyolabAccountSummaryRefresh();
    }

    [Command("ClaimSignInCommand")]
    private async Task ClaimSignInAsync()
    {
        SentrySdk.AddBreadcrumb(BreadcrumbFactory.CreateUI("Claim MiHoYo daily sign-in", "LaunchGameViewModel.Command"));

        if (await userService.GetCurrentUserAndUidAsync().ConfigureAwait(false) is not { } userAndUid)
        {
            messenger.Send(InfoBarMessage.Warning(SH.MustSelectUserAndUid));
            return;
        }

        await taskContext.SwitchToMainThreadAsync();
        IsSignInBusy = true;
        CanClaimSignIn = false;
        SignInButtonText = "签到中…";
        SignInStatusText = "正在请求米游社签到并向服务端核验结果…";

        try
        {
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
            IsSignInBusy = false;
            CanClaimSignIn = true;
            SignInButtonText = "立即签到";
        }
        catch (Exception ex)
        {
            await taskContext.SwitchToMainThreadAsync();
            IsSignInBusy = false;
            CanClaimSignIn = true;
            SignInButtonText = "重试签到";
            SignInStatusText = $"签到异常：{ex.Message}";
            messenger.Send(InfoBarMessage.Error(ex));
        }
    }

    [Command("RefreshSignInStatusCommand")]
    private async Task RefreshSignInStatusAsync()
    {
        SentrySdk.AddBreadcrumb(BreadcrumbFactory.CreateUI("Refresh MiHoYo daily sign-in status", "LaunchGameViewModel.Command"));

        if (await userService.GetCurrentUserAndUidAsync().ConfigureAwait(false) is not { } userAndUid)
        {
            messenger.Send(InfoBarMessage.Warning(SH.MustSelectUserAndUid));
            return;
        }

        await QuerySignInStatusAsync(userAndUid).ConfigureAwait(false);
    }

    [Command("OpenSignInWebPageCommand")]
    private async Task OpenSignInWebPageAsync()
    {
        SentrySdk.AddBreadcrumb(BreadcrumbFactory.CreateUI("Open MiHoYo sign-in web page", "LaunchGameViewModel.Command"));

        if (await userService.GetCurrentUserAndUidAsync().ConfigureAwait(false) is null)
        {
            messenger.Send(InfoBarMessage.Warning(SH.MustSelectUserAndUid));
            return;
        }

        await signInService.OpenWebView2SignInAsync().ConfigureAwait(false);
    }

    [Command("DetectGameAccountCommand")]
    private async Task DetectGameAccountAsync()
    {
        SentrySdk.AddBreadcrumb(BreadcrumbFactory.CreateUI("Detect registry game account", "LaunchGameViewModel.Command"));

        try
        {
            if (TargetSchemeFilteredGameAccountsView.Scheme is null)
            {
                messenger.Send(InfoBarMessage.Error(SH.ViewModelLaunchGameSchemeNotSelected));
                return;
            }

            if (TargetSchemeFilteredGameAccountsView.View is null)
            {
                return;
            }

            GameAccount? currentAccount = await gameService.DetectGameAccountAsync(TargetSchemeFilteredGameAccountsView.Scheme, async (suggestedName) =>
            {
                using (IServiceScope scope = serviceProvider.CreateScope())
                {
                    LaunchGameAccountNameDialog dialog = await scope.ServiceProvider
                        .GetRequiredService<IContentDialogFactory>()
                        .CreateInstanceAsync<LaunchGameAccountNameDialog>(scope.ServiceProvider, suggestedName)
                        .ConfigureAwait(false);
                    return await dialog.GetInputNameAsync().ConfigureAwait(false);
                }
            }).ConfigureAwait(false);

            if (currentAccount is not null)
            {
                await taskContext.SwitchToMainThreadAsync();
                TargetSchemeFilteredGameAccountsView.View.MoveCurrentTo(currentAccount);
            }
        }
        catch (Exception ex)
        {
            messenger.Send(InfoBarMessage.Error(ex));
        }
    }

    [Command("ModifyGameAccountCommand")]
    private async Task ModifyGameAccountAsync(GameAccount? gameAccount)
    {
        SentrySdk.AddBreadcrumb(BreadcrumbFactory.CreateUI("Modify registry game account", "LaunchGameViewModel.Command"));

        if (gameAccount is null)
        {
            return;
        }

        await gameService.ModifyGameAccountAsync(gameAccount, async originalName =>
        {
            using (IServiceScope scope = serviceProvider.CreateScope())
            {
                LaunchGameAccountNameDialog dialog = await scope.ServiceProvider
                    .GetRequiredService<IContentDialogFactory>()
                    .CreateInstanceAsync<LaunchGameAccountNameDialog>(scope.ServiceProvider, originalName)
                    .ConfigureAwait(false);

                return await dialog.GetInputNameAsync().ConfigureAwait(false);
            }
        }).ConfigureAwait(false);
    }

    [Command("RemoveGameAccountCommand")]
    private async Task RemoveGameAccountAsync(GameAccount? gameAccount)
    {
        SentrySdk.AddBreadcrumb(BreadcrumbFactory.CreateUI("Remove registry game account", "LaunchGameViewModel.Command"));

        if (gameAccount is null)
        {
            return;
        }

        await gameService.RemoveGameAccountAsync(gameAccount).ConfigureAwait(false);
    }

    [Command("OpenScreenshotFolderCommand")]
    private async Task OpenScreenshotFolderAsync()
    {
        SentrySdk.AddBreadcrumb(BreadcrumbFactory.CreateUI("Open screenshot folder", "LaunchGameViewModel.Command"));

        const string LockTrace = $"{nameof(LaunchGameViewModel)}.{nameof(OpenScreenshotFolderAsync)}";
        if (LaunchOptions.TryGetGameFileSystem(LockTrace, out IGameFileSystem? gameFileSystem) is not GameFileSystemErrorKind.None)
        {
            return;
        }

        ArgumentNullException.ThrowIfNull(gameFileSystem);
        using (gameFileSystem)
        {
            Directory.CreateDirectory(gameFileSystem.ScreenShotDirectory);
            await Windows.System.Launcher.LaunchFolderPathAsync(gameFileSystem.ScreenShotDirectory);
        }
    }

    private int isLaunchingGameProcess;
    private int isKillingGameProcess;

    [Command("KillGameProcessCommand")]
    private async Task KillGameProcess()
    {
        if (!LaunchOptions.CanKillGameProcess.Value)
        {
            return;
        }

        await GameLifeCycle.TryKillGameProcessAsync(taskContext, allowElevationFallback: true).ConfigureAwait(false);
    }

    [Command("LaunchOrKillGameProcessCommand")]
    private void LaunchOrKillGameProcess()
    {
        // Keep the unified button enabled while the game process runs: awaiting LaunchAsync
        // inside an AsyncRelayCommand would hold CanExecute() == false until the game exits,
        // graying out the "结束游戏" button for the entire session.
        if (LaunchOptions.IsGameRunning.Value)
        {
            if (!LaunchOptions.CanKillGameProcess.Value)
            {
                messenger.Send(InfoBarMessage.Warning("当前权限不足，无法结束游戏进程。请以管理员身份运行工具箱后重试。"));
                return;
            }

            if (Interlocked.CompareExchange(ref isKillingGameProcess, 1, 0) is not 0)
            {
                return;
            }

            KillGameProcessFromUnifiedButtonAsync().SafeForget();
            return;
        }

        if (AbstractLaunchExecutionInvoker.Invoking() || Interlocked.CompareExchange(ref isLaunchingGameProcess, 1, 0) is not 0)
        {
            return;
        }

        LaunchFromUnifiedButtonAsync().SafeForget();
    }

    private async Task LaunchFromUnifiedButtonAsync()
    {
        try
        {
            await LaunchAsync().ConfigureAwait(false);
        }
        finally
        {
            Volatile.Write(ref isLaunchingGameProcess, 0);
        }
    }

    private async Task KillGameProcessFromUnifiedButtonAsync()
    {
        try
        {
            await KillGameProcess().ConfigureAwait(false);
        }
        finally
        {
            Volatile.Write(ref isKillingGameProcess, 0);
        }
    }

    [Command("LaunchAdvancedCommand")]
    private async Task LaunchAdvancedAsync()
    {
        SentrySdk.AddBreadcrumb(BreadcrumbFactory.CreateUI("Launch advanced start program", "LaunchGameViewModel.Command"));

        try
        {
            string programPath = LocalSetting.Get(SettingKeys.LaunchAdvancedStartProgramPath, string.Empty);
            if (string.IsNullOrWhiteSpace(programPath))
            {
                messenger.Send(InfoBarMessage.Warning(SH.ViewModelLaunchGameAdvancedStartProgramPathNotSet));
                return;
            }

            if (!advancedStartProgramLauncher.IsAvailable(programPath))
            {
                messenger.Send(InfoBarMessage.Error(SH.ViewModelLaunchGameAdvancedStartProgramNotExists, programPath));
                return;
            }

            advancedStartProgramLauncher.Launch(programPath);
            messenger.Send(InfoBarMessage.Success(SH.ViewModelLaunchGameAdvancedStartProgramLaunched));

            if (LaunchOptions.AdvancedStartDelayedOnAdvancedStart.Value)
            {
                Shared.LaunchAdvancedDelayedAsync().SafeForget();
            }
        }
        catch (Exception ex)
        {
            // For UAC user cancel it's a ex too, need a way to...
            messenger.Send(InfoBarMessage.Error(ex));
        }
    }

    [Command("LaunchAdvancedDelayedCommand")]
    private Task LaunchAdvancedDelayedCommandAsync()
    {
        Shared.LaunchAdvancedDelayedAsync(CancellationToken).SafeForget();
        return Task.CompletedTask;
    }

    [Command("PickAdvancedStartProgramPathCommand")]
    private async Task PickAdvancedStartProgramPathAsync()
    {
        SentrySdk.AddBreadcrumb(BreadcrumbFactory.CreateUI("Pick advanced start program", "LaunchGameViewModel.Command"));

        if (await PickAdvancedStartProgramAsync().ConfigureAwait(false) is not (true, { } pick))
        {
            return;
        }

        // Persist can be done off-thread; UI-bound property update must be on UI thread.
        LocalSetting.Set(SettingKeys.LaunchAdvancedStartProgramPath, pick.LaunchTarget);

        await taskContext.SwitchToMainThreadAsync();
        AdvancedStartProgramPath = pick.LaunchTarget;
        messenger.Send(InfoBarMessage.Success(SH.ViewModelLaunchGameAdvancedStartProgramPathSaved));
    }

    [Command("AddDelayedProgramCommand")]
    private async Task AddDelayedProgramAsync()
    {
        if (await PickAdvancedStartProgramAsync().ConfigureAwait(false) is not (true, { } pick))
        {
            return;
        }

        await taskContext.SwitchToMainThreadAsync();
        AdvancedStartDelayedProgramEntry entry = new(pick.Name, pick.LaunchTarget, 0);
        Entries.Add(entry);
        SelectedDelayedProgramEntry = entry;
        store.Save(Entries);
    }

    [Command("RemoveDelayedProgramCommand")]
    private void RemoveDelayedProgram()
    {
        if (SelectedDelayedProgramEntry is null)
        {
            return;
        }

        Entries.Remove(SelectedDelayedProgramEntry);
        SelectedDelayedProgramEntry = null;
        store.Save(Entries);
    }

    [Command("SaveDelayedProgramCommand")]
    private void SaveDelayedProgram()
    {
        store.Save(Entries);
        messenger.Send(InfoBarMessage.Success(SH.ViewModelLaunchGameAdvancedStartProgramPathSaved));
    }

    [Command("EditDelayedProgramCommand")]
    private Task EditDelayedProgramAsync()
    {
        return PickDelayedProgramPathAsync(SelectedDelayedProgramEntry);
    }

    [Command("PickDelayedProgramPathCommand")]
    private async Task PickDelayedProgramPathAsync(AdvancedStartDelayedProgramEntry? entry)
    {
        if (entry is null)
        {
            return;
        }

        if (await PickAdvancedStartProgramAsync().ConfigureAwait(false) is not (true, { } pick))
        {
            return;
        }

        await taskContext.SwitchToMainThreadAsync();
        entry.Path = pick.LaunchTarget;
        if (string.IsNullOrWhiteSpace(entry.Name))
        {
            entry.Name = pick.Name;
        }

        store.Save(Entries);
    }

    private async ValueTask<ValueResult<bool, InstalledApplicationPickResult>> PickAdvancedStartProgramAsync()
    {
        using (IServiceScope scope = serviceProvider.CreateScope())
        {
            InstalledApplicationPickerDialog dialog = await scope.ServiceProvider
                .GetRequiredService<IContentDialogFactory>()
                .CreateInstanceAsync<InstalledApplicationPickerDialog>(scope.ServiceProvider)
                .ConfigureAwait(false);

            InstalledApplicationPickResult result = await dialog.GetResultAsync().ConfigureAwait(false);
            if (result.Kind is InstalledApplicationPickResultKind.Application)
            {
                return new(true, result);
            }

            if (result.Kind is not InstalledApplicationPickResultKind.Browse)
            {
                return new(false, InstalledApplicationPickResult.Cancel);
            }
        }

        await taskContext.SwitchToBackgroundAsync();
        (bool picked, ValueFile file) = fileSystemPickerInteraction.PickFile("Picker", "program", "*.exe");
        if (!picked)
        {
            return new(false, InstalledApplicationPickResult.Cancel);
        }

        string path = file;
        string name = ExecutableInfoHelper.GetFriendlyName(path);
        return new(true, InstalledApplicationPickResult.FromPath(name, path));
    }
}
