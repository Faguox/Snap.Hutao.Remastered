// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Snap.Hutao.Remastered.Core.ExceptionService;
using System.Collections.Immutable;

namespace Snap.Hutao.Remastered.Service.Metadata.Provider;

[Service(ServiceLifetime.Singleton, typeof(IMetadataProviderFactory))]
public sealed partial class MetadataProviderFactory : IMetadataProviderFactory
{
    private readonly IServiceProvider serviceProvider;

    [GeneratedConstructor]
    public partial MetadataProviderFactory(IServiceProvider serviceProvider);

    public ImmutableArray<MetadataSourceKind> AvailableKinds { get => [MetadataSourceKind.Proto, MetadataSourceKind.Embedded]; }

    public IMetadataProvider GetOrCreate(MetadataSourceKind kind)
    {
        return kind switch
        {
            MetadataSourceKind.Proto or MetadataSourceKind.Embedded => serviceProvider.GetRequiredKeyedService<IMetadataProvider>(kind),
            _ => throw HutaoException.Argument("Unsupported metadata provider kind", nameof(kind)),
        };
    }
}
