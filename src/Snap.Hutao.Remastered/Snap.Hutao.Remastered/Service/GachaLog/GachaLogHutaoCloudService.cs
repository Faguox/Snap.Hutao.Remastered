// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Snap.Hutao.Remastered.Model.Entity;
using Snap.Hutao.Remastered.ViewModel.GachaLog;
using Snap.Hutao.Remastered.Web.Hutao.GachaLog;
using Snap.Hutao.Remastered.Web.Hutao.Response;
using System.Collections.Immutable;

namespace Snap.Hutao.Remastered.Service.GachaLog;

/// <summary>
/// Disabled in the local-only toolbox build. No wish history is uploaded to or retrieved from Hutao Cloud.
/// </summary>
[Service(ServiceLifetime.Scoped, typeof(IGachaLogHutaoCloudService))]
public sealed partial class GachaLogHutaoCloudService : IGachaLogHutaoCloudService
{
    private readonly IServiceProvider serviceProvider;

    [GeneratedConstructor]
    public partial GachaLogHutaoCloudService(IServiceProvider serviceProvider);

    public ValueTask<HutaoResponse<ImmutableArray<GachaEntry>>> GetGachaEntriesAsync(CancellationToken token = default)
    {
        return Disabled<HutaoResponse<ImmutableArray<GachaEntry>>>(token);
    }

    public ValueTask<ValueResult<bool, string>> UploadGachaItemsAsync(GachaArchive gachaArchive, CancellationToken token = default)
    {
        return Disabled<ValueResult<bool, string>>(token);
    }

    public ValueTask<ValueResult<bool, Guid>> RetrieveGachaArchiveIdAsync(string uid, CancellationToken token = default)
    {
        return Disabled<ValueResult<bool, Guid>>(token);
    }

    public ValueTask<ValueResult<bool, string>> DeleteGachaItemsAsync(string uid, CancellationToken token = default)
    {
        return Disabled<ValueResult<bool, string>>(token);
    }

    public ValueTask<ValueResult<bool, HutaoStatistics>> GetCurrentEventStatisticsAsync(CancellationToken token = default)
    {
        return Disabled<ValueResult<bool, HutaoStatistics>>(token);
    }

    private static ValueTask<T> Disabled<T>(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        return ValueTask.FromException<T>(new NotSupportedException("Hutao Cloud is disabled in this local-only build."));
    }
}
