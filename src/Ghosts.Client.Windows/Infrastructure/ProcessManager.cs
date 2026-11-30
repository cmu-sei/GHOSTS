// Copyright 2017 Carnegie Mellon University. All Rights Reserved. See LICENSE.md file for terms.

using Ghosts.Domain;
using NLog;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Management;
using Ghosts.Domain.Code.Helpers;

namespace Ghosts.Client.Infrastructure;

public static class ProcessManager
{
    private static readonly Logger _log = LogManager.GetCurrentClassLogger();
    private static readonly Lazy<HashSet<int>> _ancestorPids = new(() => GetAncestorPids(GetThisProcessPid()));

    public static int GetThisProcessPid()
    {
        var currentProcess = Process.GetCurrentProcess();
        return currentProcess.Id;
    }

    public static void KillProcessAndChildrenByHandler(TimelineHandler handler)
    {
        //Outlook handlers keep one Outlook open across events and don't recover from it being killed mid-run
        if (handler.HandlerType is HandlerType.Outlook or HandlerType.Outlookv2) return;

        _log.Trace($"Killing: {handler.HandlerType}...");
        foreach (var processName in GetProcessNames(handler.HandlerType))
        {
            KillProcessAndChildrenByName(processName);
        }
    }

    /// <summary>
    /// The processes a handler runs, which cleanup closes
    /// </summary>
    public static string[] GetProcessNames(HandlerType handlerType) => handlerType switch
    {
        HandlerType.BrowserChrome => [ProcessNames.Chrome, ProcessNames.ChromeDriver],
        HandlerType.BrowserEdge => [ProcessNames.MSEdge, ProcessNames.MSEdgeDriver],
        HandlerType.BrowserFirefox => [ProcessNames.Firefox, ProcessNames.GeckoDriver],
        HandlerType.Word => [ProcessNames.Word],
        HandlerType.Excel => [ProcessNames.Excel],
        HandlerType.PowerPoint => [ProcessNames.PowerPoint],
        HandlerType.Outlook or HandlerType.Outlookv2 => [ProcessNames.Outlook],
        //Command/PowerShell wait on their process, so by-name cleanup would mostly hit processes ghosts didn't start
        _ => []
    };

    public static void KillProcessAndChildrenByName(string procName)
    {
        if (!Program.Configuration.ResourceControl.ManageProcesses) return;
        try
        {
            var processes = GetProcessesInSession(procName).ToList();
            processes.Sort((x1, x2) => x1.StartTime.CompareTo(x2.StartTime));

            var thisPid = GetThisProcessPid();

            foreach (var process in processes)
            {
                try
                {
                    if (process.Id == thisPid) //don't kill thyself
                        continue;

                    if (_ancestorPids.Value.Contains(process.Id)) //nor what ghosts runs under, SafeKill's taskkill /T would take ghosts with it
                        continue;

                    process.SafeKill();
                }
                catch (Exception e)
                {
                    _log.Trace($"Closing {procName} threw exception - {e}");
                }
            }
        }
        catch (Exception e)
        {
            _log.Trace($"Could not get processes by name? {procName} : {e}");
        }
    }

    public static void KillProcessAndChildrenByPid(int pid)
    {
        if (!Program.Configuration.ResourceControl.ManageProcesses) return;
        try
        {

            if (pid == 0) // Cannot close 'system idle process'.
                return;

            if (pid == GetThisProcessPid()) //don't kill thyself
                return;

            var searcher = new ManagementObjectSearcher($"Select * From Win32_Process Where ParentProcessID={pid}");
            var moc = searcher.Get();
            foreach (var mo in moc)
            {
                KillProcessAndChildrenByPid(Convert.ToInt32(mo["ProcessID"]));
            }
            try
            {
                var proc = Process.GetProcessById(pid);
                proc.SafeKill();
            }
            catch (Exception e)
            {
                _log.Trace(e);
            }
        }
        catch (Exception e)
        {
            _log.Trace(e);
        }
    }

    /// <summary>
    /// The processes pid started, such as the browser a driver launched, less the conhost Windows gives a console program
    /// </summary>
    public static IEnumerable<int> GetChildPids(int pid)
    {
        try
        {
            var searcher = new ManagementObjectSearcher($"Select ProcessId From Win32_Process Where ParentProcessId={pid} And Name <> 'conhost.exe'");
            return searcher.Get().Cast<ManagementObject>().Select(mo => Convert.ToInt32(mo["ProcessId"])).ToArray();
        }
        catch (Exception e)
        {
            _log.Trace(e);
            return [];
        }
    }

    private static HashSet<int> GetAncestorPids(int pid)
    {
        var ancestors = new HashSet<int>();
        try
        {
            while (true)
            {
                var searcher = new ManagementObjectSearcher($"Select ParentProcessId From Win32_Process Where ProcessId={pid}");
                var parent = searcher.Get().Cast<ManagementObject>().Select(mo => Convert.ToInt32(mo["ParentProcessId"])).FirstOrDefault();
                if (parent == 0 || !ancestors.Add(parent))
                    break;
                pid = parent;
            }
        }
        catch (Exception e)
        {
            _log.Trace(e);
        }
        return ancestors;
    }

    /// <summary>
    /// Processes in other sessions belong to services and other users, not to ghosts
    /// </summary>
    private static IEnumerable<Process> GetProcessesInSession(string processName)
    {
        var thisSession = Process.GetCurrentProcess().SessionId;
        return Process.GetProcessesByName(processName).Where(p => p.SessionId == thisSession);
    }

    public static IEnumerable<int> GetPids(string processName)
    {
        try
        {
            var processes = GetProcessesInSession(processName);

            return processes.Select(proc => proc.Id).ToArray();
        }
        catch (Exception e)
        {
            _log.Trace(e);
            return new List<int>();
        }
    }

    public static class ProcessNames
    {
        public static string Chrome => "chrome";
        public static string ChromeDriver => "chromedriver";

        public static string MSEdge => "msedge";
        public static string MSEdgeDriver => "msedgedriver";

        public static string Command => "cmd";
        public static string PowerShell => "powershell";

        public static string Firefox => "firefox";
        public static string GeckoDriver => "geckodriver";

        public static string Excel => "EXCEL";
        public static string Outlook => "OUTLOOK";
        public static string PowerPoint => "POWERPNT";
        public static string Word => "WINWORD";

        public static string WindowsFault => "werfault";
        public static string WindowsFaultSecure => "werfaultsecure";
    }
}