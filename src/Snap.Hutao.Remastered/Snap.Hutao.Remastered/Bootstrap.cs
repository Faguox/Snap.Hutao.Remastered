// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Microsoft.UI.Xaml;
using Snap.Hutao.Remastered.Core;
using Snap.Hutao.Remastered.Core.Diagnostics;
using Snap.Hutao.Remastered.Core.LifeCycle;
using Snap.Hutao.Remastered.Core.LifeCycle.InterProcess;
using Snap.Hutao.Remastered.Core.LifeCycle.Startup;
using Snap.Hutao.Remastered.Service.Job;
using RuntimeEnvironment = Snap.Hutao.Remastered.Core.RuntimeEnvironment;
using System.Runtime.CompilerServices;
using WinRT;

[assembly: DisableRuntimeMarshalling]

namespace Snap.Hutao.Remastered;

[SuppressMessage("", "SH001")]
public static partial class Bootstrap
{
    private static readonly ApplicationInitializationCallback AppInitializationCallback = InitializeApp;

    [STAThread]
    private static void Main(string[] args)
    {
        StartupDiagnostics.Write("Bootstrap entered");

        // The notification host is an unelevated helper started by Explorer. It serves toasts on
        // behalf of an elevated instance and forwards their activations back over the private
        // pipe; it must not touch the single-instance state or the XAML application.
        if (ToastNotificationHost.TryRun(args))
        {
            StartupDiagnostics.Write("Toast notification host returned");
            return;
        }

        // Initialize WinRT support before entering the XAML application.
        // This trimmed build intentionally does not initialize telemetry.
        ComWrappersSupport.InitializeComWrappers();
        StartupDiagnostics.Write("COM wrappers initialized");

        // Headless tile refresh requested by a scheduled task: no XAML, no single-instance
        // registration (the running instance keeps owning the key and refreshes on its own),
        // refresh and exit. Must run before the instance key is claimed.
        if (TileRefreshActivation.IsRequested(args))
        {
            TileRefreshActivation.RunHeadless(args);
            return;
        }

        using SingleInstanceCoordinator instance = SingleInstanceCoordinator.Acquire(args);
        StartupDiagnostics.Write($"Single-instance state: {instance.State}");

        if (instance.State is SingleInstanceState.Redirected)
        {
            // The secondary process must not run XAML startup or become another instance.
            return;
        }

        if (instance.State is SingleInstanceState.ExistingInstanceUnreachable)
        {
            // A single instance is demonstrably running but neither handoff channel could reach
            // it. Starting a second process would let two instances write the same database, so
            // report the situation instead.
            StartupPreconditions.ShowExistingInstanceUnreachable();
            return;
        }

        if (instance.IsOwner)
        {
            // Register before the XAML application exists. Redirections arriving while the
            // container is being constructed are buffered until OnLaunched installs the handler.
            StartupActivation.Attach();
            StartupDiagnostics.Write("Startup activation attached");
        }

        try
        {
            if (AdministratorRestart.ShouldRestart())
            {
                // Release ownership before the elevated child starts; the child takes the key
                // over. If it cannot be started (for example the UAC prompt is cancelled), keep
                // running here instead of exiting without any window.
                instance.ReleaseOwnership();

                if (AdministratorRestart.TryStart(args))
                {
                    Environment.Exit(0);
                    return;
                }

                if (!instance.TryReclaimOwnership(args))
                {
                    // Another launch claimed the released key while the elevation prompt was
                    // open. The activation has been handed to it, or it is unreachable.
                    if (instance.State is SingleInstanceState.ExistingInstanceUnreachable)
                    {
                        StartupPreconditions.ShowExistingInstanceUnreachable();
                    }
                    return;
                }

                if (instance.IsOwner)
                {
                    // The key was reclaimed after the restart failed; subscriptions made before
                    // the release must be restored if this process was not the owner initially.
                    StartupActivation.Attach();
                }
            }

            StartupPreconditions.ConfigureProcessEnvironment();
            StartupPreconditions.WarnIfWindowsVersionUnsupported();

            StartupDiagnostics.Write("Entering RunApplication");
            RunApplication();
        }
        finally
        {
            StartupActivation.Detach();

            if (Environment.IsPrivilegedProcess)
            {
                ToastNotificationHostClient.TryShutdown();
            }
        }
    }

    private static void RunApplication()
    {
        StartupDiagnostics.Write($"Preparing dependency container; log={StartupDiagnostics.LogFilePath ?? "<unavailable>"}");

        // By adding the using statement, we can dispose the injected services when closing
        using (ServiceProvider serviceProvider = DependencyInjection.Initialize(true))
        {
            StartupDiagnostics.Write("Dependency container initialized");
            Thread.CurrentThread.Name = "Snap Hutao Remastered Application Main Thread";

            // Register URL protocol for unpackaged mode
            RuntimeEnvironment.TryRegisterProtocol();
            StartupDiagnostics.Write("Protocol registration and XAML options prepared; starting Application");

            // Microsoft.UI.Xaml.Settings.XamlOptionalChanges.EnableChange(Microsoft.UI.Xaml.Settings.XamlChangeId.DefaultStyleOptimizations);
            Microsoft.UI.Xaml.Settings.XamlOptionalChanges.EnableChange(Microsoft.UI.Xaml.Settings.XamlChangeId.DeferContextFlyoutInit);
            Microsoft.UI.Xaml.Settings.XamlOptionalChanges.EnableChange(Microsoft.UI.Xaml.Settings.XamlChangeId.IconNoGridOptimization);
            // Microsoft.UI.Xaml.Settings.XamlOptionalChanges.EnableChange(Microsoft.UI.Xaml.Settings.XamlChangeId.OptimizeApplyStyles);

            // If you hit a COMException REGDB_E_CLASSNOTREG (0x80040154) during debugging
            // You can delete bin and obj folder and then rebuild.
            // In a Desktop app this runs a message pump publicly,
            // and does not return until the application shuts down.
            try
            {
                Application.Start(AppInitializationCallback);
            }
            finally
            {
                StartupDiagnostics.Write("Application.Start returned or threw; shutting down Quartz");
                // Also cover natural dispatcher shutdown and restart paths
                // which do not pass through App.Exit. Cancel before disposing
                // the root container, then join Quartz's bounded shutdown.
                XamlApplicationLifetime.Exiting = true;
                serviceProvider.GetRequiredService<IQuartzService>().ShutdownAsync().GetAwaiter().GetResult();
                XamlApplicationLifetime.Exited = true;
            }
        }
    }

    private static void InitializeApp(ApplicationInitializationCallbackParams param)
    {
        StartupDiagnostics.Write("Application initialization callback entered");
        IServiceProvider serviceProvider = Ioc.Default;

        _ = serviceProvider.GetRequiredService<ITaskContext>();
        StartupDiagnostics.Write("Task context resolved");
        _ = serviceProvider.GetRequiredService<App>();
        StartupDiagnostics.Write("App resolved and constructed");
    }
}
