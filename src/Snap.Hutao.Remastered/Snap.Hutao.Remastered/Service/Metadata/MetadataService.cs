// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Snap.Hutao.Remastered.Core.ExceptionService;
using Snap.Hutao.Remastered.Core.Property;
using Snap.Hutao.Remastered.Service.BackgroundActivity;
using Snap.Hutao.Remastered.Service.Metadata.Provider;
using Snap.Hutao.Remastered.Service.Network;
using Snap.Hutao.Remastered.Service.Notification;
using System.Collections.Immutable;
using System.Diagnostics;
using BackgroundActivityTask = Snap.Hutao.Remastered.Service.BackgroundActivity.BackgroundActivity;

namespace Snap.Hutao.Remastered.Service.Metadata;

/// <summary>
/// Metadata manager: creates and holds providers, chooses a source by preference, falls back,
/// switches, broadcasts cache clears and schedules retries after the network recovers.
/// </summary>
[Service(ServiceLifetime.Singleton, typeof(IMetadataService))]
public sealed partial class MetadataService : IMetadataService, IDisposable
{
    private const string RetryKey = "MetadataService.Initialization";

    private readonly IMetadataProviderFactory providerFactory;
    private readonly MetadataSourceOptions sourceOptions;
    private readonly INetworkRetryCoordinator networkRetryCoordinator;
    private readonly IMessenger messenger;
    private readonly ITaskContext taskContext;
    private readonly BackgroundActivityOptions backgroundActivityOptions;
    private readonly ILogger<MetadataService> logger;
    private readonly Lock gate = new();
    private readonly Dictionary<MetadataSourceKind, IMetadataProvider> created = [];

    private TaskCompletionSource initialized = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private Task<bool>? attempt;
    private MetadataSourceKind? requested;
    private volatile IMetadataProvider? active;
    private IDisposable? retryRegistration;

    [GeneratedConstructor]
    public partial MetadataService(IServiceProvider serviceProvider);

    public MetadataSourceKind ActiveSource
    {
        get => active?.Kind ?? MetadataSourceKind.Auto;
    }

    public IReadOnlyList<MetadataSourceKind> AvailableSources
    {
        get => providerFactory.AvailableKinds;
    }

    public bool IsInitialized
    {
        get => active?.IsInitialized is true;
    }

    public MetadataCache Cache
    {
        get => Active.Cache;
    }

    private IMetadataProvider Active
    {
        get => active ?? throw HutaoException.InvalidOperation(SH.ServiceMetadataNotInitialized);
    }

    public ValueTask<bool> InitializeAsync()
    {
        return InitializeInternalAsync(XamlApplicationLifetime.ShutdownToken);
    }

    public async ValueTask<bool> InitializeOfflineAsync(CancellationToken token = default)
    {
        if (IsInitialized)
        {
            return true;
        }

        IMetadataProvider provider = GetProvider(MetadataSourceKind.Embedded);
        bool initializedNow = await provider.InitializeAsync(token).ConfigureAwait(false);
        if (!initializedNow)
        {
            return false;
        }

        lock (gate)
        {
            if (IsInitialized)
            {
                return true;
            }

            active = provider;
            initialized.TrySetResult();
            networkRetryCoordinator.ClearPending(RetryKey);
        }

        return true;
    }

    public async ValueTask<bool> InitializeInternalAsync(CancellationToken token = default)
    {
        Task<bool> currentAttempt;
        lock (gate)
        {
            if (IsInitialized)
            {
                return true;
            }

            // Start the shared attempt with the application's lifetime token rather than a
            // single caller's token so one page navigation cannot poison another waiter, while
            // every caller still enforces its own CancellationToken via WaitAsync below.
            currentAttempt = GetOrStartAttempt(XamlApplicationLifetime.ShutdownToken);
        }

        return await currentAttempt.WaitAsync(token).ConfigureAwait(false);
    }

    public async ValueTask<bool> SwitchAsync(MetadataSourceKind kind, CancellationToken token = default)
    {
        Task<bool> switching;
        lock (gate)
        {
            // Invalidate the old provider before publishing the new generation.
            active?.ClearCache();
            TaskCompletionSource previous = initialized;
            requested = kind;
            active = null;
            attempt = null;
            initialized = new(TaskCreationOptions.RunContinuationsAsynchronously);
            previous.TrySetResult();
            switching = GetOrStartAttempt(token);
        }

        return await switching.ConfigureAwait(false);
    }

