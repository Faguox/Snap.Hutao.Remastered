// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Snap.Hutao.Remastered.Service.GachaLog.QueryProvider;
using System.Text;

namespace Snap.Hutao.Remastered.Test.RuntimeBehavior;

[TestClass]
public sealed class GachaLogUrlParserTest
{
    [TestMethod]
    public void ExtractUrlsFromCacheBytesReturnsNewestFirstAcrossDomains()
    {
        const string oldCn = "https://webstatic.mihoyo.com/hk4e/event/e20190909gacha-v3/index.html?authkey_ver=1&auth_appid=webview_gacha&authkey=OLD_KEY&game_biz=hk4e_cn#/log";
        const string newOs = "https://gs.hoyoverse.com/genshin/event/e20190909gacha-v3/index.html?authkey_ver=1&auth_appid=webview_gacha&authkey=NEW_KEY&game_biz=hk4e_global#/log";
        const string noise = "https://example.com/not-a-wish-url?foo=bar";

        byte[] payload = Encoding.ASCII.GetBytes($"prefix\0{oldCn}\0{noise}\0{newOs}\0suffix");

        IReadOnlyList<string> urls = GachaLogUrlParser.ExtractUrlsFromCacheBytes(payload);

        Assert.AreEqual(2, urls.Count);
        Assert.AreEqual(newOs, urls[0]);
        Assert.AreEqual(oldCn, urls[1]);
    }

    [TestMethod]
    public void ExtractUrlsFromTextParsesCloudGenshinLogNewestFirst()
    {
        const string log = """
            [INFO] opening https://webstatic.mihoyo.com/hk4e/event/e20190909gacha-v3/index.html?authkey_ver=1&auth_appid=webview_gacha&authkey=FIRST_KEY#/log
            [INFO] unrelated https://mihoyo.com/home
            [INFO] opening "https://public-operation-hk4e.mihoyo.com/gacha_info/api/getGachaLog?authkey_ver=1&authkey=SECOND_KEY&gacha_type=301&page=1"
            """;

        IReadOnlyList<string> urls = GachaLogUrlParser.ExtractUrlsFromText(log);

        Assert.AreEqual(2, urls.Count);
        Assert.IsTrue(urls[0].Contains("authkey=SECOND_KEY", StringComparison.Ordinal));
        Assert.IsTrue(urls[1].Contains("authkey=FIRST_KEY", StringComparison.Ordinal));
    }

    [TestMethod]
    public void FixAuthkeyEncodingRepairsUnencodedBase64CharactersOnlyOnce()
    {
        const string raw = "https://webstatic.mihoyo.com/hk4e/event/e20190909gacha-v3/index.html?authkey=ab+cd/ef==&auth_appid=webview_gacha#/log";
        string repaired = GachaLogUrlParser.FixAuthkeyEncoding(raw);

        Assert.IsTrue(repaired.Contains("authkey=ab%2Bcd%2Fef%3D%3D&", StringComparison.Ordinal));
        Assert.AreEqual(repaired, GachaLogUrlParser.FixAuthkeyEncoding(repaired));
    }

    [TestMethod]
    public void TryNormalizeQueryStripsFragmentAndPagingAndDetectsRegion()
    {
        const string osUrl = "https://gs.hoyoverse.com/genshin/event/e20190909gacha-v3/index.html?authkey_ver=1&authkey=ab+cd/ef==&page=2&size=20&gacha_type=301&end_id=999&lang=en-us#/log";

        bool ok = GachaLogUrlParser.TryNormalizeQuery(osUrl, "zh-cn", out GachaLogQuery query);

        Assert.IsTrue(ok);
        Assert.IsTrue(query.IsOversea);
        Assert.IsTrue(query.Query.Contains("authkey=ab%2bcd%2fef%3d%3d", StringComparison.OrdinalIgnoreCase));
        Assert.IsTrue(query.Query.Contains("lang=zh-cn", StringComparison.OrdinalIgnoreCase));
        Assert.IsFalse(query.Query.Contains("page=", StringComparison.OrdinalIgnoreCase));
        Assert.IsFalse(query.Query.Contains("size=", StringComparison.OrdinalIgnoreCase));
        Assert.IsFalse(query.Query.Contains("gacha_type=", StringComparison.OrdinalIgnoreCase));
        Assert.IsFalse(query.Query.Contains("end_id=", StringComparison.OrdinalIgnoreCase));
        Assert.IsFalse(query.Query.Contains('#', StringComparison.Ordinal));
    }

    [TestMethod]
    public void TryExtractGameDataFolderFromOutputLogHandlesCnAndOverseaAndMultiPathLine()
    {
        const string cnLog = "Warmup: C:\\Temp\\cache.bin -> D:\\Genshin Impact\\Genshin Impact game\\YuanShen_Data\\StreamingAssets\\info.txt";
        Assert.IsTrue(GachaLogUrlParser.TryExtractGameDataFolderFromOutputLog(cnLog, out string? cnFolder));
        Assert.AreEqual("D:\\Genshin Impact\\Genshin Impact game\\YuanShen_Data", cnFolder);

        const string osLog = "Mono path[0] = 'E:/Games/GenshinImpact/GenshinImpact_Data/Managed'";
        Assert.IsTrue(GachaLogUrlParser.TryExtractGameDataFolderFromOutputLog(osLog, out string? osFolder));
        Assert.AreEqual("E:/Games/GenshinImpact/GenshinImpact_Data", osFolder);
    }
}
