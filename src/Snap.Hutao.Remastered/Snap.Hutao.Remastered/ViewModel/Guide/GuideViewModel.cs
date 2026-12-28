// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.
// Copyright (c) Snap Hutao RP. All rights reserved.
// Licensed under the MIT license.

using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Windows.AppLifecycle;
using Snap.Hutao.Remastered.Core;
using Snap.Hutao.Remastered.Core.Database;
using Snap.Hutao.Remastered.Core.Logging;
using Snap.Hutao.Remastered.Core.Setting;
using Snap.Hutao.Remastered.Core.Shell;
using Snap.Hutao.Remastered.Factory.ContentDialog;
using Snap.Hutao.Remastered.Factory.Picker;
using Snap.Hutao.Remastered.Factory.Progress;
using Snap.Hutao.Remastered.Model;
using Snap.Hutao.Remastered.Service;
using Snap.Hutao.Remastered.Service.Notification;
using Snap.Hutao.Remastered.ViewModel.Setting;
using Snap.Hutao.Remastered.Web.Hoyolab;
using System.Data.Common;
using System.IO;
using System.Runtime.InteropServices;

namespace Snap.Hutao.Remastered.ViewModel.Guide;

[BindableCustomPropertyProvider]
[Service(ServiceLifetime.Singleton)]
public sealed partial class GuideViewModel : Abstraction.ViewModel
{
    private readonly IFileSystemPickerInteraction fileSystemPickerInteraction;
    private readonly IContentDialogFactory contentDialogFactory;
    private readonly IProgressFactory progressFactory;
    private readonly ITaskContext taskContext;
    private readonly IMessenger messenger;
    private readonly IShellLinkInterop shellLinkInterop;

    [GeneratedConstructor]
    public partial GuideViewModel(IServiceProvider serviceProvider);

