// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Microsoft.UI;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Snap.Hutao.Remastered.Core;
using Snap.Hutao.Remastered.Core.LifeCycle;
using Snap.Hutao.Remastered.Core.Property;
using Snap.Hutao.Remastered.Core.Setting;
using Snap.Hutao.Remastered.Factory.ContentDialog;
using Snap.Hutao.Remastered.Service;
using Snap.Hutao.Remastered.UI.Content;
using Snap.Hutao.Remastered.UI.Windowing.Abstraction;
using Snap.Hutao.Remastered.UI.Xaml.Control.Theme;
using Snap.Hutao.Remastered.UI.Xaml.Media.Backdrop;
using Snap.Hutao.Remastered.Win32.UI.Shell;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Windows.Foundation;
using Windows.Graphics;
using Windows.UI;
using WinRT;
using AppWindowTitleBar = Microsoft.UI.Windowing.AppWindowTitleBar;

namespace Snap.Hutao.Remastered.UI.Windowing;

[SuppressMessage("", "CA1001")]
[SuppressMessage("", "SA1204")]
public sealed class XamlWindowController
{
    private readonly Type windowType;
    private readonly Window window;
    private readonly bool hasCustomSystemBackdrop;

    private readonly XamlWindowSubclass subclass;
    private readonly XamlWindowNonRude nonRude;
    private Task? detachContent;
    // Accepting a close request does not yet permit native island destruction.
    private bool closing;
    private bool readyToClose;

    [WinRT.DynamicWindowsRuntimeCast(typeof(global::Microsoft.UI.Xaml.Controls.TitleBar))]
    public XamlWindowController(Window window, IServiceProvider serviceProvider)
    {
        windowType = window.GetType();
        this.window = window;
        Debug.Assert(serviceProvider is IServiceScope);
        ServiceProvider = serviceProvider;

        // Apply the public XAML theme override before showing the window.
        AppOptions appOptions = serviceProvider.GetRequiredService<AppOptions>();
        ApplyElementTheme(appOptions.ElementTheme.Value);
        ElementThemeCallback = appOptions.ElementTheme.WithValueChangedCallback(static (value, controller) => controller.ApplyElementTheme(value), this);

        // Subclassing and NonRudeHWND are standard infrastructure.
        subclass = new(window);
        nonRude = new(window.GetWindowHandle());

        window.AppWindow.Title = SH.FormatAppNameAndVersion(HutaoRuntime.Version);
        window.AppWindow.SetIcon(InstalledLocation.GetAbsolutePath("Assets/Logo.ico"));

        // ExtendContentIntoTitleBar
        if (window is IXamlWindowExtendContentIntoTitleBar xamlWindow)
        {
            AppWindowTitleBar appTitleBar = window.AppWindow.TitleBar;
            appTitleBar.IconShowOptions = IconShowOptions.HideIconAndSystemMenu;
            appTitleBar.ExtendsContentIntoTitleBar = true;

            UpdateTitleButtonColor(default!, default!);
            xamlWindow.TitleBarCaptionAccess.ActualThemeChanged += UpdateTitleButtonColor;

            if (xamlWindow.TitleBarCaptionAccess is not TitleBar)
            {
                XamlWindowRegionRects.Update(window);
                xamlWindow.TitleBarCaptionAccess.SizeChanged += OnWindowSizeChanged;
            }
        }

        // Size stuff
        if (window is IXamlWindowHasInitSize xamlWindow2)
        {
            window.AppWindow.Resize(xamlWindow2.InitSize);
        }

        // window.AppWindow.EnablePlacementPersistence(guid, window is MainWindow, default, PlacementPersistenceBehaviorFlags.Default, windowName);
        RestoreWindowPlacement(window);

        window.Content.As<FrameworkElement>().Loading += OnWindowContentLoading;

        window.AppWindow.Show(true);
        window.AppWindow.MoveInZOrderAtTop();

        hasCustomSystemBackdrop = window.SystemBackdrop is not null;

        // SystemBackdrop
        UpdateSystemBackdrop(appOptions.BackdropType.Value);
        BackdropTypeCallback = appOptions.BackdropType.WithValueChangedCallback(static (value, controller) => controller.UpdateSystemBackdrop(value), this);

        subclass.Initialize();
        window.Closed += OnWindowClosed;
    }

