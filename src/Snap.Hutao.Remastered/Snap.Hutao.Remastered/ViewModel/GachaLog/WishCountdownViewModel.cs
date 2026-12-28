// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using CommunityToolkit.Mvvm.ComponentModel;
using Snap.Hutao.Remastered.Service.GachaLog;
using Snap.Hutao.Remastered.Service.Metadata;
using Snap.Hutao.Remastered.Service.Metadata.ContextAbstraction;

namespace Snap.Hutao.Remastered.ViewModel.GachaLog;

[BindableCustomPropertyProvider]
[Service(ServiceLifetime.Transient)]
public sealed partial class WishCountdownViewModel : Abstraction.ViewModelSlim
{
    private readonly IGachaLogWishCountdownService gachaLogWishCountdownService;
    private readonly IMetadataService metadataService;
    private readonly ITaskContext taskContext;

    [GeneratedConstructor(CallBaseConstructor = true)]
    public partial WishCountdownViewModel(IServiceProvider serviceProvider);

    [ObservableProperty]
    public partial WishCountdownBundle? WishCountdowns { get; set; }

    protected override async Task LoadAsync()
    {
        using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(XamlApplicationLifetime.ShutdownToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(45));

        try
        {
            if (!await metadataService.InitializeInternalAsync(timeout.Token).AsTask().WaitAsync(timeout.Token).ConfigureAwait(false))
            {
                await taskContext.SwitchToMainThreadAsync();
                IsInitialized = true;
                return;
            }

            GachaLogWishCountdownServiceMetadataContext context = await metadataService.GetContextAsync<GachaLogWishCountdownServiceMetadataContext>(timeout.Token).ConfigureAwait(false);
            WishCountdownBundle countdowns = await gachaLogWishCountdownService.GetWishCountdownBundleAsync(context).ConfigureAwait(false);
            await taskContext.SwitchToMainThreadAsync();
            WishCountdowns = countdowns;
            IsInitialized = true;
        }
        catch (OperationCanceledException)
        {
            await taskContext.SwitchToMainThreadAsync();
            IsInitialized = true;
        }
    }
}