    public static string AllCulturesWelcomeText
    {
        get => string.Join('+', CultureOptions.Cultures.Select(c => SH.GetString("GuideWindowTitle", c.Value)));
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StepIndex), nameof(VisibleState))]
    public partial uint State { get; set; }

    partial void PostConstruct(IServiceProvider serviceProvider)
    {
        State = GuideNavigation.NormalizeResourceStep((uint)UnsafeLocalSetting.Get(SettingKeys.GuideState, GuideState.Language), false);
        ApplyGuideState((GuideState)State);
    }

    partial void OnStateChanged(uint value)
    {
        uint normalized = GuideNavigation.NormalizeResourceStep(value, false);
        if (value != normalized)
        {
            State = normalized;
            return;
        }

        UnsafeLocalSetting.Set(SettingKeys.GuideState, (GuideState)value);
        ApplyGuideState((GuideState)value);
    }

    public int StepIndex => GuideNavigation.StepIndex(State);

    public uint VisibleState => GuideNavigation.VisibleState(State);

    private void ApplyGuideState(GuideState state)
    {
        switch (state)
        {
            case GuideState.Document:
                IsTermOfServiceAgreed = false;
                IsPrivacyPolicyAgreed = false;
                IsIssueReportAgreed = false;
                IsOpenSourceLicenseAgreed = false;
                IsDownStreamAgreed = false;
                (NextOrCompleteButtonText, IsNextOrCompleteButtonEnabled) = (SH.ViewModelGuideActionNext, false);
                break;
            case GuideState.Completion:
            case GuideState.Completed:
                (NextOrCompleteButtonText, IsNextOrCompleteButtonEnabled) = (SH.ViewModelGuideActionComplete, true);
                break;
            default:
                (NextOrCompleteButtonText, IsNextOrCompleteButtonEnabled) = (SH.ViewModelGuideActionNext, true);
                break;
        }
    }

    [ObservableProperty]
    public partial string NextOrCompleteButtonText { get; set; } = SH.ViewModelGuideActionNext;

    [ObservableProperty]
    public partial bool IsNextOrCompleteButtonEnabled { get; set; } = true;

    [ObservableProperty]
    public partial bool IsSetDataFolderEnabled { get; set; } = true;

    public partial CultureOptions CultureOptions { get; }

    public partial RuntimeOptions RuntimeOptions { get; }

    public partial AppOptions AppOptions { get; }

    // TODO: Replace with IObservableProperty
    public NameCultureInfoValue? SelectedCulture
    {
        get => field ??= Selection.Initialize(CultureOptions.Cultures, CultureOptions.CurrentCulture.Value);
        set
        {
            if (SetProperty(ref field, value) && value is not null)
            {
                if (!Equals(CultureOptions.CurrentCulture.Value, value.Value))
                {
                    CultureOptions.CurrentCulture.Value = value.Value;
                    AppInstance.Restart(string.Empty);
                }
            }
        }
    }

    // TODO: Replace with IObservableProperty
    public NameValue<Region>? SelectedRegion
    {
        get => field ??= Selection.Initialize(AppOptions.LazyRegions, AppOptions.Region.Value);
        set
        {
            if (SetProperty(ref field, value) && value is not null)
            {
                AppOptions.Region.Value = value.Value;
            }
        }
    }

    #region Agreement

    public bool IsTermOfServiceAgreed
    {
        get;
        set
        {
            if (SetProperty(ref field, value))
            {
                OnAgreementStateChanged();
            }
        }
    }

    public bool IsPrivacyPolicyAgreed
    {
        get;
        set
        {
            if (SetProperty(ref field, value))
            {
                OnAgreementStateChanged();
            }
        }
    }

    public bool IsIssueReportAgreed
    {
        get;
        set
        {
            if (SetProperty(ref field, value))
            {
                OnAgreementStateChanged();
            }
        }
    }

    public bool IsOpenSourceLicenseAgreed
    {
        get;
        set
        {
            if (SetProperty(ref field, value))
            {
                OnAgreementStateChanged();
            }
        }
    }

    public bool IsDownStreamAgreed
    {
        get;
        set
        {
            if (SetProperty(ref field, value))
            {
                OnAgreementStateChanged();
            }
        }
    }

    #endregion

    public bool AgreementUseGrid => CultureOptions.LocaleName.StartsWith("zh", StringComparison.OrdinalIgnoreCase);

    private void OnAgreementStateChanged()
    {
        GuideState current = (GuideState)State;
        if (current == GuideState.Document)
        {
            IsNextOrCompleteButtonEnabled = IsTermOfServiceAgreed
                && IsPrivacyPolicyAgreed
                && IsIssueReportAgreed
                && IsOpenSourceLicenseAgreed
                && IsDownStreamAgreed;
        }
    }

    [Command("NextOrCompleteCommand")]
    private void NextOrComplete()
    {
        SentrySdk.AddBreadcrumb(BreadcrumbFactory.CreateUI("Increase guide state", "GuideViewModel.Command"));

        if (!IsNextOrCompleteButtonEnabled)
        {
            return;
        }

        if (GuideNavigation.IsFinalStep(State))
        {
            StaticResource.FulfillAll();
            UnsafeLocalSetting.Set(SettingKeys.GuideState, GuideState.Completed);
            AppInstance.Restart(string.Empty);
            return;
        }

        State = GuideNavigation.NormalizeResourceStep(State + 1, false);
    }

    [Command("CreateGameLaunchShortcutCommand")]
    private void CreateGameLaunchShortcut()
    {
        SentrySdk.AddBreadcrumb(BreadcrumbFactory.CreateUI("Create game launch shortcut", "GuideViewModel.Command"));

        _ = shellLinkInterop.TryCreateGameLaunchShortcut()
            ? messenger.Send(InfoBarMessage.Success(SH.ViewModelSettingActionComplete))
            : messenger.Send(InfoBarMessage.Warning(SH.ViewModelSettingCreateDesktopShortcutFailed));
    }

    [Command("CreateDesktopShortcutCommand")]
    private void CreateDesktopShortcutForElevatedLaunchAsync()
    {
        SentrySdk.AddBreadcrumb(BreadcrumbFactory.CreateUI("Create desktop shortcut for elevated launch", "SettingViewModel.Command"));

        _ = shellLinkInterop.TryCreateDesktopShortcut()
            ? messenger.Send(InfoBarMessage.Success(SH.ViewModelSettingActionComplete))
            : messenger.Send(InfoBarMessage.Warning(SH.ViewModelSettingCreateDesktopShortcutFailed));
    }

    [Command("SetDataFolderCommand")]
    private async Task SetDataFolderAsync()
    {
        // prevent reentrancy
        if (!IsSetDataFolderEnabled)
        {
            return;
        }

        IsSetDataFolderEnabled = false;
        IsNextOrCompleteButtonEnabled = false;
        try
        {
            SentrySdk.AddBreadcrumb(BreadcrumbFactory.CreateUI("Set data folder path", "GuideViewModel.Command"));

            SettingStorageSetDataFolderOperation operation = new()
            {
                FileSystemPickerInteraction = fileSystemPickerInteraction,
                ContentDialogFactory = contentDialogFactory,
                ProgressFactory = progressFactory,
                Messenger = messenger,
            };

            if (await operation.TryExecuteAsync().ConfigureAwait(false))
            {
                // Restart and any UI-bound updates must run on the XAML thread.
                await taskContext.SwitchToMainThreadAsync();
                try
                {
                    AppInstance.Restart(string.Empty);
                }
                catch (COMException ex)
                {
                    messenger.Send(InfoBarMessage.Error(ex));
                }
            }
        }
        finally
        {
            // ConfigureAwait(false) can resume on a worker thread even on cancellation
            // or failure. x:Bind observes this property synchronously.
            await taskContext.SwitchToMainThreadAsync();
            IsSetDataFolderEnabled = true;
            IsNextOrCompleteButtonEnabled = true;
        }
    }

    [Command("ImportUserDatabaseCommand")]
    private async Task ImportUserDatabaseAsync()
    {
        if (!IsSetDataFolderEnabled)
        {
            return;
        }

        IsSetDataFolderEnabled = false;
        IsNextOrCompleteButtonEnabled = false;
        try
        {
            string destination = HutaoRuntime.DataDirectory;
            if (!fileSystemPickerInteraction.PickFolder().TryGetValue(out string? source))
            {
                return;
            }

            if (string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(source)),
                Path.TrimEndingDirectorySeparator(Path.GetFullPath(destination)), StringComparison.OrdinalIgnoreCase))
            {
                messenger.Send(InfoBarMessage.Warning(SH.ViewGuideImportUserDatabaseAlreadyActive));
                return;
            }

            if (!File.Exists(Path.Combine(source, DatabaseSchema.UserDatabaseFileName)))
            {
                messenger.Send(InfoBarMessage.Warning(SH.ViewGuideImportUserDatabaseMissing));
                return;
            }

            if (DatabaseSchema.HasUserDatabase(destination)
                && await contentDialogFactory.CreateForConfirmCancelAsync(
                    SH.ViewGuideImportUserDatabaseHeader,
                    SH.ViewGuideImportUserDatabaseReplaceConfirmation).ConfigureAwait(false) is not ContentDialogResult.Primary)
            {
                return;
            }

            ContentDialog dialog = await contentDialogFactory
                .CreateForIndeterminateProgressAsync(SH.ViewGuideImportUserDatabaseHeader)
                .ConfigureAwait(false);
            using (await contentDialogFactory.BlockAsync(dialog).ConfigureAwait(false))
            {
                await taskContext.SwitchToBackgroundAsync();
                DatabaseSchema.StageUserDatabaseImport(source, destination);
            }

            messenger.Send(InfoBarMessage.Success(SH.ViewGuideImportUserDatabaseSuccess));
            await taskContext.SwitchToMainThreadAsync();
            AppInstance.Restart(string.Empty);
        }
        catch (Exception ex) when (ex is DbException or IOException or InvalidDataException or UnauthorizedAccessException)
        {
            messenger.Send(InfoBarMessage.Error(SH.FormatViewGuideImportUserDatabaseFailed(ex.Message)));
        }
        catch (COMException ex)
        {
            messenger.Send(InfoBarMessage.Error(ex));
        }
        finally
        {
            await taskContext.SwitchToMainThreadAsync();
            IsSetDataFolderEnabled = true;
            IsNextOrCompleteButtonEnabled = true;
        }
    }

    protected override async ValueTask<bool> LoadOverrideAsync(CancellationToken token)
    {
        await taskContext.SwitchToMainThreadAsync();
        ApplyGuideState((GuideState)State);
        return true;
    }
}