    public ValueTask<bool> ReloadAsync(MetadataSourceKind kind, CancellationToken token = default)
    {
        Task<bool> reloading;
        lock (gate)
        {
            active?.ClearCache();
            TaskCompletionSource previous = initialized;
            requested = kind;
            active = null;
            attempt = null;
            initialized = new(TaskCreationOptions.RunContinuationsAsynchronously);
            previous.TrySetResult();
            reloading = attempt = ReloadThenInitializeAsync(initialized, kind, token);
        }

        return new(reloading);
    }

    public ValueTask<ImmutableArray<T>> FromCacheOrSourceAsync<T>(MetadataCategory category, CancellationToken token = default)
        where T : class
    {
        return Active.FromCacheOrSourceAsync<T>(category, token);
    }

    public void ClearCache()
    {
        IMetadataProvider[] providers;
        lock (gate)
        {
            providers = [.. created.Values];
        }

        foreach (IMetadataProvider provider in providers)
        {
            provider.ClearCache();
        }
    }

    public void Dispose()
    {
        sourceOptions.Source.PropertyChanged -= OnSourceOptionChanged;
        retryRegistration?.Dispose();
    }

    partial void PostConstruct(IServiceProvider serviceProvider)
    {
        retryRegistration = networkRetryCoordinator.Register(RetryKey, RetryAfterNetworkRecoveryAsync);
        sourceOptions.Source.PropertyChanged += OnSourceOptionChanged;
    }

    private static IEnumerable<MetadataSourceKind> EnumerateCandidates(MetadataSourceKind preference)
    {
        if (preference is MetadataSourceKind.Proto)
        {
            yield return MetadataSourceKind.Proto;
            yield return MetadataSourceKind.Embedded;
            yield break;
        }

        // Local-only toolbox default (Auto / Embedded / legacy Git): start instantaneously
        // from bundled Embedded metadata with zero network delay; Proto remains selectable on demand.
        yield return MetadataSourceKind.Embedded;
        if (preference is not MetadataSourceKind.Embedded)
        {
            yield return MetadataSourceKind.Proto;
        }
    }

    private static TimeSpan GetCandidateTimeout(MetadataSourceKind kind)
    {
        return kind switch
        {
            MetadataSourceKind.Proto => TimeSpan.FromSeconds(8),
            MetadataSourceKind.Embedded => TimeSpan.FromSeconds(10),
            _ => TimeSpan.FromSeconds(15),
        };
    }

    private IMetadataProvider GetProvider(MetadataSourceKind kind)
    {
        IMetadataProvider provider = providerFactory.GetOrCreate(kind);
        lock (gate)
        {
            created[provider.Kind] = provider;
        }

        return provider;
    }

    // Caller must hold gate so the attempt and its completion source stay paired.
    private Task<bool> GetOrStartAttempt(CancellationToken token)
    {
        MetadataSourceKind preference = requested ?? sourceOptions.Source.Value;
        return attempt ??= AttemptAsync(initialized, preference, token);
    }

    private async Task<bool> ReloadThenInitializeAsync(TaskCompletionSource completion, MetadataSourceKind kind, CancellationToken token)
    {
        await Task.CompletedTask.ConfigureAwait(ConfigureAwaitOptions.ForceYielding);
        MetadataSourceKind resetKind = EnumerateCandidates(kind).First();
        await GetProvider(resetKind).ResetAsync(token).ConfigureAwait(false);

        Task<bool> initialization;
        lock (gate)
        {
            if (!ReferenceEquals(initialized, completion))
            {
                return false;
            }

            attempt = null;
            initialization = GetOrStartAttempt(token);
        }

        return await initialization.ConfigureAwait(false);
    }

