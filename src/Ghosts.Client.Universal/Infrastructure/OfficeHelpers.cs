// Copyright 2017 Carnegie Mellon University. All Rights Reserved. See LICENSE.md file for terms.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using Ghosts.Client.Infrastructure;
using Ghosts.Domain;
using Newtonsoft.Json;
using NLog;

namespace Ghosts.Client.Universal.Infrastructure;

internal static class OfficeHelpers
{
    private static readonly Logger _log = LogManager.GetCurrentClassLogger();

    internal static bool ShouldOpenExisting(TimelineHandler handler)
    {
        if (handler.HandlerArgs.TryGetValue("workingset", out var key))
        {
            try
            {
                dynamic obj = JsonConvert.DeserializeObject(JsonConvert.SerializeObject(key));
                if (obj != null)
                {
                    var max = Convert.ToInt32(obj.max);
                    var maxAgeInHours = Convert.ToInt32(obj["max-age-in-hours"]);
                    var currentDocCount = FileListing.GetFileCount(handler.HandlerType, maxAgeInHours);
                    if (currentDocCount > max)
                    {
                        return true;
                    }
                }
            }
            catch (Exception e)
            {
                _log.Error(e);
            }
        }

        return false;
    }

    /// <summary>
    /// Starts an Office application through COM. processId is the process it started, so Shutdown can end it;
    /// null when that is not clear (no new process, or more than one). Nothing is recorded when the start fails:
    /// a process that appeared meanwhile may be someone else's.
    /// </summary>
    internal static object Start(string progId, string processName, out int? processId)
    {
        var type = Type.GetTypeFromProgID(progId) ?? throw new DllNotFoundException($"{progId} is not registered: Office is not installed");
        var before = ProcessIds(processName);
        var application = Activator.CreateInstance(type);
        var started = ProcessIds(processName).Except(before).ToList();
        processId = started.Count == 1 ? started[0] : null;
        return application;
    }

    private static HashSet<int> ProcessIds(string processName)
    {
        var processes = Process.GetProcessesByName(processName);
        var ids = processes.Select(p => p.Id).ToHashSet();
        foreach (var p in processes) p.Dispose();
        return ids;
    }

    internal static readonly TimeSpan QuitTimeout = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Ends one Office automation run: quits the application and releases its COM references.
    /// Quit() alone left the Office process running while .NET still held the references, one
    /// EXCEL.EXE per run, until the workstation ran out of memory and GHOSTS died (162 EXCEL.EXE,
    /// 0x800705AF, on a Windows 10 client after one night). Called from a finally, so a failed
    /// run is cleaned up too; a second Quit on an already closed application is harmless.
    /// Quit() gets QuitTimeout: a save prompt from a failed run makes it wait for input. The process Start returned is
    /// killed if it is still running after that.
    /// </summary>
    internal static void Shutdown(object document, object application, int? processId = null)
    {
        if (application != null)
        {
            var quit = Task.Run(() => { ((dynamic)application).Quit(); });
            try
            {
                if (!quit.Wait(QuitTimeout)) _log.Trace($"Office Quit did not return within {QuitTimeout.TotalSeconds} seconds");
            }
            catch (Exception e) { _log.Trace($"Office Quit: {e.GetBaseException().Message}"); }
        }

        if (OperatingSystem.IsWindows())
        {
            foreach (var o in new[] { document, application })
            {
                if (o == null || !Marshal.IsComObject(o)) continue;
                try { Marshal.FinalReleaseComObject(o); }
                catch (Exception e) { _log.Trace($"Office COM release: {e.Message}"); }
            }
        }

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        GC.WaitForPendingFinalizers();

        if (processId == null) return;
        try
        {
            // an application busy with a modal dialog accepts Quit() and keeps running: 230 WINWORD.EXE in 35 minutes
            using var process = Process.GetProcessById(processId.Value);
            if (process.WaitForExit(5000)) return;
            process.Kill();
            _log.Trace($"Office process {processId} did not quit and was killed");
        }
        catch (ArgumentException)
        {
            // already exited
        }
        catch (Exception e)
        {
            _log.Trace($"Office kill: {e.Message}");
        }
    }
}
