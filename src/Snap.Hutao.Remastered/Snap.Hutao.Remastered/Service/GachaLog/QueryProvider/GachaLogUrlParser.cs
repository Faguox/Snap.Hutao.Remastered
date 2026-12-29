// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using System.Collections.Specialized;
using System.Text;
using System.Text.RegularExpressions;
using System.Web;

namespace Snap.Hutao.Remastered.Service.GachaLog.QueryProvider;

/// <summary>
/// Genshin Wish Export (biuuu/genshin-wish-export) compatible URL extraction,
/// authkey encoding repair, host/region classification, and output_log path discovery.
/// Pure logic with zero UI dependencies so it can be unit-tested directly.
/// </summary>
public static partial class GachaLogUrlParser
{
    private static readonly string[] OverseaHostMarkers =
    [
        "hoyoverse.com",
        "webstatic-sea",
        "hk4e-api-os",
        "public-operation-hk4e-sg",
    ];

    public static IReadOnlyList<string> ExtractUrlsFromCacheBytes(ReadOnlySpan<byte> bytes)
    {
        List<string> matches = [];
        HashSet<string> seen = new(StringComparer.Ordinal);
        ReadOnlySpan<byte> httpsPrefix = "https://"u8;

        int searchEnd = bytes.Length;
        while (searchEnd > 0)
        {
            int index = bytes[..searchEnd].LastIndexOf(httpsPrefix);
            if (index < 0)
            {
                break;
            }

            ReadOnlySpan<byte> tail = bytes[index..];
            int length = 0;
            while (length < tail.Length)
            {
                byte b = tail[length];
                if (b <= 0x20 || b >= 0x7F || b is (byte)'"' or (byte)'\'' or (byte)'<' or (byte)'>')
                {
                    break;
                }

                length++;
            }

            if (length > 32)
            {
                string candidate = Encoding.ASCII.GetString(tail[..length]);
                if (IsLikelyGenshinWishUrl(candidate) && seen.Add(candidate))
                {
                    matches.Add(candidate);
                }
            }

            searchEnd = index;
        }

        return matches;
    }

    public static IReadOnlyList<string> ExtractUrlsFromText(string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return [];
        }

        MatchCollection regexMatches = WishUrlRegex().Matches(text);
        if (regexMatches.Count is 0)
        {
            return [];
        }

        List<string> results = new(regexMatches.Count);
        HashSet<string> seen = new(StringComparer.Ordinal);

        // Return newest-first (last occurrence in log/cache has priority, matching GWE).
        for (int i = regexMatches.Count - 1; i >= 0; i--)
        {
            string url = regexMatches[i].Value.TrimEnd('\0', '\r', '\n', ' ', '"', '\'', ')', ']');
            if (IsLikelyGenshinWishUrl(url) && seen.Add(url))
            {
                results.Add(url);
            }
        }

        return results;
    }

    public static string FixAuthkeyEncoding(string url)
    {
        if (string.IsNullOrEmpty(url))
        {
            return url;
        }

        Match match = AuthkeyParamRegex().Match(url);
        if (!match.Success)
        {
            return url;
        }

        string rawAuthkey = match.Groups[1].Value;
        if ((rawAuthkey.Contains('=') || rawAuthkey.Contains('+') || rawAuthkey.Contains('/'))
            && !rawAuthkey.Contains('%'))
        {
            string encoded = Uri.EscapeDataString(rawAuthkey);
            return string.Concat(url.AsSpan(0, match.Groups[1].Index), encoded, url.AsSpan(match.Groups[1].Index + match.Groups[1].Length));
        }

        return url;
    }

    public static bool TryNormalizeQuery(string rawUrl, string preferredLang, out GachaLogQuery query)
    {
        query = default;
        if (string.IsNullOrWhiteSpace(rawUrl))
        {
            return false;
        }

        string repaired = FixAuthkeyEncoding(rawUrl.Trim());
        int fragmentIndex = repaired.IndexOf('#', StringComparison.Ordinal);
        if (fragmentIndex >= 0)
        {
            repaired = repaired[..fragmentIndex];
        }

        if (!Uri.TryCreate(repaired, UriKind.Absolute, out Uri? uri)
            || (uri.Scheme is not "https" and not "http")
            || string.IsNullOrEmpty(uri.Query))
        {
            return false;
        }

        NameValueCollection parameters = HttpUtility.ParseQueryString(uri.Query);
        string? authkey = parameters["authkey"];
        if (string.IsNullOrWhiteSpace(authkey))
        {
            return false;
        }

        // Remove paging/type parameters that belong to per-request options (exact GWE behavior).
        parameters.Remove("page");
        parameters.Remove("size");
        parameters.Remove("gacha_type");
        parameters.Remove("end_id");

        if (!string.IsNullOrWhiteSpace(preferredLang))
        {
            parameters.Set("lang", preferredLang);
        }

        bool isOversea = IsOverseaHost(uri.Host)
            || string.Equals(parameters["game_biz"], "hk4e_global", StringComparison.OrdinalIgnoreCase)
            || (parameters["region"]?.StartsWith("os_", StringComparison.OrdinalIgnoreCase) is true);

        string? normalized = parameters.ToString();
        if (string.IsNullOrEmpty(normalized))
        {
            return false;
        }

        query = new(normalized, isOversea);
        return true;
    }

    public static bool TryExtractGameDataFolderFromOutputLog(string logText, [NotNullWhen(true)] out string? dataFolderPath)
    {
        dataFolderPath = null;
        if (string.IsNullOrEmpty(logText))
        {
            return false;
        }

        Match match = GameDataFolderRegex().Match(logText);
        if (!match.Success)
        {
            return false;
        }

        dataFolderPath = match.Value.Trim();
        return !string.IsNullOrEmpty(dataFolderPath);
    }

    private static bool IsLikelyGenshinWishUrl(string url)
    {
        if (!url.Contains("authkey=", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return url.Contains("auth_appid=webview_gacha", StringComparison.OrdinalIgnoreCase)
            || url.Contains("e20190909gacha", StringComparison.OrdinalIgnoreCase)
            || url.Contains("getGachaLog", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsOverseaHost(string host)
    {
        foreach (string marker in OverseaHostMarkers)
        {
            if (host.Contains(marker, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    [GeneratedRegex(@"https://[^\s""'<>]+?authkey=[^\s""'<>#]+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex WishUrlRegex();

    [GeneratedRegex(@"authkey=([^&#]+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex AuthkeyParamRegex();

    [GeneratedRegex(@"[A-Za-z]:[/\\][^\r\n:*?""<>|]+?(?:GenshinImpact_Data|YuanShen_Data)", RegexOptions.CultureInvariant)]
    private static partial Regex GameDataFolderRegex();
}
