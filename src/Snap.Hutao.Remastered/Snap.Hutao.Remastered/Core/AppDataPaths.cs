// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Snap.Hutao.Remastered.Core.Setting;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace Snap.Hutao.Remastered.Core;

internal static class AppDataPaths
{
    // This unpackaged test build always runs in its own profile. The profile root
    // isolates the database, settings, cache, WebView2 data, and other local state.
    public static string? ProfileRoot { get; } = ResolveProfileRoot();

    public static string UnpackagedRoot { get; } = ProfileRoot
        ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SnapHutaoRemastered.ToolboxTest");

    public static string DataDirectorySettingKey => ProfileRoot is null ? SettingKeys.DataDirectory : SettingKeys.ProfileDataDirectory;

    public static string InstanceSuffix { get; } = ProfileRoot is null ? ".toolbox-test"
        : "." + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(ProfileRoot.ToUpperInvariant()))).Substring(0, 24);

    private static string? ResolveProfileRoot()
    {
        if (RuntimeEnvironment.IsPackaged)
        {
            return null;
        }

        string? root = Environment.GetEnvironmentVariable("SNAP_HUTAO_PROFILE_ROOT");
        if (string.IsNullOrWhiteSpace(root))
        {
            root = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "SnapHutaoRemastered.ToolboxTest");
        }

        if (!Path.IsPathFullyQualified(root))
        {
            throw new ArgumentException("SNAP_HUTAO_PROFILE_ROOT must be an absolute path.");
        }

        return Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
    }
}
