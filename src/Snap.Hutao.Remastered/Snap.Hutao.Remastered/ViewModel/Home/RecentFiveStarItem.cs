// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Microsoft.UI.Xaml.Media;
using Snap.Hutao.Remastered.Web.Hoyolab.Hk4e.Event.GachaInfo;
using Windows.UI;

namespace Snap.Hutao.Remastered.ViewModel.Home;

public sealed record RecentFiveStarSnapshot(string Name, int PullCount, GachaType PoolType);

public sealed class RecentFiveStarItem
{
    public RecentFiveStarItem(string name, int pullCount, GachaType poolType, Brush pullToneBrush)
    {
        Name = name;
        PullCount = pullCount;
        PoolType = poolType;
        PullCountText = $"{pullCount} 抽";
        PoolLabel = GetPoolLabel(poolType);
        PullToneBrush = pullToneBrush;
    }

    public string Name { get; }

    public int PullCount { get; }

    public GachaType PoolType { get; }

    public string PullCountText { get; }

    public string PoolLabel { get; }

    public Brush PullToneBrush { get; }

    public static RecentFiveStarItem FromSnapshotOnMainThread(RecentFiveStarSnapshot snapshot)
    {
        Color color = GetPullColor(snapshot.PullCount, snapshot.PoolType);
        return new(snapshot.Name, snapshot.PullCount, snapshot.PoolType, new SolidColorBrush(color));
    }

    private static string GetPoolLabel(GachaType poolType)
    {
        return poolType switch
        {
            GachaType.ActivityAvatar or GachaType.SpecialActivityAvatar => "角色",
            GachaType.ActivityWeapon => "武器",
            GachaType.Standard => "常驻",
            GachaType.ActivityCity => "集录",
            _ => "祈愿",
        };
    }

    private static Color GetPullColor(int pullCount, GachaType poolType)
    {
        int softPity = poolType is GachaType.ActivityWeapon ? 63 : 74;
        int luckyThreshold = poolType is GachaType.ActivityWeapon ? 35 : 40;

        if (pullCount <= luckyThreshold)
        {
            return Color.FromArgb(0xFF, 0x2E, 0xA0, 0x43);
        }

        if (pullCount >= softPity)
        {
            return Color.FromArgb(0xFF, 0xE6, 0x7E, 0x22);
        }

        return Color.FromArgb(0xFF, 0x00, 0x78, 0xD4);
    }
}
