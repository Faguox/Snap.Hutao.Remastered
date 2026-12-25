// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Snap.Hutao.Remastered.Service.Update;

[Service(ServiceLifetime.Singleton, typeof(IUpdateService))]
public sealed class UpdateService : IUpdateService
{
    public string? UpdateInfo { get; set; } = SH.ViewModelSettingAlreadyUpdated;

    public ValueTask<CheckUpdateResult> CheckUpdateAsync(CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        UpdateInfo = SH.ViewModelSettingAlreadyUpdated;
        return ValueTask.FromResult(new CheckUpdateResult
        {
            Kind = CheckUpdateResultKind.AlreadyUpdated,
        });
    }

    public ValueTask TriggerUpdateAsync(CheckUpdateResult result, bool isAutomatic = false, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        return ValueTask.CompletedTask;
    }
}