    [Browsable(false)]
    [EditorBrowsable(EditorBrowsableState.Never)]
    public IServiceProvider ServiceProvider { get; }

    private IObservableProperty<BackdropType>? BackdropTypeCallback { get; }

    private IObservableProperty<ElementTheme>? ElementThemeCallback { get; }

    [WinRT.DynamicWindowsRuntimeCast(typeof(global::Microsoft.UI.Xaml.FrameworkElement))]
    public Task DetachContentAsync()
    {
        if (detachContent is not null) return detachContent;
        TaskCompletionSource detached = new(TaskCreationOptions.RunContinuationsAsynchronously);
        detachContent = detached.Task;
        if (window.Content is FrameworkElement root && root.IsLoaded)
        {
            root.Loading -= OnWindowContentLoading;
            RoutedEventHandler? unloaded = null;
            unloaded = (_, _) =>
            {
                root.Unloaded -= unloaded;
                // Parent Unloaded may precede descendant Unloaded. Drain the
                // entire event cascade before disposing scopes or native players.
                window.DispatcherQueue.TryEnqueue(() => detached.TrySetResult());
            };
            root.Unloaded += unloaded;
            window.Content = null;
        }
        else
        {
            window.Content = null;
            detached.TrySetResult();
        }

        window.SystemBackdrop = null;
        return detachContent;
    }

    private async Task CloseAfterDetachAsync()
    {
        await DetachContentAsync().ConfigureAwait(true);
        readyToClose = true;
        // Do not recursively close from inside the first native Closed callback.
        window.DispatcherQueue.TryEnqueue(window.Close);
    }

    public bool TrySetTaskbarProgress(TBPFLAG state, ulong value, ulong maximum)
    {
        try
        {
            subclass.SetTaskbarProgress(state, value, maximum);
            return true;
        }
        catch (Exception ex)
        {
            Debugger.Break();
            System.Diagnostics.Trace.WriteLine(ex);
            return false;
        }
    }

    private static string GetWindowPlacementKey(Window window)
    {
        return $"{SettingKeys.WindowPlacementPrefix}{TypeNameHelper.GetTypeDisplayName(window)}";
    }

    private static void RestoreWindowPlacement(Window window)
    {
        string key = GetWindowPlacementKey(window);
        Rect saved = LocalSetting.Get(key, new Rect(0, 0, 0, 0));

        if (window is IXamlWindowHasInitSize)
        {
            DisplayArea displayArea = GetCurrentDisplayArea(window);
            SizeInt32 currentSize = window.AppWindow.Size;
            int desiredWidth = saved.Width > 0 ? (int)Math.Round(saved.Width) : currentSize.Width;
            int desiredHeight = saved.Height > 0 ? (int)Math.Round(saved.Height) : currentSize.Height;

            RectInt32 outerBounds = displayArea.OuterBounds;
            RectInt32 workArea = displayArea.WorkArea;
            (int x, int y, int width, int height) = WindowPlacementHelper.CalculateCenteredBounds(
                outerBounds.X,
                outerBounds.Y,
                outerBounds.Width,
                outerBounds.Height,
                workArea.X,
                workArea.Y,
                workArea.Width,
                workArea.Height,
                desiredWidth,
                desiredHeight);

            window.AppWindow.MoveAndResize(new RectInt32(x, y, width, height));

            // Moving to a display with a different DPI or presenter min-size constraints can adjust the final window size;
            // re-center once against the actual rendered size so the geometric center stays exact.
            SizeInt32 actualSize = window.AppWindow.Size;
            if (actualSize.Width > 0 && actualSize.Height > 0 && (actualSize.Width != width || actualSize.Height != height))
            {
                DisplayArea actualDisplay = DisplayArea.GetFromWindowId(window.AppWindow.Id, DisplayAreaFallback.Primary);
                RectInt32 actualOuter = actualDisplay.OuterBounds;
                RectInt32 actualWork = actualDisplay.WorkArea;
                (int finalX, int finalY, _, _) = WindowPlacementHelper.CalculateCenteredBounds(
                    actualOuter.X,
                    actualOuter.Y,
                    actualOuter.Width,
                    actualOuter.Height,
                    actualWork.X,
                    actualWork.Y,
                    actualWork.Width,
                    actualWork.Height,
                    actualSize.Width,
                    actualSize.Height);
                window.AppWindow.Move(new PointInt32(finalX, finalY));
            }

            if (LocalSetting.Get($"{key}::Maximized", false) && window.AppWindow.Presenter is OverlappedPresenter startupPresenter)
            {
                startupPresenter.Maximize();
            }

            return;
        }

        if (saved.Width <= 0 || saved.Height <= 0)
        {
            return;
        }

        RectInt32 savedBounds = new((int)Math.Round(saved.X), (int)Math.Round(saved.Y), (int)Math.Round(saved.Width), (int)Math.Round(saved.Height));
        RectInt32 savedWorkArea = DisplayArea.GetFromRect(savedBounds, DisplayAreaFallback.Primary).WorkArea;
        int restoredWidth = Math.Clamp(savedBounds.Width, 320, savedWorkArea.Width);
        int restoredHeight = Math.Clamp(savedBounds.Height, 240, savedWorkArea.Height);
        int restoredX = Math.Clamp(savedBounds.X, savedWorkArea.X, savedWorkArea.X + savedWorkArea.Width - restoredWidth);
        int restoredY = Math.Clamp(savedBounds.Y, savedWorkArea.Y, savedWorkArea.Y + savedWorkArea.Height - restoredHeight);

        window.AppWindow.Move(new PointInt32(restoredX, restoredY));
        window.AppWindow.Resize(new SizeInt32(restoredWidth, restoredHeight));

        if (LocalSetting.Get($"{key}::Maximized", false) && window.AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.Maximize();
        }
    }

