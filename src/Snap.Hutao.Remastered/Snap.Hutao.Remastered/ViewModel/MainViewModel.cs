// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using CommunityToolkit.Mvvm.ComponentModel;
using Snap.Hutao.Remastered.Core;
using Snap.Hutao.Remastered.Service.Navigation;
using Snap.Hutao.Remastered.UI.Xaml.View.Page;
using Snap.Hutao.Remastered.ViewModel.Home;

namespace Snap.Hutao.Remastered.ViewModel;

/// <summary>
/// Shell view model for the local-only toolbox. Startup stays deliberately offline:
/// cloud metadata, Hutao accounts, repository updates and background retry tasks are
/// not dependencies of the main window.
/// </summary>
[BindableCustomPropertyProvider]
[Service(ServiceLifetime.Transient)]
public sealed partial class MainViewModel : Abstraction.ViewModel
{
    private const double ExpandedSidebarWidth = 228;
    private const double CollapsedSidebarWidth = 52;

    private readonly INavigationService navigationService;

    [GeneratedConstructor]
    public partial MainViewModel(IServiceProvider serviceProvider);

    public static string? Title { get => HutaoRuntime.GetDisplayName(); }

    public partial HomeShowcaseState Showcase { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsHomePageActive))]
    [NotifyPropertyChangedFor(nameof(SidebarWidth))]
    [NotifyPropertyChangedFor(nameof(CurrentPageTitle))]
    [NotifyPropertyChangedFor(nameof(StartButtonToolTip))]
    [NotifyPropertyChangedFor(nameof(IsHomeSelected))]
    [NotifyPropertyChangedFor(nameof(IsLaunchGameSelected))]
    [NotifyPropertyChangedFor(nameof(IsGachaLogSelected))]
    [NotifyPropertyChangedFor(nameof(IsSettingSelected))]
    public partial Type? CurrentPageType { get; private set; } = typeof(HomePage);

    public bool IsHomePageActive { get => CurrentPageType == typeof(HomePage); }

    public double SidebarWidth { get => IsHomePageActive ? ExpandedSidebarWidth : CollapsedSidebarWidth; }

    public string CurrentPageTitle
    {
        get => CurrentPageType == typeof(LaunchGamePage)
            ? "启动游戏"
            : CurrentPageType == typeof(GachaLogPage)
                ? "祈愿记录"
                : CurrentPageType == typeof(SettingPage)
                    ? "设置"
                    : "主页";
    }

    public string StartButtonToolTip { get => $"当前：{CurrentPageTitle} · 点击或按 Alt+M 打开菜单"; }

    public bool IsHomeSelected { get => CurrentPageType == typeof(HomePage); }

    public bool IsLaunchGameSelected { get => CurrentPageType == typeof(LaunchGamePage); }

    public bool IsGachaLogSelected { get => CurrentPageType == typeof(GachaLogPage); }

    public bool IsSettingSelected { get => CurrentPageType == typeof(SettingPage); }

    public void SetCurrentPageType(Type? pageType)
    {
        if (pageType is not null)
        {
            CurrentPageType = pageType;
        }
    }

    protected override ValueTask<bool> LoadOverrideAsync(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        Showcase.EnsureLocalPortraitLoaded();
        return ValueTask.FromResult(true);
    }

    [Command("NavigateHomeCommand")]
    private void NavigateHome()
    {
        navigationService.Navigate<HomePage>(NavigationExtraData.Default, true);
    }

    [Command("NavigateLaunchGameCommand")]
    private void NavigateLaunchGame()
    {
        navigationService.Navigate<LaunchGamePage>(NavigationExtraData.Default, true);
    }

    [Command("NavigateGachaLogCommand")]
    private void NavigateGachaLog()
    {
        navigationService.Navigate<GachaLogPage>(NavigationExtraData.Default, true);
    }

    [Command("NavigateSettingCommand")]
    private void NavigateSetting()
    {
        navigationService.Navigate<SettingPage>(NavigationExtraData.Default, true);
    }
}
