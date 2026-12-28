// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Snap.Hutao.Remastered.Model.Entity;
using Snap.Hutao.Remastered.Service.Cultivation;

namespace Snap.Hutao.Remastered.Service.Inventory;

public sealed class RefreshOptions
{
    private RefreshOptions()
    {
    }

    public required RefreshOptionKind Kind { get; init; }

    public required CultivateProject Project { get; init; }

    public required ICultivationMetadataContext? MetadataContext { get; init; }

    public static RefreshOptions CreateForWebCalculator(CultivateProject project, ICultivationMetadataContext context)
    {
        return new()
        {
            Kind = RefreshOptionKind.WebCalculator,
            Project = project,
            MetadataContext = context,
        };
    }
}