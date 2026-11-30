// Copyright 2017 Carnegie Mellon University. All Rights Reserved. See LICENSE.md file for terms.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Management;
using Ghosts.Domain;
using NLog;

namespace Ghosts.Client.Universal.Infrastructure;

public static class ProcessManager
{
    private static readonly Logger _log = LogManager.GetCurrentClassLogger();

    public static int GetThisProcessPid()
    {
        var currentProcess = Process.GetCurrentProcess();
        return currentProcess.Id;
    }

    /// <summary>
    /// On Windows, processes in other sessions belong to services and other users, not to ghosts
    /// </summary>
    private static IEnumerable<Process> GetProcessesInSession(string processName)
    {
        var processes = Process.GetProcessesByName(processName);
        if (!OperatingSystem.IsWindows()) return processes;

        var thisSession = Process.GetCurrentProcess().SessionId;
        return processes.Where(p => p.SessionId == thisSession);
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

    public static void KillProcessAndChildrenByName(string procName)
    {
        if (Program.Configuration?.ResourceControl?.ManageProcesses == false) return;

        try
        {
            var processes = GetProcessesInSession(procName).ToList();
            var thisPid = GetThisProcessPid();

            foreach (var process in processes)
            {
                try
                {
                    if (process.Id == thisPid)
                        continue;

                    process.Kill(true);
                }
                catch (Exception e)
                {
                    _log.Debug($"Closing {procName} threw exception - {e}");
                }
            }
        }
        catch (Exception e)
        {
            _log.Debug($"Could not get processes by name? {procName} : {e}");
        }
    }

    public static void KillProcessAndChildrenByPid(int pid)
    {
        if (Program.Configuration?.ResourceControl?.ManageProcesses == false) return;

        try
        {
            if (pid == 0)
                return;

            if (pid == GetThisProcessPid())
                return;

            var proc = Process.GetProcessById(pid);
            proc.Kill(true);
        }
        catch (Exception e)
        {
            _log.Debug($"Could not kill process by pid {pid} : {e}");
        }
    }

    /// <summary>
    /// Instances started with "dotnet {assemblyName}.dll", which run as "dotnet"
    /// </summary>
    public static IEnumerable<int> GetDotnetHostedPids(string assemblyName)
    {
        var dll = $"{assemblyName}.dll";
        return GetProcessesInSession("dotnet")
            .Where(p => GetCommandLine(p.Id) is { } commandLine
                        && commandLine.Contains(dll, StringComparison.OrdinalIgnoreCase)
                        && !commandLine.Contains("--handle")) //a one-shot --handle run isn't another agent
            .Select(p => p.Id)
            .ToArray();
    }

    private static string GetCommandLine(int pid)
    {
        try
        {
            if (OperatingSystem.IsLinux())
                return File.ReadAllText($"/proc/{pid}/cmdline").Replace('\0', ' ');

            if (OperatingSystem.IsWindows())
            {
                using var searcher = new ManagementObjectSearcher($"Select CommandLine From Win32_Process Where ProcessId={pid}");
                foreach (var mo in searcher.Get())
                    return mo["CommandLine"]?.ToString();
            }
        }
        catch (Exception e)
        {
            _log.Trace(e);
        }
        return null;
    }

    /// <summary>
    /// The processes pid started, such as the browser a driver launched, less the conhost Windows gives a console program
    /// </summary>
    public static IEnumerable<int> GetChildPids(int pid)
    {
        try
        {
            if (OperatingSystem.IsLinux()) //each thread lists the children it started
                return Directory.GetDirectories($"/proc/{pid}/task")
                    .SelectMany(task =>
                    {
                        try { return File.ReadAllText(Path.Combine(task, "children")).Split(' ', StringSplitOptions.RemoveEmptyEntries); }
                        catch (IOException) { return []; } //the thread exited after the listing
                    })
                    .Select(int.Parse)
                    .ToArray();

            if (OperatingSystem.IsWindows())
            {
                using var searcher = new ManagementObjectSearcher($"Select ProcessId From Win32_Process Where ParentProcessId={pid} And Name <> 'conhost.exe'");
                var pids = new List<int>();
                foreach (var mo in searcher.Get())
                    pids.Add(Convert.ToInt32(mo["ProcessId"]));
                return pids;
            }
        }
        catch (Exception e)
        {
            _log.Trace(e);
        }
        return [];
    }

    public static void KillProcessAndChildrenByHandler(TimelineHandler handler)
    {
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
        //Outlook/Outlookv2 send over MailKit and run no process; Command/PowerShell/Curl wait on their process,
        //so by-name cleanup would mostly hit processes ghosts didn't start
        _ => []
    };

    public static class ProcessNames
    {
        public static string Chrome => "chrome";
        public static string ChromeDriver => "chromedriver";
        public static string MSEdge => "msedge";
        public static string MSEdgeDriver => "msedgedriver";
        public static string Command => "cmd"; //the Command handler always runs cmd; bash comes from the Bash handler, never kill it by name
        public static string PowerShell => "powershell";
        public static string Firefox => "firefox";
        public static string GeckoDriver => "geckodriver";
        public static string Excel => "EXCEL";
        public static string PowerPoint => "POWERPNT";
        public static string Word => "WINWORD";
        public static string Curl => "curl";
    }
}