    private static unsafe DisplayArea GetCurrentDisplayArea(Window window)
    {
        NativePoint cursor = default;
        if (GetCursorPos(&cursor) != 0)
        {
            return DisplayArea.GetFromPoint(new PointInt32(cursor.X, cursor.Y), DisplayAreaFallback.Primary);
        }

        return DisplayArea.GetFromWindowId(window.AppWindow.Id, DisplayAreaFallback.Primary);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint
    {
        public int X;
        public int Y;
    }

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern unsafe int GetCursorPos(NativePoint* lpPoint);

    private static void SaveWindowPlacement(Window window)
    {
        string key = GetWindowPlacementKey(window);
        if (window.AppWindow.Presenter is OverlappedPresenter presenter)
        {
            if (presenter.State is OverlappedPresenterState.Minimized)
            {
                return;
            }

            bool isMaximized = presenter.State is OverlappedPresenterState.Maximized;
            LocalSetting.Set($"{key}::Maximized", isMaximized);
            if (isMaximized)
            {
                return;
            }
        }

        PointInt32 position = window.AppWindow.Position;
        SizeInt32 size = window.AppWindow.Size;
        if (size.Width > 0 && size.Height > 0)
        {
            LocalSetting.Set(key, new Rect(position.X, position.Y, size.Width, size.Height));
        }
    }

    private void OnWindowContentLoading(FrameworkElement element, object e)
    {
        element.Loading -= OnWindowContentLoading;
        element.XamlRoot.ContentIsland.AppData = new XamlContext
        {
            ServiceProvider = ServiceProvider,
        };
    }

    private void OnWindowClosed(object sender, WindowEventArgs args)
    {

        if (args.Handled)
        {
            return;
        }

        if (closing && !readyToClose)
        {
            // Repeated close requests must not bypass the pending unload phase.
            args.Handled = true;
            return;
        }

        if (!closing && window is IXamlWindowClosedHandler handler)
        {
            handler.OnWindowClosing(out bool cancel);
            if (cancel)
            {
                args.Handled = true;
                return;
            }
        }

        if (!closing && !XamlApplicationLifetime.Exiting)
        {
            IServiceProviderIsKeyedService isKeyedService = ServiceProvider.GetRequiredService<IServiceProviderIsKeyedService>();
            ICurrentXamlWindowReference currentXamlWindowReference = isKeyedService.IsKeyedService(typeof(ICurrentXamlWindowReference), windowType)
                ? ServiceProvider.GetRequiredKeyedService<ICurrentXamlWindowReference>(windowType)
                : ServiceProvider.GetRequiredService<ICurrentXamlWindowReference>();

            if (currentXamlWindowReference.Window == window)
            {
                // Only a CurrentWindow can show dialogs
                // Some users might try to close the window while a dialog is showing
                if (ServiceProvider.GetRequiredService<IContentDialogFactory>().IsDialogShowing)
                {
                    args.Handled = true;
                    return;
                }

                currentXamlWindowReference.Window = default!;
            }
        }

        if (!closing)
        {
            // Closed is cancelable. Keep the native island/dispatcher alive until
            // XAML descendants have detached their behaviors and async callbacks.
            closing = true;
            args.Handled = true;
            CloseAfterDetachAsync().SafeForget();
            return;
        }

        // Detach events
        window.Closed -= OnWindowClosed;
        if (window is IXamlWindowExtendContentIntoTitleBar xamlWindow)
        {
            xamlWindow.TitleBarCaptionAccess.ActualThemeChanged -= UpdateTitleButtonColor;
            xamlWindow.TitleBarCaptionAccess.SizeChanged -= OnWindowSizeChanged;
        }

        SaveWindowPlacement(window);

        // Dispose components
        subclass.Dispose();
        nonRude.Dispose();

        (window as IXamlWindowClosedHandler)?.OnWindowClosed();

        // Dispose the service scope
        Unsafe.As<IServiceScope>(ServiceProvider).Dispose();
        window.UninitializeController();
    }

    [WinRT.DynamicWindowsRuntimeCast(typeof(global::Microsoft.UI.Xaml.FrameworkElement))]
    private void ApplyElementTheme(ElementTheme theme)
    {
        if (closing || detachContent is not null)
        {
            return;
        }

        if (window.Content is FrameworkElement root)
        {
            root.RequestedTheme = theme;
        }
    }

    private bool UpdateSystemBackdrop(BackdropType backdropType)
    {
        if (closing || detachContent is not null) return false;
        if (hasCustomSystemBackdrop)
        {
            return true;
        }

        window.SystemBackdrop = backdropType switch
        {
            BackdropType.Transparent => new TransparentBackdrop(),
            BackdropType.MicaAlt => new MicaBackdrop { Kind = MicaKind.BaseAlt },
            BackdropType.Mica => new MicaBackdrop { Kind = MicaKind.Base },
            BackdropType.Acrylic => new DesktopAcrylicBackdrop(),
            _ => null,
        };

        return true;
    }

    private void UpdateTitleButtonColor(FrameworkElement discardElement, object e)
    {
        if (window is not IXamlWindowExtendContentIntoTitleBar xamlWindow)
        {
            return;
        }

        AppWindowTitleBar appTitleBar = window.AppWindow.TitleBar;

        appTitleBar.ButtonBackgroundColor = Colors.Transparent;
        appTitleBar.ButtonInactiveBackgroundColor = Colors.Transparent;

        bool isDarkMode = ThemeHelper.IsDarkMode(xamlWindow.TitleBarCaptionAccess.ActualTheme);

        Color systemBaseLowColor = SystemColors.BaseLowColor(isDarkMode);
        appTitleBar.ButtonHoverBackgroundColor = systemBaseLowColor;

        Color systemBaseMediumLowColor = SystemColors.BaseMediumLowColor(isDarkMode);
        appTitleBar.ButtonPressedBackgroundColor = systemBaseMediumLowColor;

        // The Foreground doesn't accept Alpha channel. So we translate it to gray.
        byte light = (byte)((systemBaseMediumLowColor.R + systemBaseMediumLowColor.G + systemBaseMediumLowColor.B) / 3);
        byte result = (byte)(systemBaseMediumLowColor.A / 255.0 * light);
        appTitleBar.ButtonInactiveForegroundColor = Color.FromArgb(0xFF, result, result, result);

        Color systemBaseHighColor = SystemColors.BaseHighColor(isDarkMode);
        appTitleBar.ButtonForegroundColor = systemBaseHighColor;
        appTitleBar.ButtonHoverForegroundColor = systemBaseHighColor;
        appTitleBar.ButtonPressedForegroundColor = systemBaseHighColor;
    }

    private void OnWindowSizeChanged(object sender, SizeChangedEventArgs e)
    {
        XamlWindowRegionRects.Update(window);
    }
}
