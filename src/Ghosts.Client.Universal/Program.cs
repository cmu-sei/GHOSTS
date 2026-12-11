// Copyright 2017 Carnegie Mellon University. All Rights Reserved. See LICENSE.md file for terms.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Drawing;
using System.Threading;
using System.Threading.Tasks;
using System.IO;
using System.Reflection;
using Ghosts.Client.Universal.Comms;
using Ghosts.Client.Universal.Comms.ClientSocket;
using Ghosts.Client.Universal.Infrastructure;
using Ghosts.Client.Universal.timelineManager;
using Ghosts.Client.Universal.TimelineManager;
using Ghosts.Domain.Code;
using Ghosts.Domain.Models;
using NLog;
using Quartz;

namespace Ghosts.Client.Universal;

internal static class Program
{
    internal static ClientConfiguration Configuration { get; set; }
    internal static ApplicationDetails.ConfigurationUrls ConfigurationUrls { get; set; }
    internal static bool IsDebug;
    internal static IScheduler Scheduler;
    internal static ConcurrentDictionary<Guid, TaskJob> RunningTasks { get; } = new();
    private static readonly Logger _log = LogManager.GetCurrentClassLogger();
    public static CheckId CheckId { get; set; }
    internal static BackgroundTaskQueue Queue;

    [System.Runtime.InteropServices.DllImport("kernel32.dll")]
    private static extern IntPtr GetStdHandle(int nStdHandle);

    [System.Runtime.InteropServices.DllImport("kernel32.dll")]
    private static extern bool GetConsoleMode(IntPtr hConsoleHandle, out uint lpMode);

    [System.Runtime.InteropServices.DllImport("kernel32.dll")]
    private static extern bool SetConsoleMode(IntPtr hConsoleHandle, uint dwMode);

    [System.Runtime.InteropServices.DllImport("kernel32.dll")]
    private static extern IntPtr GetConsoleWindow();

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    private const int SwHide = 0;
    private const int SwShow = 5;

    private static void ShowConsole(bool show)
    {
        if (OperatingSystem.IsWindows())
        {
            ShowWindow(GetConsoleWindow(), show ? SwShow : SwHide);
        }
    }

    internal static void DisableQuickEdit()
    {
        // QuickEdit selections block console logging threads until the selection is cleared.
        if (OperatingSystem.IsWindows() && GetConsoleMode(GetStdHandle(-10), out var mode))
        {
            const uint quickEdit = 0x0040, extendedFlags = 0x0080;
            SetConsoleMode(GetStdHandle(-10), (mode & ~quickEdit) | extendedFlags);
        }
    }

    private static Assembly ResolveAssembly(object sender, ResolveEventArgs args)
    {
        if (args.Name.StartsWith("office", StringComparison.OrdinalIgnoreCase))
        {
            // search for office.dll in the Global Assembly Cache.  Will be there if some version
            // of Office (2013/2016/2019) was installed
            // The typical file is C:\Windows\assembly\GAC_MSIL\office\15.0.0.0_71e9bce111e9429c\OFFICE.DLL
            // but do not hardcode the path
            foreach (var startPath in OfficeAssemblyPaths())
            {
                if (!Directory.Exists(startPath)) continue;

                // search this path
                string searchPattern = "OFFICE.DLL";
                try
                {
                    var files = Directory.EnumerateFiles(startPath, searchPattern, SearchOption.AllDirectories);
                    foreach (string file in files)
                    {
                        // return first one, there should only be one
                        return Assembly.LoadFrom(file);
                    }
                }
                catch (System.Exception)
                {
                    //ignore
                }
            }
        }
        return null;
    }

