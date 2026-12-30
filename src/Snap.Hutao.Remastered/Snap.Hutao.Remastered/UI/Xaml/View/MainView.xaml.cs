// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Navigation;
using Snap.Hutao.Remastered.ViewModel;
using System.Runtime.CompilerServices;

namespace Snap.Hutao.Remastered.UI.Xaml.View;

public sealed partial class MainView : UserControl, IDataContextInitialized
{
    private bool isStartMenuOpen;

    public MainView()
    {
        InitializeComponent();
        Unloaded += OnUnloaded;
    }

    public void OnDataContextInitialized(IServiceProvider serviceProvider)
    {
        // The local toolbox shell has no cloud account footer or metadata view models.
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        Unloaded -= OnUnloaded;
        this.DataContext<MainViewModel>()?.Uninitialize();
    }

    private void OnContentFrameNavigated(object sender, NavigationEventArgs e)
    {
        this.DataContext<MainViewModel>()?.SetCurrentPageType(e.SourcePageType);
    }

    private void OnTitleBarBackRequested(TitleBar sender, object args)
    {
        if (ContentFrame.CanGoBack)
        {
            ContentFrame.GoBack();
        }
    }

    private void OnToggleStartMenuAcceleratorInvoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        if (isStartMenuOpen)
        {
            StartMenuFlyout.Hide();
        }
        else
        {
            StartMenuFlyout.ShowAt(StartMenuButton);
        }
    }

    private void OnStartMenuFlyoutOpened(object? sender, object e)
    {
        isStartMenuOpen = true;
    }

    private void OnStartMenuFlyoutClosed(object? sender, object e)
    {
        isStartMenuOpen = false;
    }

    private void OnStartMenuNavItemClicked(object sender, RoutedEventArgs e)
    {
        StartMenuFlyout.Hide();
    }

    public new MainViewModel DataContext { get => Unsafe.As<MainViewModel>(base.DataContext); set => base.DataContext = value; }
}