    private async Task<bool> AttemptAsync(TaskCompletionSource completion, MetadataSourceKind preference, CancellationToken token)
    {
        // Publish the task before it can finish or dispatch progress to the UI.
        await Task.CompletedTask.ConfigureAwait(ConfigureAwaitOptions.ForceYielding);

        BackgroundActivityTask activity = backgroundActivityOptions.MetadataInitialization;
        bool fellBack = false;
        bool retry = false;
        long totalStart = Stopwatch.GetTimestamp();
        logger.LogInformation("Metadata initialization attempt started (Preference={Preference})", preference);
        try
        {
            activity.Update(taskContext, SH.ServiceBackgroundActivityMetadataInitializationDescription, false, false, true, true);
            foreach (MetadataSourceKind kind in EnumerateCandidates(preference))
            {
                lock (gate)
                {
                    if (!ReferenceEquals(initialized, completion))
                    {
                        logger.LogInformation("Metadata initialization superseded before trying {Kind}", kind);
                        return false;
                    }
                }

                IMetadataProvider provider = GetProvider(kind);
                long candidateStart = Stopwatch.GetTimestamp();
                logger.LogInformation("Metadata provider {Kind} initialize starting", kind);
                using CancellationTokenSource candidateTimeout = CancellationTokenSource.CreateLinkedTokenSource(token);
                candidateTimeout.CancelAfter(GetCandidateTimeout(kind));
                bool providerInitialized;
                try
                {
                    providerInitialized = await provider
                        .InitializeAsync(candidateTimeout.Token)
                        .AsTask()
                        .WaitAsync(candidateTimeout.Token)
                        .ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (candidateTimeout.IsCancellationRequested && !token.IsCancellationRequested)
                {
                    logger.LogWarning(
                        "Metadata provider {Kind} timed out after {ElapsedMs:F0} ms; falling back to next candidate",
                        kind,
                        Stopwatch.GetElapsedTime(candidateStart).TotalMilliseconds);
                    providerInitialized = false;
                }
                double candidateElapsedMs = Stopwatch.GetElapsedTime(candidateStart).TotalMilliseconds;
                logger.LogInformation(
                    "Metadata provider {Kind} initialize finished: Success={Success}, ElapsedMs={ElapsedMs:F0}",
                    kind,
                    providerInitialized,
                    candidateElapsedMs);

                if (providerInitialized)
                {
                    // Commit active and the completion source under one lock: a SwitchAsync that ran
                    // during initialization must not be overwritten by this (stale) attempt.
                    lock (gate)
                    {
                        if (!ReferenceEquals(initialized, completion))
                        {
                            return false;
                        }

                        active = provider;
                        completion.TrySetResult();
                        networkRetryCoordinator.ClearPending(RetryKey);
                    }

                    activity.Update(taskContext, SH.ServiceBackgroundActivityMetadataInitializationCompleted, true, false, false, false);
                    logger.LogInformation(
                        "Metadata initialization succeeded via {Kind} in {ElapsedMs:F0} ms (FellBack={FellBack})",
                        kind,
                        Stopwatch.GetElapsedTime(totalStart).TotalMilliseconds,
                        fellBack);

                    // Only an explicit Proto preference is worth telling the user about; Auto falls
                    // back silently.
                    if (fellBack && preference is MetadataSourceKind.Proto)
                    {
                        NotifyOnMainThread(InfoBarMessage.Warning(SH.ServiceMetadataSourceFallback));
                    }

                    return true;
                }

                fellBack = true;
            }

            retry = true;
            logger.LogWarning(
                "Metadata initialization failed for all candidates (Preference={Preference}, ElapsedMs={ElapsedMs:F0})",
                preference,
                Stopwatch.GetElapsedTime(totalStart).TotalMilliseconds);
            ReportInitializationFailure(completion, activity);
            return false;
        }
        catch (OperationCanceledException)
        {
            logger.LogWarning(
                "Metadata initialization cancelled after {ElapsedMs:F0} ms (TokenCancelled={Cancelled})",
                Stopwatch.GetElapsedTime(totalStart).TotalMilliseconds,
                token.IsCancellationRequested);
            throw;
        }
        catch (Exception exception)
        {
            // The self-start path discards this task, so every non-cancellation failure must be
            // observed here.
            logger.LogWarning(exception, "Metadata initialization attempt failed after {ElapsedMs:F0} ms", Stopwatch.GetElapsedTime(totalStart).TotalMilliseconds);
            retry = true;
            ReportInitializationFailure(completion, activity);
            return false;
        }
        finally
        {
            lock (gate)
            {
                if (ReferenceEquals(initialized, completion) && !IsInitialized)
                {
                    attempt = null;
                    if (retry)
                    {
                        networkRetryCoordinator.MarkPending(RetryKey, SH.ServiceMetadataInitializationFailed);
                    }
                }
            }
        }
    }

    private void ReportInitializationFailure(TaskCompletionSource completion, BackgroundActivityTask activity)
    {
        lock (gate)
        {
            if (!ReferenceEquals(initialized, completion))
            {
                return;
            }
        }

        activity.Update(taskContext, SH.ServiceMetadataInitializationFailed, false, true, false, false);
    }

    private ValueTask<bool> RetryAfterNetworkRecoveryAsync(CancellationToken token)
    {
        return InitializeInternalAsync(token);
    }

    private void OnSourceOptionChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName is nameof(IObservableProperty<MetadataSourceKind>.Value))
        {
            // The setting is already persisted; switching is this service's only job here.
            SwitchAsync(sourceOptions.Source.Value).AsTask().SafeForget();
        }
    }

    private void NotifyOnMainThread(InfoBarMessage message)
    {
        if (XamlApplicationLifetime.Exiting)
        {
            return;
        }

        taskContext.BeginInvokeOnMainThread(() => messenger.Send(message));
    }
}
