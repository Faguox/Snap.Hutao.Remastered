// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Snap.Hutao.Remastered.Core.Diagnostics;
using System.Text.RegularExpressions;

namespace Snap.Hutao.Remastered.Core.Logging;

/// <summary>
/// Writes structured runtime diagnostics to the local toolbox log file so release builds
/// remain observable without external telemetry. Sensitive credential parameters are scrubbed.
/// </summary>
internal sealed partial class LocalFileLoggerProvider : ILoggerProvider
{
    private static readonly string[] VerboseCategoryPrefixes =
    [
        "Snap.Hutao.Remastered.Service.User",
        "Snap.Hutao.Remastered.ViewModel.User",
        "Snap.Hutao.Remastered.UI.Xaml.View.Dialog.UserQRCodeDialog",
        "Snap.Hutao.Remastered.Service.Metadata",
        "Snap.Hutao.Remastered.Service.Git",
        "Snap.Hutao.Remastered.Service.GachaLog",
        "Snap.Hutao.Remastered.ViewModel.GachaLog",
        "Snap.Hutao.Remastered.UI.Xaml.Behavior",
    ];

    public ILogger CreateLogger(string categoryName)
    {
        return new LocalFileLogger(categoryName);
    }

    public void Dispose()
    {
    }

    private static bool IsVerboseCategory(string categoryName)
    {
        foreach (string prefix in VerboseCategoryPrefixes)
        {
            if (categoryName.StartsWith(prefix, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    private static string Sanitize(string value)
    {
        return SensitiveTokenRegex().Replace(value, "$1=<redacted>");
    }

    [GeneratedRegex(@"(?i)\b(stoken|stoken_v2|ltoken|ltoken_v2|cookie_token|cookie_token_v2|authkey|ticket|game_token)\s*=\s*[^;\s&""']+", RegexOptions.CultureInvariant)]
    private static partial Regex SensitiveTokenRegex();

    private sealed class LocalFileLogger : ILogger
    {
        private readonly string categoryName;
        private readonly bool verbose;

        public LocalFileLogger(string categoryName)
        {
            this.categoryName = categoryName;
            verbose = IsVerboseCategory(categoryName);
        }

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull
        {
            return null;
        }

        public bool IsEnabled(LogLevel logLevel)
        {
            if (logLevel is LogLevel.None)
            {
                return false;
            }

            if (logLevel >= LogLevel.Information)
            {
                return true;
            }

            return verbose && logLevel >= LogLevel.Debug;
        }

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel))
            {
                return;
            }

            string message = Sanitize(formatter(state, exception));
            string shortCategory = categoryName.StartsWith("Snap.Hutao.Remastered.", StringComparison.Ordinal)
                ? categoryName["Snap.Hutao.Remastered.".Length..]
                : categoryName;

            if (exception is not null)
            {
                StartupDiagnostics.Write($"[{logLevel}] [{shortCategory}] {message} | {exception.GetType().Name}: {Sanitize(exception.Message)}");
            }
            else
            {
                StartupDiagnostics.Write($"[{logLevel}] [{shortCategory}] {message}");
            }
        }
    }
}
