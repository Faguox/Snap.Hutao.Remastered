// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Microsoft.UI.Xaml.Controls;
using Snap.Hutao.Remastered.Core;
using Snap.Hutao.Remastered.Core.Diagnostics;
using Snap.Hutao.Remastered.Service.Navigation;
using Snap.Hutao.Remastered.Service.Navigation.Message;
using Snap.Hutao.Remastered.Service.Notification;
using Snap.Hutao.Remastered.UI.Content;
using Snap.Hutao.Remastered.UI.Xaml.Control;
using Snap.Hutao.Remastered.UI.Xaml.View.Page;
using WinRT;

namespace Snap.Hutao.Remastered.UI.Xaml.Behavior;

public sealed class ServiceRecipientNavigationViewBehavior : global::Microsoft.Xaml.Interactivity.LoadedDependentBehavior<Frame>,
    IRecipient<NavigationNavigateMessage>,
    IRecipient<NavigationGoBackMessage>
{
    private IMessenger? messenger;

    public void Receive(NavigationNavigateMessage message)
    {
        if (AssociatedObject is not { } frame)
        {
            message.Result = NavigationResult.Failed;
            return;
        }

        message.Result = Navigate(frame, message.PageType, message.Data, messenger);
    }

    public void Receive(NavigationGoBackMessage message)
    {
        if (AssociatedObject is not { } frame)
        {
            message.Result = false;
            return;
        }

        if (frame.CanGoBack)
        {
            frame.GoBack();
            message.Result = true;
        }
    }

    protected override void OnAssociatedObjectLoaded()
    {
        if (AssociatedObject is not { } frame)
        {
            return;
        }

        if (frame.XamlRoot.XamlContext()?.ServiceProvider is { } serviceProvider)
        {
            messenger = serviceProvider.GetRequiredService<IMessenger>();
            messenger.Register<NavigationNavigateMessage>(this);
            messenger.Register<NavigationGoBackMessage>(this);
        }

        // Start on the local-only HomePage overview.
        Navigate(frame, typeof(HomePage), NavigationExtraData.Default, messenger);
    }

    protected override void OnAssociatedObjectUnloaded()
    {
        messenger?.UnregisterAll(this);
        base.OnAssociatedObjectUnloaded();
    }

    private static NavigationResult Navigate(Frame frame, Type pageType, INavigationCompletionSource data, IMessenger? messenger = null)
    {
        Page? currentPage = frame.Content?.As<Page>();
        Type? currentPageType = currentPage?.GetType();

        string fromName = currentPageType is null ? "Empty" : TypeNameHelper.GetTypeDisplayName(currentPageType, fullName: false);
        string toName = TypeNameHelper.GetTypeDisplayName(pageType, fullName: false);
        StartupDiagnostics.Write($"[Navigation] {fromName} -> {toName}");

        if (currentPageType == pageType)
        {
            CancellationToken token = currentPage is ScopedPage scopedPage ? scopedPage.CancellationToken : CancellationToken.None;
            NavigationExtraDataSupport.NotifyRecipientAsync(frame.Content, data, token).SafeForget();
            return NavigationResult.AlreadyNavigatedTo;
        }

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
}
