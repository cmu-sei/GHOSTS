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
                dynamic obj = JsonConvert.DeserializeObject(key.ToString() ?? string.Empty);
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
    /// null when that is not clear (no new process, or more than one).
    /// </summary>
    internal static object Start(string progId, string processName, out int? processId)
    {
        var type = Type.GetTypeFromProgID(progId) ?? throw new DllNotFoundException($"{progId} is not registered: Office is not installed");
        var before = ProcessIds(processName);
        try
        {
            return Activator.CreateInstance(type);
        }
        finally
        {
            // also when CreateInstance throws: it may have started Office before failing, and the caller's Shutdown must end it
            var started = ProcessIds(processName).Except(before).ToList();
            processId = started.Count == 1 ? started[0] : null;
        }
    }

    private static HashSet<int> ProcessIds(string processName)
    {
        var processes = Process.GetProcessesByName(processName);
        var ids = processes.Select(p => p.Id).ToHashSet();
        foreach (var p in processes) p.Dispose();
        return ids;
    }

    /// <summary>
    /// Ends one Office automation run: quits the application and releases its COM references.
    /// Quit() alone left the Office process running while .NET still held the references, one
    /// EXCEL.EXE per run, until the workstation ran out of memory and GHOSTS died (162 EXCEL.EXE,
    /// 0x800705AF, on a Windows 10 client after one night). Called from a finally, so a failed
    /// run is cleaned up too; a second Quit on an already closed application is harmless.
    /// The process Start returned is killed if it is still running after Quit.
    /// </summary>
    internal static void Shutdown(object document, object application, int? processId = null)
    {
        if (application != null)
        {
            try { ((dynamic)application).Quit(); }
            catch (Exception e) { _log.Trace($"Office Quit: {e.Message}"); }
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
