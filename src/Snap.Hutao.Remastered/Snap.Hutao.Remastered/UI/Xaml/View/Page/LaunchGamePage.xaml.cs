// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Snap.Hutao.Remastered.UI.Xaml.Control;
using Snap.Hutao.Remastered.ViewModel.Game;
using System.Runtime.CompilerServices;

namespace Snap.Hutao.Remastered.UI.Xaml.View.Page;

public sealed partial class LaunchGamePage : ScopedPage
{
    public LaunchGamePage()
    {
        InitializeComponent();
    }

    // Templates have their own data context. Assign only the command, without
    // storing the page VM in a native resource object's DataContext property.
    private void OnTemplateCommandLoaded(object sender, RoutedEventArgs args)
    {
        if (sender is FrameworkElement { Tag: string name } && base.DataContext is LaunchGameViewModel viewModel)
        {
            ICommand command = name switch
            {
                nameof(viewModel.ModifyGameAccountCommand) => viewModel.ModifyGameAccountCommand,
                nameof(viewModel.RemoveGameAccountCommand) => viewModel.RemoveGameAccountCommand,
                nameof(viewModel.RemoveHoyolabUserCommand) => viewModel.RemoveHoyolabUserCommand,
                nameof(viewModel.RemoveGamePathEntryCommand) => viewModel.RemoveGamePathEntryCommand,
                nameof(viewModel.RemoveAspectRatioCommand) => viewModel.RemoveAspectRatioCommand,
                nameof(viewModel.PickDelayedProgramPathCommand) => viewModel.PickDelayedProgramPathCommand,
                _ => throw new InvalidOperationException($"Unknown template command: {name}"),
            };
            SetTemplateCommand(sender, command);
        }
    }

    private void OnTemplateCommandUnloaded(object sender, RoutedEventArgs args)
    {
        SetTemplateCommand(sender, null);
    }

    [WinRT.DynamicWindowsRuntimeCast(typeof(global::Microsoft.UI.Xaml.Controls.MenuFlyoutItem))]
    [WinRT.DynamicWindowsRuntimeCast(typeof(global::Microsoft.UI.Xaml.Controls.Primitives.ButtonBase))]
    private static void SetTemplateCommand(object sender, ICommand? command)
    {
        switch (sender)
        {
            case ButtonBase button:
                button.Command = command;
                break;
            case MenuFlyoutItem menuItem:
                menuItem.Command = command;
                break;
        }
    }

    protected override void LoadingOverride()
    {
        InitializeDataContext<LaunchGameViewModel>();
    }

    public new LaunchGameViewModel DataContext { get => Unsafe.As<LaunchGameViewModel>(base.DataContext); set => base.DataContext = value; }
}
