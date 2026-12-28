// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Snap.Hutao.Remastered.Core.Diagnostics;
using Snap.Hutao.Remastered.Core.Text.Json;
using System.Collections.Immutable;
using System.IO;
using System.IO.Compression;
using System.Runtime.CompilerServices;

namespace Snap.Hutao.Remastered.Service.Metadata.Provider.Embedded;

/// <summary>
/// Built-in offline metadata fallback bundled with the application so wish history, UIGF import/export,
/// and profile picture resolution remain functional even when remote metadata servers are unreachable.
/// </summary>
[Service(ServiceLifetime.Singleton, typeof(IMetadataProvider), Key = MetadataSourceKind.Embedded)]
public sealed partial class EmbeddedMetadataProvider : MetadataProviderBase
{
    private const string ResourceNameChs = "Snap.Hutao.Remastered.Metadata.WishMetadata_CHS.zip";
    private const string ResourceNameEn = "Snap.Hutao.Remastered.Metadata.WishMetadata_EN.zip";

    private readonly CultureOptions cultureOptions;
    private readonly JsonSerializerOptions options;

    private volatile string activeResourceName = ResourceNameChs;

    [GeneratedConstructor(CallBaseConstructor = true)]
    public partial EmbeddedMetadataProvider(IServiceProvider serviceProvider);

    /// <inheritdoc/>
    public override MetadataSourceKind Kind
    {
        get => MetadataSourceKind.Embedded;
    }

    /// <inheritdoc/>
    public override async ValueTask<ImmutableArray<T>> FromCacheOrSourceAsync<T>(MetadataCategory category, CancellationToken token = default)
    {
        Verify.Operation(IsInitialized, SH.ServiceMetadataNotInitialized);

        string cacheKey = Cache.CreateKey(category, nameof(ImmutableArray<T>));

        using SentrySpanScope span = SentrySpanScope.StartChild("metadata.embedded.load", category.Name);
        span.SetData("metadata.file", category.Name);

        if (Cache.TryGet(cacheKey, out object? value))
        {
            span.SetData("metadata.cache_hit", true);
            return Unsafe.Unbox<ImmutableArray<T>>(value);
        }

        span.SetData("metadata.cache_hit", false);

        await Task.CompletedTask.ConfigureAwait(ConfigureAwaitOptions.ForceYielding);

        int generation = Cache.Generation;
        ImmutableArray<T> result = await ReadFromArchiveAsync<T>(category, token).ConfigureAwait(false);
        Cache.SetIfCurrent(generation, cacheKey, result);
        return result;
    }

    /// <inheritdoc/>
    protected override ValueTask<bool> InitializeCoreAsync(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();

        string preferred = string.Equals(cultureOptions.LocaleName, "EN", StringComparison.OrdinalIgnoreCase)
            ? ResourceNameEn
            : ResourceNameChs;

        if (typeof(EmbeddedMetadataProvider).Assembly.GetManifestResourceInfo(preferred) is not null)
        {
            activeResourceName = preferred;
            Logger.LogInformation("Initialized embedded offline metadata fallback ({ResourceName})", preferred);
            return ValueTask.FromResult(true);
        }

        if (typeof(EmbeddedMetadataProvider).Assembly.GetManifestResourceInfo(ResourceNameChs) is not null)
        {
            activeResourceName = ResourceNameChs;
            Logger.LogInformation("Initialized embedded offline metadata fallback ({ResourceName})", ResourceNameChs);
            return ValueTask.FromResult(true);
        }

        Logger.LogWarning("Embedded offline metadata resource was not found in assembly");
        return ValueTask.FromResult(false);
    }

    private async ValueTask<ImmutableArray<T>> ReadFromArchiveAsync<T>(MetadataCategory category, CancellationToken token)
        where T : class
    {
        using Stream? resourceStream = typeof(EmbeddedMetadataProvider).Assembly.GetManifestResourceStream(activeResourceName);
        if (resourceStream is null)
        {
            return [];
        }

        using ZipArchive archive = new(resourceStream, ZipArchiveMode.Read, leaveOpen: false);
        ZipArchiveEntry? entry = archive.GetEntry($"{category.Name}.json");
        if (entry is null)
        {
            Logger.LogDebug("Embedded offline metadata does not include category {Category}; returning empty array", category.Name);
            return [];
        }

        using Stream entryStream = entry.Open();
        ImmutableArray<T> items = await JsonSerialize.DeserializeAsync<ImmutableArray<T>>(entryStream, options, token).ConfigureAwait(false);
        return items.IsDefault ? [] : items;
    }
}
