// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Snap.Hutao.Remastered.UI.Xaml.Control;
using Snap.Hutao.Remastered.ViewModel.Home;
using System.Runtime.CompilerServices;

namespace Snap.Hutao.Remastered.UI.Xaml.View.Page;

public sealed partial class HomePage : ScopedPage
{
    public HomePage()
    {
        InitializeComponent();
    }

    protected override void LoadingOverride()
    {
        InitializeDataContext<HomeViewModel>();
    }

    public new HomeViewModel DataContext { get => Unsafe.As<HomeViewModel>(base.DataContext); set => base.DataContext = value; }
}
