// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Snap.Hutao.Remastered.Core.Property;
using Snap.Hutao.Remastered.Core.Setting;
using Snap.Hutao.Remastered.Model;
using Snap.Hutao.Remastered.Service.Abstraction;
using System.Collections.Immutable;

namespace Snap.Hutao.Remastered.Service.DailyNote;

[Service(ServiceLifetime.Singleton)]
public sealed partial class DailyNoteOptions : DbStoreOptions
{
    private const int OneMinute = 60;

    private readonly ITileRefreshScheduler tileRefreshScheduler;

    [GeneratedConstructor(CallBaseConstructor = true)]
    public partial DailyNoteOptions(IServiceProvider serviceProvider);

    public ImmutableArray<NameValue<int>> RefreshTimes { get; } =
    [
        new(SH.ViewModelDailyNoteRefreshTime4, OneMinute * 4),
        new(SH.ViewModelDailyNoteRefreshTime8, OneMinute * 8),
        new(SH.ViewModelDailyNoteRefreshTime30, OneMinute * 30),
        new(SH.ViewModelDailyNoteRefreshTime40, OneMinute * 40),
        new(SH.ViewModelDailyNoteRefreshTime60, OneMinute * 60),
    ];

    [field: MaybeNull]
    public IObservableProperty<bool> IsAutoRefreshEnabled { get => field ??= CreateProperty(SettingKeys.DailyNoteIsAutoRefreshEnabled, false).WithValueChangedCallback(OnIsAutoRefreshEnabledChanged, this); }

    [field: MaybeNull]
    public IObservableProperty<NameValue<int>?> SelectedRefreshTime { get => field ??= CreateProperty(SettingKeys.DailyNoteRefreshSeconds, OneMinute * 30).WithValueChangedCallback(OnSelectedRefreshTimeChanged, this).AsNameValue(RefreshTimes); }

    [field: MaybeNull]
    public IObservableProperty<bool> IsReminderNotification { get => field ??= CreateProperty(SettingKeys.DailyNoteReminderNotify, false); }

    [field: MaybeNull]
    public IObservableProperty<bool> IsSilentWhenPlayingGame { get => field ??= CreateProperty(SettingKeys.DailyNoteSilentWhenPlayingGame, false); }

    [field: MaybeNull]
    public IObservableProperty<string?> WebhookUrl { get => field ??= CreateProperty(SettingKeys.DailyNoteWebhookUrl); }

    [field: MaybeNull]
    public IObservableProperty<string?> TileBackgroundAvatarId { get => field ??= CreateProperty(SettingKeys.DailyNoteTileBackgroundAvatarId); }

    [field: MaybeNull]
    public IObservableProperty<string?> TileBackgroundUid { get => field ??= CreateProperty(SettingKeys.DailyNoteTileBackgroundUid); }

    private static void OnIsAutoRefreshEnabledChanged(bool value, DailyNoteOptions options)
    {
        // Background Quartz scheduling is removed in the local-only toolbox build.
    }

    private static void OnSelectedRefreshTimeChanged(int value, DailyNoteOptions options)
    {
        options.tileRefreshScheduler.SyncIntervalAsync(Math.Max(1, value / 60), XamlApplicationLifetime.ShutdownToken).AsTask().SafeForget();
    }
}
