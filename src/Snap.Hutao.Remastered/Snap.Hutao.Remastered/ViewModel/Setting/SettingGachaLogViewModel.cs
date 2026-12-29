// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI.Xaml.Controls;
using Snap.Hutao.Remastered.Factory.ContentDialog;
using Snap.Hutao.Remastered.Factory.Picker;
using Snap.Hutao.Remastered.Model.InterChange.GachaLog;
using Snap.Hutao.Remastered.Service;
using Snap.Hutao.Remastered.Service.Notification;
using Snap.Hutao.Remastered.Service.UIGF;
using Snap.Hutao.Remastered.UI.Xaml.View.Dialog;
using System.Collections.Immutable;
using System.IO;

namespace Snap.Hutao.Remastered.ViewModel.Setting;

[Service(ServiceLifetime.Scoped)]
[BindableCustomPropertyProvider]
public sealed partial class SettingGachaLogViewModel : Abstraction.ViewModel
{
    private readonly IFileSystemPickerInteraction fileSystemPickerInteraction;
    private readonly IUIGFExportInteraction uigfExportInteraction;
    private readonly IContentDialogFactory contentDialogFactory;
    private readonly IServiceProvider serviceProvider;
    private readonly IUIGFService uigfService;
    private readonly IMessenger messenger;

    [GeneratedConstructor]
    public partial SettingGachaLogViewModel(IServiceProvider serviceProvider);

    public partial AppOptions AppOptions { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SelectedUIGFVersionIndex))]
    public partial UIGFVersion SelectedUIGFVersion { get; set; } = UIGFVersion.UIGF42;
    public ImmutableArray<UIGFVersion> UIGFVersions { get; } = [UIGFVersion.UIGF22, UIGFVersion.UIGF23, UIGFVersion.UIGF24, UIGFVersion.UIGF30, UIGFVersion.UIGF40, UIGFVersion.UIGF41, UIGFVersion.UIGF42];

    public int SelectedUIGFVersionIndex
    {
        get => UIGFVersions.IndexOf(SelectedUIGFVersion);
        set
        {
            // A selector can briefly report -1 while its items are attaching.
            // That visual state must not replace the selected export version.
            if ((uint)value < (uint)UIGFVersions.Length) SelectedUIGFVersion = UIGFVersions[value];
        }
    }

    [Command("ImportUIGFJsonCommand")]
    private async Task ImportUIGFJsonAsync()
    {

        FileSystemPickerOptions pickerOptions = new()
        {
            Title = SH.ViewModelGachaUIGFImportPickerTitile,
            FilterName = SH.ViewModelGachaLogExportFileType,
            FilterType = "*.json",
        };

        if (fileSystemPickerInteraction.PickFile(pickerOptions) is not (true, { HasValue: true } file))
        {
            return;
        }

        if (!uigfService.Parse(await File.ReadAllTextAsync(file), out UIGF4? uigf))
        {
            messenger.Send(InfoBarMessage.Error(SH.ViewModelImportWarningTitle, SH.ViewModelImportWarningMessage));

            return;
        }

        if (uigf!.Hk4e.IsDefaultOrEmpty)
        {
            messenger.Send(InfoBarMessage.Warning(SH.ViewModelUIGFImportNoHk4eEntry));
            return;
        }

        if (uigf.Hk4e.Select(entry => entry.Uid).ToHashSet().Count != uigf.Hk4e.Length)
        {
            messenger.Send(InfoBarMessage.Warning(SH.ViewModelUIGFImportDuplicatedHk4eEntry));
            return;
        }

        UIGFImportDialog importDialog = await contentDialogFactory.CreateInstanceAsync<UIGFImportDialog>(serviceProvider, uigf).ConfigureAwait(false);
        if (await importDialog.GetSelectedUidsAsync().ConfigureAwait(false) is not (true, { } uids))
        {
            return;
        }

        if (uids is null or { Count: 0 })
        {
            messenger.Send(InfoBarMessage.Warning(SH.ViewModelUIGFImportNoSelectedEntry));
            return;
        }

        UIGFImportOptions options = new()
        {
            UIGF = uigf,
            GachaArchiveUids = uids,
        };

        ContentDialog dialog = await contentDialogFactory
            .CreateForIndeterminateProgressAsync(SH.ViewModelUIGFImportingProgressTitle)
            .ConfigureAwait(false);

        using (await contentDialogFactory.BlockAsync(dialog).ConfigureAwait(false))
        {
            try
            {
                await uigfService.ImportAsync(options).ConfigureAwait(false);
                messenger.Send(InfoBarMessage.Success(SH.ViewModelUIGFImportSuccess));
            }
            catch (Exception ex)
            {
                messenger.Send(InfoBarMessage.Error(SH.ViewModelUIGFImportError, ex));
            }
        }
    }

    [Command("ExportUIGFJsonCommand")]
    private async Task ExportUIGFJsonAsync()
    {
        await uigfExportInteraction.ExportAsync(SelectedUIGFVersion, preselectedUid: null, CancellationToken).ConfigureAwait(false);
    }
}
