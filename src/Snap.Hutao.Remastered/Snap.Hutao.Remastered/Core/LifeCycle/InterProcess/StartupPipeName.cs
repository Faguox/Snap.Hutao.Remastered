// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Snap.Hutao.Remastered.Core.LifeCycle.InterProcess;

internal static class StartupPipeName
{
    private const string Prefix = "Snap.Hutao.Remastered.Startup.";
    private const int ProfileHashLength = 24;

    public static string ForUser(string userSid, string profileSuffix)
    {
        return Prefix + userSid + profileSuffix;
    }

    public static bool IsForUser(string name, string userSid)
    {
        string userPipe = ForUser(userSid, string.Empty);
        return name.Equals(userPipe, global::System.StringComparison.Ordinal)
            || (name.Length == userPipe.Length + 1 + ProfileHashLength
                && name.StartsWith(userPipe, global::System.StringComparison.Ordinal)
                && name[userPipe.Length] == '.'
                && IsAllAsciiHexDigits(name.AsSpan(userPipe.Length + 1)));
    }

    private static bool IsAllAsciiHexDigits(global::System.ReadOnlySpan<char> span)
    {
        foreach (char ch in span)
        {
            if (!char.IsAsciiHexDigit(ch))
            {
                return false;
            }
        }

        return true;
    }
}
