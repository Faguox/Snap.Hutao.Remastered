// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Snap.Hutao.Remastered.Core.Property;
using Snap.Hutao.Remastered.Core.Setting;
using Snap.Hutao.Remastered.Factory.Picker;
using Snap.Hutao.Remastered.Service.Notification;
using System.Collections.Frozen;
using System.Collections.ObjectModel;
using System.IO;

namespace Snap.Hutao.Remastered.ViewModel.Home;

[BindableCustomPropertyProvider]
[Service(ServiceLifetime.Singleton)]
public sealed partial class HomeShowcaseState : ObservableObject
{
    private const string DefaultFallbackPortraitUri = "ms-appx:///Resource/Icon/UI_AvatarIcon_Side_Hutao.png";

    private static readonly FrozenSet<string> AllowedPortraitFormats = ((string[])[".png", ".jpg", ".jpeg", ".webp", ".bmp"])
        .ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    private readonly IServiceProvider serviceProvider;
    private readonly ITaskContext taskContext;
    private readonly IMessenger messenger;

    private bool portraitInitialized;
    private string defaultCaptionTitle = "本地立绘";
    private string defaultCaptionSubtitle = "点击按钮选择本地图片";

    [GeneratedConstructor]
    public partial HomeShowcaseState(IServiceProvider serviceProvider);

    public IProperty<bool> IsViewUnloaded { get; } = Property.Create(false);

    [ObservableProperty]
    public partial ImageSource? PortraitImageSource { get; private set; }

    [ObservableProperty]
    public partial bool HasCustomPortrait { get; private set; }

    [ObservableProperty]
    public partial string PortraitCaptionTitle { get; private set; } = "本地立绘";

    [ObservableProperty]
    public partial string PortraitCaptionSubtitle { get; private set; } = "点击按钮选择本地图片";

    public ObservableCollection<RecentFiveStarItem> RecentFiveStars { get; } = [];

    [ObservableProperty]
    public partial bool HasRecentFiveStars { get; private set; }

    [ObservableProperty]
    public partial string RecentFiveStarEmptyHint { get; private set; } = "暂无本地祈愿存档";

    [ObservableProperty]
    public partial string AverageFiveStarText { get; private set; } = "--";

    [ObservableProperty]
    public partial bool HasAverageFiveStar { get; private set; }

    [ObservableProperty]
    public partial string CurrentRoleCapsuleText { get; private set; } = "纯本地启动模式";

    [ObservableProperty]
    public partial string CurrentRoleSubText { get; private set; } = "未登录米游社账号";

    public void EnsureLocalPortraitLoaded()
    {
        if (portraitInitialized)
        {
            return;
        }

        portraitInitialized = true;
        taskContext.BeginInvokeOnMainThread(() => ApplyPortraitPathOnMainThread(LocalSetting.Get(SettingKeys.HomePortraitPath, string.Empty)));
    }

    public void UpdateRecentFiveStarsOnMainThread(IReadOnlyList<RecentFiveStarSnapshot> items, double averagePulls, string emptyHint)
    {
        RecentFiveStars.Clear();
        foreach (RecentFiveStarSnapshot snapshot in items)
        {
            RecentFiveStars.Add(RecentFiveStarItem.FromSnapshotOnMainThread(snapshot));
        }

        HasRecentFiveStars = RecentFiveStars.Count > 0;
        RecentFiveStarEmptyHint = emptyHint;

        if (averagePulls > 0)
        {
            AverageFiveStarText = $"{averagePulls:F1} 抽";
            HasAverageFiveStar = true;
        }
        else
        {
            AverageFiveStarText = "--";
            HasAverageFiveStar = false;
        }

        if (RecentFiveStars.Count > 0)
        {
            RecentFiveStarItem latest = RecentFiveStars[0];
            PortraitCaptionTitle = $"最近出金 · {latest.Name}";
            PortraitCaptionSubtitle = $"{latest.PullCountText} · {latest.PoolLabel}池";
        }
        else
        {
            PortraitCaptionTitle = defaultCaptionTitle;
            PortraitCaptionSubtitle = defaultCaptionSubtitle;
        }
    }

    public void UpdateRoleCapsuleOnMainThread(string primaryText, string secondaryText)
    {
        CurrentRoleCapsuleText = primaryText;
        CurrentRoleSubText = secondaryText;
    }

    [Command("PickPortraitCommand")]
    private async Task PickPortraitAsync()
    {
        IFileSystemPickerInteraction picker = serviceProvider.GetRequiredService<IFileSystemPickerInteraction>();
        FileSystemPickerOptions options = new()
        {
            Title = "选择主页本地立绘",
            FilterName = "图片文件 (*.png;*.jpg;*.jpeg;*.webp;*.bmp)",
            FilterType = "*.png;*.jpg;*.jpeg;*.webp;*.bmp",
        };

        if (picker.PickFile(options) is not (true, { HasValue: true } file))
        {
            return;
        }

        string path = file;
        if (!IsSupportedImageFile(path))
        {
            messenger.Send(InfoBarMessage.Warning("不支持的图片格式，请选择 PNG / JPG / WEBP / BMP 本地图片。"));
            return;
        }

        LocalSetting.Set(SettingKeys.HomePortraitPath, path);
        await taskContext.SwitchToMainThreadAsync();
        ApplyPortraitPathOnMainThread(path);
    }

    private void ApplyPortraitPathOnMainThread(string? configuredPath)
    {
        string? resolvedPath = ResolveLocalPortraitFile(configuredPath);
        if (resolvedPath is not null)
        {
            try
            {
                BitmapImage bitmap = new()
                {
                    DecodePixelWidth = 480,
                    UriSource = new Uri(resolvedPath),
                };

                PortraitImageSource = bitmap;
                HasCustomPortrait = true;
                defaultCaptionTitle = Path.GetFileNameWithoutExtension(resolvedPath);
                defaultCaptionSubtitle = "本地立绘";

                if (RecentFiveStars.Count is 0)
                {
                    PortraitCaptionTitle = defaultCaptionTitle;
                    PortraitCaptionSubtitle = defaultCaptionSubtitle;
                }

                return;
            }
            catch
            {
                // Fall back to lightweight bundled icon if the local file is unreadable.
            }
        }

        PortraitImageSource = new BitmapImage(new Uri(DefaultFallbackPortraitUri))
        {
            DecodePixelWidth = 256,
        };
        HasCustomPortrait = false;
        defaultCaptionTitle = "本地立绘";
        defaultCaptionSubtitle = "点击按钮选择本地图片";

        if (RecentFiveStars.Count is 0)
        {
            PortraitCaptionTitle = defaultCaptionTitle;
            PortraitCaptionSubtitle = defaultCaptionSubtitle;
        }
    }

    private static string? ResolveLocalPortraitFile(string? configuredPath)
    {
        if (string.IsNullOrWhiteSpace(configuredPath))
        {
            return null;
        }

        if (File.Exists(configuredPath) && IsSupportedImageFile(configuredPath))
        {
            return configuredPath;
        }

        if (Directory.Exists(configuredPath))
        {
            try
            {
                return Directory
                    .EnumerateFiles(configuredPath, "*", SearchOption.TopDirectoryOnly)
                    .FirstOrDefault(IsSupportedImageFile);
            }
            catch
            {
                return null;
            }
        }

        return null;
    }

    private static bool IsSupportedImageFile(string path)
    {
        return AllowedPortraitFormats.Contains(Path.GetExtension(path));
    }
}
