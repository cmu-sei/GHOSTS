// Copyright 2017 Carnegie Mellon University. All Rights Reserved. See LICENSE.md file for terms.

using System;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using Ghosts.Client.Universal.Handlers;
using Ghosts.Domain.Messages.MesssagesForServer;
using NLog;

namespace Ghosts.Client.Universal.Health;

/// <summary>
/// Windows only. Reports SessionTakenOver when another user is active while the agent's own logon session is disconnected.
/// A reconnect to the agent's own session (new rdp-tcp#N name) is not reported: an orchestrator that starts the client over RDP does that on every start.
/// Reads `quser`, so it expects an English Windows display language.
/// </summary>
public static class SessionWatch
{
    private static readonly Logger _log = LogManager.GetCurrentClassLogger();

    public static void Start()
    {
        if (!OperatingSystem.IsWindows()) return;
        new Thread(Run) { IsBackground = true, Name = "SessionWatch" }.Start();
    }

    private static void Run()
    {
        while (true)
        {
            try
            {
                var problem = Check(Quser());
                if (problem != null)
                    BaseHandler.ReportError("Session", ErrorCode.SessionTakenOver, problem, Environment.UserName);
            }
            catch (Exception e)
            {
                _log.Debug(e);
            }
            Thread.Sleep(60000);
        }
        // ReSharper disable once FunctionNeverReturns
    }

    private static string Quser()
    {
        using var p = Process.Start(new ProcessStartInfo("quser") { RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true });
        var output = p!.StandardOutput.ReadToEnd();
        p.WaitForExit();
        return output;
    }

    /// <summary>
    /// Returns what is wrong with the agent's session (the row quser marks with '>'), or null when it is fine.
    /// </summary>
    internal static string Check(string quserOutput)
    {
        var rows = quserOutput.Split('\n', StringSplitOptions.RemoveEmptyEntries).Skip(1)
            .Select(l => (Own: l.StartsWith('>'), Fields: l.TrimStart('>').Split(' ', StringSplitOptions.RemoveEmptyEntries)))
            .Where(r => r.Fields.Length >= 3)
            // a disconnected session has no SESSIONNAME, so the ID comes right after the user name
            .Select(r => int.TryParse(r.Fields[1], out _)
                ? (r.Own, User: r.Fields[0], Session: "", State: r.Fields[2])
                : (r.Own, User: r.Fields[0], Session: r.Fields[1], State: r.Fields.Length > 3 ? r.Fields[3] : ""))
            .ToList();

        var own = rows.FirstOrDefault(r => r.Own);
        if (own.User == null) return null;

        if (own.State == "Active") return null;

        // An orchestrator may start the client over RDP and then close the connection, so a disconnected
        // session with nobody else signed in is the normal state; it is taken over only when another user is active.
        var others = rows.Where(r => !r.Own && r.State == "Active").Select(r => r.User).ToList();
        return others.Count > 0 ? $"Agent session is {own.State}, active user: {string.Join(", ", others)}" : null;
    }
}
