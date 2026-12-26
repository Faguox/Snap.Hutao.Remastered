// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using System;
using System.Globalization;
using System.IO;
using System.Text;

namespace Snap.Hutao.Remastered.Core.Diagnostics;

/// <summary>
/// Best-effort diagnostics for failures that happen before the normal logger and
/// database are available. This file contains startup stages and exception text only;
/// it never records command-line arguments, account data, or network credentials.
/// </summary>
internal static class StartupDiagnostics
{
    private static readonly object SyncRoot = new();
    private static bool initialized;
    private static string? logFilePath;

    public static string? LogFilePath
    {
        get
        {
            lock (SyncRoot)
            {
                EnsureInitialized();
                return logFilePath;
            }
        }
    }

    public static void Write(string message)
    {
        try
        {
            lock (SyncRoot)
            {
                EnsureInitialized();
                if (logFilePath is null)
                {
                    return;
                }

                string line = string.Create(
                    CultureInfo.InvariantCulture,
                    $"{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss.fff zzz} [pid {Environment.ProcessId}] {message}{Environment.NewLine}");
                File.AppendAllText(logFilePath, line, Encoding.UTF8);
            }
        }
        catch
        {
            // Diagnostics must never be the reason startup fails.
        }
    }

    public static void WriteException(string stage, Exception exception)
    {
        Write($"{stage}: {exception}");
    }

    private static void EnsureInitialized()
    {
        if (initialized)
        {
            return;
        }

        initialized = true;
        try
        {
            string root = ResolveProfileRoot();
            string directory = Path.Combine(root, "Logs");
            Directory.CreateDirectory(directory);
            string fileName = string.Create(
                CultureInfo.InvariantCulture,
                $"startup-{DateTime.Now:yyyyMMdd-HHmmss}-{Environment.ProcessId}.log");
            logFilePath = Path.Combine(directory, fileName);
            File.WriteAllText(logFilePath, string.Empty, Encoding.UTF8);
        }
        catch
        {
            logFilePath = null;
        }
    }

    private static string ResolveProfileRoot()
    {
        string? overridden = Environment.GetEnvironmentVariable("SNAP_HUTAO_PROFILE_ROOT");
        if (!string.IsNullOrWhiteSpace(overridden) && Path.IsPathFullyQualified(overridden))
        {
            return Path.TrimEndingDirectorySeparator(Path.GetFullPath(overridden));
        }

        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SnapHutaoRemastered.ToolboxTest");
    }
}
