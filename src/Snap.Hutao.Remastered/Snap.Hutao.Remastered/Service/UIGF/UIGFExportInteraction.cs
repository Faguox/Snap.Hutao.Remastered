// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Microsoft.UI.Xaml.Controls;
using Snap.Hutao.Remastered.Factory.ContentDialog;
using Snap.Hutao.Remastered.Factory.Picker;
using Snap.Hutao.Remastered.Model.InterChange.GachaLog;
using Snap.Hutao.Remastered.Service.GachaLog;
using Snap.Hutao.Remastered.Service.Metadata;
using Snap.Hutao.Remastered.Service.Notification;
using Snap.Hutao.Remastered.UI.Xaml.View.Dialog;
using System.Collections.Immutable;

namespace Snap.Hutao.Remastered.Service.UIGF;

public interface IUIGFExportInteraction
{
    ValueTask ExportAsync(UIGFVersion version, uint? preselectedUid = null, CancellationToken token = default);
}

[Service(ServiceLifetime.Singleton, typeof(IUIGFExportInteraction))]
public sealed partial class UIGFExportInteraction : IUIGFExportInteraction
{
    private readonly IFileSystemPickerInteraction fileSystemPickerInteraction;
    private readonly IContentDialogFactory contentDialogFactory;
    private readonly IGachaLogRepository gachaLogRepository;
    private readonly IMetadataService metadataService;
    private readonly IServiceProvider serviceProvider;
    private readonly IUIGFService uigfService;
    private readonly IMessenger messenger;

    [GeneratedConstructor]
    public partial UIGFExportInteraction(IServiceProvider serviceProvider);

    public async ValueTask ExportAsync(UIGFVersion version, uint? preselectedUid = null, CancellationToken token = default)
    {
        ImmutableArray<string> rawUids = gachaLogRepository.GetGachaArchiveUidImmutableArray();
        if (rawUids.IsDefaultOrEmpty)
        {
            messenger.Send(InfoBarMessage.Warning("暂无可导出的本地祈愿存档。"));
            return;
        }

        if (!metadataService.IsInitialized)
        {
            await metadataService.InitializeOfflineAsync(token).ConfigureAwait(false);
        }

        if (!metadataService.IsInitialized)
        {
            ContentDialogResult confirm = await contentDialogFactory
                .CreateForConfirmCancelAsync(
                    "需要初始化游戏元数据",
                    "导出 UIGF JSON 需要角色与武器名称及星级映射数据。是否现在初始化元数据并继续导出？",
                    ContentDialogButton.Primary)
                .ConfigureAwait(false);

            if (confirm is not ContentDialogResult.Primary)
            {
                return;
            }

            using CancellationTokenSource timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(45));
            try
            {
                bool initialized = await metadataService.InitializeInternalAsync(timeoutCts.Token).ConfigureAwait(false);
                if (!initialized)
                {
                    messenger.Send(InfoBarMessage.Warning("游戏元数据初始化未完成，暂时无法导出 UIGF JSON。"));
                    return;
                }
            }
            catch (OperationCanceledException) when (timeoutCts.IsCancellationRequested && !token.IsCancellationRequested)
            {
                messenger.Send(InfoBarMessage.Warning("初始化游戏元数据超时，请检查网络后重试。"));
                return;
            }
        }

        ImmutableArray<uint> uids;
        if (preselectedUid is { } targetUid)
        {
            uids = [targetUid];
        }
        else
        {
            ImmutableArray<uint> allUids = rawUids.SelectAsArray(uint.Parse);
            bool isLegacyVersion = version is UIGFVersion.UIGF22 or UIGFVersion.UIGF23 or UIGFVersion.UIGF24 or UIGFVersion.UIGF30;
            using (IServiceScope scope = serviceProvider.CreateScope())
            {
                UIGFExportDialog exportDialog = await contentDialogFactory
                    .CreateInstanceAsync<UIGFExportDialog>(scope.ServiceProvider, allUids, isLegacyVersion)
                    .ConfigureAwait(false);
                if (await exportDialog.GetSelectedUidsAsync().ConfigureAwait(false) is not (true, { } selectedUids))
                {
                    return;
                }

                uids = selectedUids;
            }
        }

        if (uids.IsDefaultOrEmpty)
        {
            return;
        }

        string defaultFileName = preselectedUid is { } singleUid
            ? $"Snap Hutao Remastered {singleUid} {version}.json"
            : $"Snap Hutao Remastered {version}.json";

        FileSystemPickerOptions pickerOptions = new()
        {
            Title = SH.ViewModelGachaLogUIGFExportPickerTitle,
            DefaultFileName = defaultFileName,
            FilterName = SH.ViewModelGachaLogExportFileType,
            FilterType = "*.json",
        };

        if (fileSystemPickerInteraction.SaveFile(pickerOptions) is not (true, { HasValue: true } file))
        {
            return;
        }

        UIGFExportOptions options = new()
        {
            FilePath = file,
            GachaArchiveUids = uids,
            Version = version,
        };

        try
        {
            await uigfService.ExportAsync(options, token).ConfigureAwait(false);
            messenger.Send(InfoBarMessage.Success(SH.ViewModelUIGFExportSuccess));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            messenger.Send(InfoBarMessage.Error(SH.ViewModelUIGFExportError, ex));
        }
    }
}
