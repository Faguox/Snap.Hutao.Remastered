// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using System.Collections.Concurrent;

namespace Snap.Hutao.Remastered.Service.SignIn;

public interface ISignInStateCache
{
    bool TryGet(string uid, [NotNullWhen(true)] out SignInStatus? status);

    void Set(string uid, SignInStatus status);

    ValueTask<IDisposable> AcquireUidLockAsync(string uid, CancellationToken token = default);
}

[Service(ServiceLifetime.Singleton, typeof(ISignInStateCache))]
public sealed class SignInStateCache : ISignInStateCache
{
    private readonly ConcurrentDictionary<string, SignInStatus> statusByUid = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, SemaphoreSlim> locksByUid = new(StringComparer.Ordinal);

    public bool TryGet(string uid, [NotNullWhen(true)] out SignInStatus? status)
    {
        if (string.IsNullOrEmpty(uid))
        {
            status = null;
            return false;
        }

        return statusByUid.TryGetValue(uid, out status);
    }

    public void Set(string uid, SignInStatus status)
    {
        if (string.IsNullOrEmpty(uid))
        {
            return;
        }

        statusByUid[uid] = status;
    }

    public async ValueTask<IDisposable> AcquireUidLockAsync(string uid, CancellationToken token = default)
    {
        SemaphoreSlim gate = locksByUid.GetOrAdd(uid, static _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(token).ConfigureAwait(false);
        return new Releaser(gate);
    }

    private sealed class Releaser : IDisposable
    {
        private SemaphoreSlim? gate;

        public Releaser(SemaphoreSlim gate)
        {
            this.gate = gate;
        }

        public void Dispose()
        {
            Interlocked.Exchange(ref gate, null)?.Release();
        }
    }
}
