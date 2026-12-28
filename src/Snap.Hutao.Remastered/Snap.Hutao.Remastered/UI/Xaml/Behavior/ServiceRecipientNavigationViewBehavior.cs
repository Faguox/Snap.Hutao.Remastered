// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using Snap.Hutao.Remastered.Core;
using Snap.Hutao.Remastered.Core.Diagnostics;
using Snap.Hutao.Remastered.Core.Logging;
using Snap.Hutao.Remastered.Core.Setting;
using Snap.Hutao.Remastered.Service.Navigation;
using Snap.Hutao.Remastered.Service.Navigation.Message;
using Snap.Hutao.Remastered.Service.Notification;
using Snap.Hutao.Remastered.UI.Content;
using Snap.Hutao.Remastered.UI.Xaml.Control;
using Snap.Hutao.Remastered.UI.Xaml.View.Page;
using WinRT;

namespace Snap.Hutao.Remastered.UI.Xaml.Behavior;

public sealed class ServiceRecipientNavigationViewBehavior : global::Microsoft.Xaml.Interactivity.LoadedDependentBehavior<NavigationView>,
    IRecipient<NavigationNavigateMessage>,
    IRecipient<NavigationGoBackMessage>,
    IRecipient<NavigationPaneToggleMessage>
{
    private IMessenger? messenger;
    private Frame? contentFrame;

    public void Receive(NavigationNavigateMessage message)
    {
        if (AssociatedObject is not { } navigationView)
        {
            message.Result = NavigationResult.Failed;
            return;
        }

        message.Result = Navigate(navigationView, message.PageType, message.Data, message.SyncNavigationViewItem, messenger);
    }

    public void Receive(NavigationGoBackMessage message)
    {
        if (AssociatedObject is not { } navigationView || navigationView.Content.As<Frame>() is not { } frame)
        {
            message.Result = false;
            return;
        }

        if (frame.CanGoBack)
        {
            frame.GoBack();
            message.Result = SyncSelectedNavigationViewItem(navigationView, frame.Content?.GetType());
        }
    }

    public void Receive(NavigationPaneToggleMessage message)
    {
        if (AssociatedObject is not { } navigationView)
        {
            return;
        }

        navigationView.IsPaneOpen = !navigationView.IsPaneOpen;
    }

    protected override void OnAssociatedObjectLoaded()
    {
        if (AssociatedObject is not { } navigationView)
        {
            return;
        }

        navigationView.IsPaneOpen = LocalSetting.Get(SettingKeys.IsNavPaneOpen, true);

        if (navigationView.XamlRoot.XamlContext()?.ServiceProvider is { } serviceProvider)
        {
            messenger = serviceProvider.GetRequiredService<IMessenger>();
            messenger.Register<NavigationNavigateMessage>(this);
            messenger.Register<NavigationGoBackMessage>(this);
            messenger.Register<NavigationPaneToggleMessage>(this);
        }

        navigationView.ItemInvoked += OnItemInvoked;
        navigationView.PaneOpened += OnPaneStateChanged;
        navigationView.PaneClosed += OnPaneStateChanged;

        contentFrame = navigationView.Content.As<Frame>();
        contentFrame.Navigated += OnFrameNavigated;

        // The toolbox starts on its game launcher. The legacy announcement/home feed
        // is cloud-backed and is not part of the local-only navigation.
        Navigate(navigationView, typeof(LaunchGamePage), NavigationExtraData.Default, true, messenger);
    }

    protected override void OnAssociatedObjectUnloaded()
    {
        if (contentFrame is not null)
        {
            contentFrame.Navigated -= OnFrameNavigated;
            contentFrame = null;
        }

        if (AssociatedObject is { } navigationView)
        {
            navigationView.ItemInvoked -= OnItemInvoked;
            navigationView.PaneOpened -= OnPaneStateChanged;
            navigationView.PaneClosed -= OnPaneStateChanged;
        }

        messenger?.UnregisterAll(this);
        base.OnAssociatedObjectUnloaded();
    }

    private void OnFrameNavigated(object sender, NavigationEventArgs e)
    {
        if (AssociatedObject is { } navigationView)
        {
            SyncSelectedNavigationViewItem(navigationView, e.Content?.GetType());
        }
    }

    private static IEnumerable<NavigationViewItem> EnumerateMenuItems(IList<object> items)
    {
        foreach (NavigationViewItem item in items.OfType<NavigationViewItem>())
        {
            yield return item;

            if (item.MenuItems.Count > 0)
            {
                foreach (NavigationViewItem subItem in EnumerateMenuItems(item.MenuItems))
                {
                    yield return subItem;
                }
            }
        }
    }

    private static void OnPaneStateChanged(NavigationView sender, object args)
    {
        ArgumentNullException.ThrowIfNull(sender);
        LocalSetting.Set(SettingKeys.IsNavPaneOpen, sender.IsPaneOpen);
    }

    [WinRT.DynamicWindowsRuntimeCast(typeof(global::Microsoft.UI.Xaml.Controls.NavigationViewItem))]
    private void OnItemInvoked(NavigationView sender, NavigationViewItemInvokedEventArgs args)
    {
        if (args.InvokedItemContainer is not NavigationViewItem item)
        {
            return;
        }

        Type? targetType = args.IsSettingsInvoked
            ? typeof(SettingPage)
            : NavigationViewItemHelper.GetNavigateTo(item);

        // Ignore item that doesn't have nav type specified
        if (targetType is not null)
        {
            INavigationCompletionSource data = new NavigationExtraData(NavigationViewItemHelper.GetExtraData(item));
            Navigate(sender, targetType, data, syncNavigationViewItem: false, messenger); // Because we are already invoking the item
        }
    }

    private static NavigationResult Navigate(NavigationView navigationView, Type pageType, INavigationCompletionSource data, bool syncNavigationViewItem = false, IMessenger? messenger = null)
    {
        if (navigationView.Content.As<Frame>() is not { } frame)
        {
            return NavigationResult.Failed;
        }

        Page? currentPage = frame.Content?.As<Page>();
        Type? currentPageType = currentPage?.GetType();

        string fromName = currentPageType is null ? "Empty" : TypeNameHelper.GetTypeDisplayName(currentPageType, fullName: false);
        string toName = TypeNameHelper.GetTypeDisplayName(pageType, fullName: false);
        StartupDiagnostics.Write($"[Navigation] {fromName} -> {toName}");

        SentrySdk.AddBreadcrumb(BreadcrumbFactory.CreateNavigation(fromName, toName, "Navigation"));

        if (currentPageType == pageType)
        {
            CancellationToken token = currentPage is ScopedPage scopedPage ? scopedPage.CancellationToken : CancellationToken.None;
            NavigationExtraDataSupport.NotifyRecipientAsync(frame.Content, data, token).SafeForget();
            return NavigationResult.AlreadyNavigatedTo;
        }

        _ = syncNavigationViewItem && SyncSelectedNavigationViewItem(navigationView, pageType);

        bool navigated = false;
        try
        {
            navigated = data is ISupportNavigationTransitionInfo { TransitionInfo: { } transitionInfo }
                ? frame.Navigate(pageType, data, transitionInfo)
                : frame.Navigate(pageType, data);
        }
        catch (Exception ex)
        {
            StartupDiagnostics.WriteException($"[Navigation] Failed to navigate to {toName}", ex);
            messenger?.Send(InfoBarMessage.Error(ex));
        }

        if (!navigated)
        {
            StartupDiagnostics.Write($"[Navigation] Frame.Navigate returned false for {toName}");
        }

        return navigated ? NavigationResult.Succeed : NavigationResult.Failed;
    }

    private static bool SyncSelectedNavigationViewItem(NavigationView navigationView, Type? pageType)
    {
        if (pageType is null)
        {
            return false;
        }

        if (pageType == typeof(SettingPage) && navigationView.IsSettingsVisible && navigationView.SettingsItem is not null)
        {
            navigationView.SelectedItem = navigationView.SettingsItem;
            return true;
        }

        NavigationViewItem? target = EnumerateMenuItems(navigationView.MenuItems)
            .FirstOrDefault(menuItem => NavigationViewItemHelper.GetNavigateTo(menuItem) == pageType);

        if (target is null)
        {
            return false;
        }

        navigationView.SelectedItem = target;
        return true;
    }
}
