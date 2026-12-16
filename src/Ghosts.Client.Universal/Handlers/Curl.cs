// Copyright 2017 Carnegie Mellon University. All Rights Reserved. See LICENSE.md file for terms.

using System;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Ghosts.Domain;
using Ghosts.Domain.Code;
using HtmlAgilityPack;

namespace Ghosts.Client.Universal.Handlers;

public class Curl(Timeline entireTimeline, TimelineHandler timelineHandler, CancellationToken cancellationToken)
    : BaseHandler(entireTimeline, timelineHandler, cancellationToken)
{
    private int _stickiness;
    private int _depthMin = 1;
    private int _depthMax = 10;
    private int _wait = 500;
    private string _currentHost;
    private string _currentUserAgent;

    protected override Task RunOnce()
    {
        if (this.Handler.HandlerArgs.TryGetValue("stickiness", out var v1))
        {
            int.TryParse(v1.ToString(), out _stickiness);
        }

        if (this.Handler.HandlerArgs.TryGetValue("stickiness-depth-min", out var v2))
        {
            int.TryParse(v2.ToString(), out _depthMin);
        }

        if (this.Handler.HandlerArgs.TryGetValue("stickiness-depth-max", out var v3))
        {
            int.TryParse(v3.ToString(), out _depthMax);
        }

        if (_depthMax < _depthMin) _depthMax = _depthMin; // Random.Next(min, max) throws when max < min

        _currentUserAgent = UserAgentManager.Get();

        _log.Trace($"Spawning Curl with stickiness {_stickiness}/{_depthMin}/{_depthMax}...");

        // run
        try
        {
            if (this.Handler.Loop)
            {
                while (true)
                {
                    Ex();
                }
            }

            Ex();
        }
        catch (Exception e)
        {
            if (e is ThreadAbortException || e is ThreadInterruptedException || e is OperationCanceledException)
            {
                throw;
            }
            _log.Error(e);
        }

        return Task.CompletedTask;
    }

    private void Ex()
    {
        foreach (var timelineEvent in this.Handler.TimeLineEvents)
        {
            WorkingHours.Is(this.Handler);

            if (timelineEvent.DelayBeforeActual > 0) {
                if (Token.WaitHandle.WaitOne(timelineEvent.DelayBeforeActual)) Token.ThrowIfCancellationRequested();
            }
            switch (timelineEvent.Command)
            {
                default:
                    ProcessCommand(timelineEvent.Command, timelineEvent.TrackableId);
                    DeepBrowse(timelineEvent.TrackableId);

                    foreach (var cmd in timelineEvent.CommandArgs.Where(cmd => !string.IsNullOrEmpty(cmd.ToString())))
                    {
                        ProcessCommand(cmd.ToString(), timelineEvent.TrackableId);
                        DeepBrowse(timelineEvent.TrackableId);
                    }

                    break;
            }

            if (timelineEvent.DelayAfterActual <= 0) continue;

            _wait = timelineEvent.DelayAfterActual;
            if (Token.WaitHandle.WaitOne(timelineEvent.DelayAfterActual)) Token.ThrowIfCancellationRequested();
        }
    }

    private void ProcessCommand(string command, string trackable, bool followedLink = false)
    {
        Result = ""; // DeepBrowse picks its next link from the page just fetched
        _currentHost = null; // a command that is not a bare URL (e.g. "-s http://x/") gives DeepBrowse no site
        try
        {
            var escapedArgs = command; //.Replace("\"", "\\\"");

            try
            {
                var uri = new Uri(escapedArgs);
                _currentHost = $"{uri.Scheme}://{uri.Authority}";
            }
            catch (Exception e)
            {
                if (e is ThreadAbortException || e is ThreadInterruptedException || e is OperationCanceledException)
                {
                    throw;
                }
                _log.Debug(e);
            }

            // a followed URL can hold "-A" (as "%41" unescapes to "A"), and it never sets a user agent itself
            if (followedLink || (!escapedArgs.Contains("--user-agent ") && !escapedArgs.Contains("-A")))
            {
                escapedArgs += $" -A \"{_currentUserAgent}\"";
            }

            // a link from a fetched page: its escaped URL is one argument, and [] {} in it are not curl globs
            if (followedLink) escapedArgs = $"--globoff {escapedArgs}";

            Console.WriteLine($"curl {escapedArgs}");

            var p = new Process
            {
                EnableRaisingEvents = false,
                StartInfo =
                {
                    FileName = "curl",
                    Arguments = escapedArgs,
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    CreateNoWindow = true
                }
            };
            var started = DateTime.UtcNow;
            p.Start();

            while (!p.StandardOutput.EndOfStream)
            {
                Result += p.StandardOutput.ReadToEnd();
            }

            Report(new ReportItem { Handler = HandlerType.Curl.ToString(), Command = escapedArgs, Trackable = trackable, Result = Result, StartedUtc = started, ProcessId = p.Id });
        }
        catch (Exception e)
        {
            if (e is ThreadAbortException || e is ThreadInterruptedException || e is OperationCanceledException)
            {
                throw;
            }
            _log.Debug(e);
        }
    }

    /// <summary>
    /// continued browse on this site...
    /// </summary>
    private void DeepBrowse(string trackable)
    {
        if (_stickiness <= 0 || _currentHost == null) return; // no URL fetched yet, so no site to stay on
        var random = new Random();
        if (random.Next(100) >= _stickiness) return;

        // some percentage of the time, we should stay on this site
        var loops = random.Next(_depthMin, _depthMax);
        for (var loopNumber = 0; loopNumber < loops; loopNumber++)
        {
            try
            {
                //get all links from results
                var doc = new HtmlAgilityPack.HtmlDocument();
                doc.LoadHtml(Result.ToLowerInvariant());

                var nodes = doc.DocumentNode.SelectNodes("//a");
                if (nodes == null || nodes.Count == 0)
                {
                    return;
                }

                var linkManager = new LinkManager(0);
                linkManager.SetCurrent(new Uri(_currentHost)); // Choose() compares each link with this site
                foreach (var node in nodes)
                {
                    if (!node.HasAttributes
                        || node.Attributes["href"] == null
                        || string.IsNullOrEmpty(node.Attributes["href"].Value)
                        || node.Attributes["href"].Value.StartsWith("//", StringComparison.CurrentCultureIgnoreCase))
                    {
                        //skip, these seem ugly
                    }
                    // http|s links
                    else if (node.Attributes["href"].Value
                             .StartsWith("http", StringComparison.CurrentCultureIgnoreCase))
                    {
                        linkManager.AddLink(new Uri(node.Attributes["href"].Value.ToLowerInvariant()), 1);
                    }
                    // relative links - prefix the scheme, host and port
                    else
                    {
                        linkManager.AddLink(new Uri($"{_currentHost}{node.Attributes["href"].Value.ToLowerInvariant()}"), 2);
                    }
                }

                var link = linkManager.Choose();
                if (link == null)
                {
                    return;
                }

                var href = link.Url.AbsoluteUri; // ToString() unescapes, so "%20-o%20file" would become curl arguments

                if (!string.IsNullOrEmpty(href))
                {
                    ProcessCommand(href, trackable, followedLink: true);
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

            if (_wait > 0)
            {
                if (Token.WaitHandle.WaitOne(_wait)) Token.ThrowIfCancellationRequested();
            }
        }
    }
}
