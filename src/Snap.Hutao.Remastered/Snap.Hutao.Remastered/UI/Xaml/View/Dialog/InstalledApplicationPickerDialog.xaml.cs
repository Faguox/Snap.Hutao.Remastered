// Copyright (c) Millennium-Science-Technology-R-D-Inst. All rights reserved.
// Licensed under the MIT license.

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;
using Snap.Hutao.Remastered.Factory.ContentDialog;
using Snap.Hutao.Remastered.Service.Game.AdvancedStart;
using Snap.Hutao.Remastered.Service.Game.AdvancedStart.Model;
using System.Collections.Immutable;
using System.IO;
using Windows.Storage.Streams;

namespace Snap.Hutao.Remastered.UI.Xaml.View.Dialog;

public sealed partial class InstalledApplicationPickerDialog : ContentDialog
{
    private readonly IContentDialogFactory contentDialogFactory;
    private readonly IInstalledApplicationService installedApplicationService;
    private readonly ILogger<InstalledApplicationPickerDialog> logger;

    private ImmutableArray<InstalledApplicationPickerItem> allApplications = [];
    private CancellationTokenSource? loadingCts;
    private bool browseRequested;

    [GeneratedConstructor(InitializeComponent = true)]
    public partial InstalledApplicationPickerDialog(IServiceProvider serviceProvider);

    public async ValueTask<InstalledApplicationPickResult> GetResultAsync()
    {
        using CancellationTokenSource cts = new();
        loadingCts = cts;
        LoadingPanel.Visibility = Visibility.Visible;
        ContentPanel.Visibility = Visibility.Collapsed;
        IsPrimaryButtonEnabled = false;

        try
        {
            ValueContentDialogTask showTask = contentDialogFactory.EnqueueAndShowAsync(this);
            contentDialogFactory.TaskContext.BeginInvokeOnMainThread(() => _ = LoadApplicationsAsync(cts.Token));
            ContentDialogResult result = await showTask.ShowTask.ConfigureAwait(false);
            cts.Cancel();
            await contentDialogFactory.TaskContext.SwitchToMainThreadAsync();

            if (browseRequested)
            {
                return InstalledApplicationPickResult.Browse;
            }

            if (result is ContentDialogResult.Primary && ApplicationsList.SelectedItem is InstalledApplicationPickerItem selected)
            {
                return InstalledApplicationPickResult.FromApplication(selected.Application);
            }

            return InstalledApplicationPickResult.Cancel;
        }
        finally
        {
            cts.Cancel();
            if (ReferenceEquals(loadingCts, cts))
            {
                loadingCts = null;
            }
        }
    }

    private async Task LoadApplicationsAsync(CancellationToken token)
    {
        using CancellationTokenSource loadTimeoutCts = CancellationTokenSource.CreateLinkedTokenSource(token);
        loadTimeoutCts.CancelAfter(TimeSpan.FromSeconds(10));

        try
        {
            ImmutableArray<InstalledApplication> applications = await installedApplicationService
                .GetInstalledApplicationsAsync(loadTimeoutCts.Token)
                .AsTask()
                .WaitAsync(loadTimeoutCts.Token)
                .ConfigureAwait(false);
            await contentDialogFactory.TaskContext.SwitchToMainThreadAsync();
            token.ThrowIfCancellationRequested();

            ImmutableArray<InstalledApplicationPickerItem>.Builder items = ImmutableArray.CreateBuilder<InstalledApplicationPickerItem>(applications.Length);
            foreach (InstalledApplication application in applications)
            {
                items.Add(new(application, null));
            }

            allApplications = items.ToImmutable();
            LoadingPanel.Visibility = Visibility.Collapsed;
            ContentPanel.Visibility = Visibility.Visible;
            ApplyFilter(SearchBox.Text);
            IsPrimaryButtonEnabled = false;

            foreach (InstalledApplicationPickerItem item in allApplications)
            {
                token.ThrowIfCancellationRequested();
                byte[]? iconData = await installedApplicationService.TryLoadIconAsync(item.Application, token).ConfigureAwait(false);
                if (iconData is null || iconData.Length == 0)
                {
                    continue;
                }

                await contentDialogFactory.TaskContext.SwitchToMainThreadAsync();
                token.ThrowIfCancellationRequested();
                BitmapImage? icon = await DecodeIconAsync(iconData);
                await contentDialogFactory.TaskContext.SwitchToMainThreadAsync();
                token.ThrowIfCancellationRequested();
                item.Icon = icon;
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // The dialog was closed before loading completed.
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            logger.LogWarning(ex, "Failed to load installed applications");
            await contentDialogFactory.TaskContext.SwitchToMainThreadAsync();
            if (token.IsCancellationRequested)
            {
                return;
            }

            LoadingPanel.Visibility = Visibility.Collapsed;
            ContentPanel.Visibility = Visibility.Visible;
            allApplications = [];
            ApplyFilter(SearchBox.Text);
            EmptyText.Visibility = Visibility.Visible;
        }
    }

    private void OnSearchTextChanged(object sender, TextChangedEventArgs e)
    {
        ApplyFilter(SearchBox.Text);
    }

    private void OnBrowseClick(object sender, RoutedEventArgs e)
    {
        browseRequested = true;
        loadingCts?.Cancel();
        Hide();
    }

    private void OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        IsPrimaryButtonEnabled = ApplicationsList.SelectedItem is InstalledApplicationPickerItem;
    }

    private void ApplyFilter(string? query)
    {
        IEnumerable<InstalledApplicationPickerItem> filtered = allApplications;
        if (!string.IsNullOrWhiteSpace(query))
        {
            string keyword = query.Trim();
            filtered = filtered.Where(application =>
                application.Name.Contains(keyword, StringComparison.CurrentCultureIgnoreCase)
                || application.LaunchTarget.Contains(keyword, StringComparison.OrdinalIgnoreCase));
        }

        List<InstalledApplicationPickerItem> filteredApplications = filtered.ToList();
        ApplicationsList.ItemsSource = ItemsSourceHelper.Create(filteredApplications, filteredApplications.Count == 0);
        ApplicationsList.SelectedItem = null;
        EmptyText.Visibility = filteredApplications.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        IsPrimaryButtonEnabled = false;
    }

    private async Task<BitmapImage?> DecodeIconAsync(byte[]? iconData)
    {
        if (iconData is null || iconData.Length == 0)
        {
            return null;
        }

        try
        {
            using MemoryStream memoryStream = new(iconData, writable: false);
            using IRandomAccessStream randomAccessStream = memoryStream.AsRandomAccessStream();
            BitmapImage image = new()
            {
                DecodePixelWidth = 64,
                DecodePixelHeight = 64,
            };
            await image.SetSourceAsync(randomAccessStream);
            return image;
        }
        catch (Exception ex) when (ex is ArgumentException or System.Runtime.InteropServices.COMException or IOException)
        {
            logger.LogDebug(ex, "Failed to decode an installed application icon");
            return null;
        }
    }
}
