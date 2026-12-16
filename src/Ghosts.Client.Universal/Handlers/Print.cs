// Copyright 2017 Carnegie Mellon University. All Rights Reserved. See LICENSE.md file for terms.

using Ghosts.Domain;
using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using Ghosts.Domain.Code;
using Ghosts.Domain.Code.Helpers;

namespace Ghosts.Client.Universal.Handlers;

public class Print(Timeline entireTimeline, TimelineHandler timelineHandler, CancellationToken cancellationToken)
    : BaseHandler(entireTimeline, timelineHandler, cancellationToken)
{
    protected override Task RunOnce()
    {
        foreach (var timelineEvent in this.Handler.TimeLineEvents)
        {
            WorkingHours.Is(this.Handler);

            if (timelineEvent.DelayBeforeActual > 0)
            {
                if (Token.WaitHandle.WaitOne(timelineEvent.DelayBeforeActual)) Token.ThrowIfCancellationRequested();
            }

            _log.Trace($"Print Job: {timelineEvent.Command} with delay after of {timelineEvent.DelayAfterActual}");

            ProcessCommand(this.Handler, timelineEvent, timelineEvent.Command);

            if (timelineEvent.DelayAfterActual > 0)
            {
                if (Token.WaitHandle.WaitOne(timelineEvent.DelayAfterActual)) Token.ThrowIfCancellationRequested();
            }
        }

        return Task.CompletedTask;
    }

    // A verb such as print needs the Windows shell; .NET ignores it otherwise. There is no print verb elsewhere,
    // so off Windows the file is still started without the shell (which fails for a document) rather than opened.
    internal static ProcessStartInfo PrintStartInfo(string fileName) => new()
    {
        Verb = "print",
        UseShellExecute = OperatingSystem.IsWindows(),
        FileName = fileName,
        CreateNoWindow = true,
        WindowStyle = ProcessWindowStyle.Hidden
    };

    public void ProcessCommand(TimelineHandler handler, TimelineEvent timelineEvent, string command)
    {
        if (Token.WaitHandle.WaitOne(1000)) Token.ThrowIfCancellationRequested();

        try
        {
            foreach (var fileToPrint in timelineEvent.CommandArgs)
            {
                var process = new Process();
                process.StartInfo = PrintStartInfo(fileToPrint.ToString());
                var started = DateTime.UtcNow;
                // the shell can hand the file to a program that is already running, so no process is started
                int? processId = process.Start() ? process.Id : null;

                try
                {
                    process.WaitForInputIdle();
                    if (Token.WaitHandle.WaitOne(3000)) Token.ThrowIfCancellationRequested();
                    if (false == process.CloseMainWindow())
                    {
                        process.SafeKill();
                    }
                }
                catch (Exception e)
                {
                    if (e is ThreadAbortException || e is ThreadInterruptedException || e is OperationCanceledException)
                    {
                        throw;
                    }
                    // ignore
                }

                Report(new ReportItem { Handler = handler.HandlerType.ToString(), Command = command, Trackable = timelineEvent.TrackableId, StartedUtc = started, ProcessId = processId });
            }
        }
        catch (Exception e)
        {
            if (e is ThreadAbortException || e is ThreadInterruptedException || e is OperationCanceledException)
            {
                throw;
            }
            _log.Error(e);
        }
    }
}
