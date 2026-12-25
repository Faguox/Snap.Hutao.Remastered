// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Snap.Hutao.Remastered.Core.Logging;

/// <summary>
/// Telemetry is intentionally disabled in the local-only toolbox build.
/// The members remain as no-op compatibility shims for code paths that still reference them.
/// </summary>
public static class LoggerFactoryExtension
{
    public static IDisposable InitializeSentry()
    {
        return NoopDisposable.Instance;
    }

    extension(ILoggingBuilder builder)
    {
        public ILoggingBuilder AddSentryTelemetry()
        {
            return builder;
        }
    }

    private sealed class NoopDisposable : IDisposable
    {
        public static NoopDisposable Instance { get; } = new();

        public void Dispose()
        {
        }
    }
}
