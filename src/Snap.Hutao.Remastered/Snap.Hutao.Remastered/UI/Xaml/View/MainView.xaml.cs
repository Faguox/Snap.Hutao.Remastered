// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Snap.Hutao.Remastered.ViewModel;
using System.Runtime.CompilerServices;

namespace Snap.Hutao.Remastered.UI.Xaml.View;

public sealed partial class MainView : UserControl, IDataContextInitialized
{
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

    public new MainViewModel DataContext { get => Unsafe.As<MainViewModel>(base.DataContext); set => base.DataContext = value; }
}
