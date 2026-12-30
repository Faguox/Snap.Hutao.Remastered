// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using CommunityToolkit.WinUI;
using Microsoft.UI.Xaml;

namespace Snap.Hutao.Remastered.UI.Xaml.Behavior;

/// <summary>
/// Enables hit testing for interactive switch headers.
/// </summary>
[DependencyProperty<bool>("IsHeaderHitTestVisible", DefaultValue = false, IsAttached = true, TargetType = typeof(FrameworkElement), NotNull = true)]
public sealed partial class ToggleSwitchHeaderHitTestVisibleBehavior : global::Microsoft.Xaml.Interactivity.LoadedDependentBehavior<FrameworkElement>
{
    protected override void OnAssociatedObjectLoaded()
    {
        if (AssociatedObject is not { } element)
        {
            return;
        }

        // The native appearance can replace its template after Loaded or on a theme change.
        // Set the value on the switch so every new native header presenter receives it.
        SetIsHeaderHitTestVisible(element, true);

        // The library's glass template does not bind the attached property.
        if (element.FindDescendant("HeaderContentPresenter") is { } presenter)
        {
            presenter.IsHitTestVisible = true;
        }
    }
}
