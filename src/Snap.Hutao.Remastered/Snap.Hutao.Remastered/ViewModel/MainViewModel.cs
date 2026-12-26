// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Snap.Hutao.Remastered.Core;
using Snap.Hutao.Remastered.Service;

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
    [GeneratedConstructor]
    public partial MainViewModel(IServiceProvider serviceProvider);

    public static string? Title { get => HutaoRuntime.GetDisplayName(); }

    protected override ValueTask<bool> LoadOverrideAsync(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        return ValueTask.FromResult(true);
    }
}