    private static IEnumerable<string> OfficeAssemblyPaths()
    {
        yield return "C:\\Windows\\assembly\\GAC_MSIL\\office";

        // Click-to-Run installs may keep their GAC assemblies only in the virtual file system under the Office root,
        // e.g. C:\Program Files\Microsoft Office\root\vfs\Windows\assembly\GAC_MSIL
        string[] programFiles =
        [
            Environment.GetEnvironmentVariable("ProgramW6432"), //64-bit Program Files, even from a 32-bit process
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86)
        ];
        foreach (var dir in programFiles.Where(p => !string.IsNullOrEmpty(p)).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            yield return Path.Combine(dir, "Microsoft Office", "root", "vfs", "Windows", "assembly", "GAC_MSIL", "office");
        }
    }

    private static async Task Main(string[] args)
    {
        AppDomain.CurrentDomain.AssemblyResolve += ResolveAssembly;

        ClientConfigurationLoader.UpdateConfigurationWithEnvVars();

        try
        {
            await Run(args);
        }
        catch (System.Exception e)
        {
            ShowConsole(true);
            Console.WriteLine($"Fatal exception in {ApplicationDetails.Name} {ApplicationDetails.Version}: {e}",
                Color.Red);
            _log.Fatal(e);
            Console.ReadLine();
        }
    }

    private static async Task Run(IEnumerable<string> args)
    {
        // parse program flags
        if (!CommandLineFlagManager.Parse(args))
        {
            return;
        }

        AppDomain.CurrentDomain.ProcessExit += CurrentDomain_ProcessExit;

        DisableQuickEdit();

        _log.Trace(
            $"Initiating {ApplicationDetails.Name} startup - Local: {DateTime.Now.TimeOfDay} UTC: {DateTime.UtcNow.TimeOfDay}");

        //load configuration
        try
        {
            Configuration = ClientConfigurationLoader.Config;
            ConfigurationUrls = new ApplicationDetails.ConfigurationUrls(Configuration.ApiRootUrl);
        }
        catch (Exception e)
        {
            var path = AppContext.BaseDirectory;
            var o =
                $"Exec path: {path} - configuration 404: {ApplicationDetails.ConfigurationFiles.Application} - exiting. Exception: {e}";
            _log.Fatal(o);
            Console.WriteLine(o, Color.Red);
            Console.ReadLine();
            return;
        }

        //show window if debugging or if --debug flag passed in
        if (!IsDebug)
        {
            ShowConsole(false);
        }

        Scheduler = await QuartzSchedulerBuilder.Create().BuildScheduler();
        await Scheduler.Start();

        if (Configuration.Sockets.IsEnabled)
        {
            _log.Trace("Sockets enabled. Connecting...");
            var c = new Connection(Configuration.Sockets);
            Queue = c.Queue;

            _ = Task.Run(() => c.Run());
        }

        CheckId = new CheckId();

        //close stray processes from a previous run, and a handler's processes when it sleeps through off hours
        StartupTasks.CleanupProcesses();
        WorkingHours.BeforeSleep = ProcessManager.KillProcessAndChildrenByHandler;

        //should we catch stray processes or check for job duplication?
        StartupTasks.SetStartup();

        ListenerManager.Run();

        //do we have client id? or is this first run?
        var id = CheckId.Id;
        _log.Trace($"CheckID: {id}");
        if (string.IsNullOrEmpty(id) && Configuration.Id?.IsEnabled == true)
        {
            _log.Error("No client ID was returned; continuing startup and retrying registration every 5 minutes.");
            _ = Task.Run(async () =>
            {
                while (string.IsNullOrEmpty(CheckId.Id))
                    await Task.Delay(TimeSpan.FromMinutes(5));
            });
        }

        //connect to command server for updates and sending logs
        Updates.Run();

        //local survey gathers information such as drives, accounts, logs, etc.
        if (Configuration.Survey?.IsEnabled == true)
        {
            _log.Trace("Survey enabled, initializing...");
            try
            {
                await Survey.SurveyManager.Run();
            }
            catch (Exception exc)
            {
                _log.Error(exc);
            }
        }
        else
        {
            _log.Trace("Survey disabled, continuing.");
        }

        if (Configuration.HealthIsEnabled)
        {
            _log.Trace("Health checks enabled, initializing...");
            var h = new Health.Check();
            h.Run();
        }
        else
        {
            _log.Trace("Health checks disabled, continuing.");
        }

        Health.SessionWatch.Start();

        if (Configuration.HandlersIsEnabled)
        {
            _log.Trace("Handlers enabled, initializing...");
            var o = new Orchestrator();
            o.Run();
        }
        else
        {
            _log.Trace("Handling disabled, continuing.");
        }

        TempFiles.StartTempFileWatcher();

        await Task.Delay(Timeout.Infinite, CancellationToken.None);
    }

    private static void CurrentDomain_ProcessExit(object sender, EventArgs e)
    {
        _log.Debug(
            $"Initiating {ApplicationDetails.Name} shutdown - Local: {DateTime.Now.TimeOfDay} UTC: {DateTime.UtcNow.TimeOfDay}");

        foreach (var job in RunningTasks.Values)
        {
            try
            {
                if (job.CancellationTokenSource is { Token.CanBeCanceled: true })
                    job.CancellationTokenSource.Cancel();
            }
            catch (Exception ex)
            {
                _log.Debug($"Error cancelling task: {ex.Message}");
            }
        }

        Infrastructure.StartupTasks.CleanupProcesses();
        Scheduler?.Shutdown().GetAwaiter().GetResult();
    }
}
