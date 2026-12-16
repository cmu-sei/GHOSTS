// Copyright 2017 Carnegie Mellon University. All Rights Reserved. See LICENSE.md file for terms.

using Ghosts.Client.Infrastructure;
using Ghosts.Domain;
using System;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Ghosts.Client.Universal.Infrastructure;
using Ghosts.Domain.Code;
using Ghosts.Domain.Code.Helpers;
using Ghosts.Domain.Messages.MesssagesForServer;
using Newtonsoft.Json;

namespace Ghosts.Client.Universal.Handlers;

public class Word(Timeline entireTimeline, TimelineHandler timelineHandler, CancellationToken cancellationToken)
    : BaseHandler(entireTimeline, timelineHandler, cancellationToken)
{
    internal static int JitteredDelayAfter(int delayAfter, int jitterFactor)
    {
        return Jitter.JitterFactorDelay(delayAfter, jitterFactor);
    }

    protected override Task RunOnce()
    {
        if (!OperatingSystem.IsWindows())
        {
            _log.Info("Word handler automation is not currently supported on this OS");
            return Task.CompletedTask;
        }

        _log.Info("Starting Word handler automation...");

        var handler = this.Handler;

        try
        {
            var jitterFactor = 0;
            var stayOpen = 0;
            if (handler.HandlerArgs.TryGetValue("stay-open", out var arg))
            {
                int.TryParse(arg.ToString(), out stayOpen);
            }

            if (handler.HandlerArgs.TryGetValue("delay-jitter", out var handlerArg))
            {
                jitterFactor = Jitter.JitterFactorParse(handlerArg.ToString());
            }

            foreach (var timelineEvent in handler.TimeLineEvents)
            {
                dynamic officeApplication = null;
                dynamic document = null;
                int? officeProcessId = null;
                var failed = false;
                try
                {
                    _log.Trace($"Word event - {timelineEvent}");
                    WorkingHours.Is(handler);


                    officeApplication = OfficeHelpers.Start("Word.Application", "WINWORD", out officeProcessId);
                    officeApplication.Visible = true;
                    if (timelineEvent.DelayBeforeActual > 0)
                    {
                        if (jitterFactor > 0)
                        {
                            _log.Trace(
                                $"DelayBefore, Sleeping with jitterfactor of {jitterFactor}% {timelineEvent.DelayBeforeActual}");
                            if (Token.WaitHandle.WaitOne(Jitter.JitterFactorDelay(timelineEvent.DelayBeforeActual, jitterFactor))) Token.ThrowIfCancellationRequested();
                        }
                        else
                        {
                            _log.Trace($"DelayBefore, Sleeping {timelineEvent.DelayBeforeActual}");
                            if (Token.WaitHandle.WaitOne(timelineEvent.DelayBeforeActual)) Token.ThrowIfCancellationRequested();
                        }
                    }

                    var started = DateTime.UtcNow;
                    if (OfficeHelpers.ShouldOpenExisting(handler))
                    {
                        document = officeApplication.Documents.Open(FileListing.GetRandomFile(handler.HandlerType),
                            ReadOnly: false);
                        _log.Trace($"{handler.HandlerType} opening existing file: {document.FullName}");
                    }

                    if (document == null)
                    {
                        document = officeApplication.Documents.Add();
                        _log.Trace($"{handler.HandlerType} adding new...");
                    }

                    try
                    {
                        // Minimize the main Word application window
                        officeApplication.WindowState = 2; // 2 = wdWindowStateMinimize

                        // Optionally minimize all document windows (usually unnecessary)
                        foreach (var doc in officeApplication.Documents)
                        {
                            foreach (var win in doc.Windows)
                            {
                                win.WindowState = 2;
                            }
                        }
                    }
                    catch (Exception e)
                    {
                        if (e is ThreadAbortException || e is ThreadInterruptedException || e is OperationCanceledException)
                        {
                            throw;
                        }
                        _log.Trace($"Could not minimize: {e}");
                    }


                    var writeSleep = Jitter.Basic(100);
                    if (jitterFactor > 0)
                    {
                        writeSleep = Jitter.JitterFactorDelay((stayOpen / 4), jitterFactor);
                    }

                    _log.Trace($"Write sleep, Sleeping {writeSleep}");
                    if (Token.WaitHandle.WaitOne(writeSleep)) Token.ThrowIfCancellationRequested();

                    // insert some text
                    var list = RandomText.GetDictionary.GetDictionaryList();
                    using (var rt = new RandomText(list))
                    {
                        rt.AddContentParagraphs(1, 50);
                        officeApplication.Selection.TypeText(rt.Content);
                    }

                    officeApplication.Selection.HomeKey(5, 1); //wdLine = 5 and wdExtend = 1
                    officeApplication.Selection.Font.Color = GetWdColor(StylingExtensions.GetRandomColor());
                    officeApplication.Selection.Font.Bold = 1;
                    officeApplication.Selection.Font.Size = 12;

                    var rand = RandomFilename.Generate();

                    var defaultSaveDirectory = timelineEvent.CommandArgs[0].ToString();
                    if (defaultSaveDirectory.Contains("%"))
                    {
                        defaultSaveDirectory = Environment.ExpandEnvironmentVariables(defaultSaveDirectory);
                    }

                    try
                    {
                        foreach (var key in timelineEvent.CommandArgs)
                        {
                            if (key.ToString().StartsWith("save-array:"))
                            {
                                var savePathString =
                                    key.ToString().Replace("save-array:", "").Replace("'", "\"");
                                savePathString =
                                    savePathString.Replace("\\",
                                        "/"); //can't seem to deserialize windows path \
                                var savePaths = JsonConvert.DeserializeObject<string[]>(savePathString);
                                defaultSaveDirectory =
                                    savePaths.PickRandom().Replace("/", "\\"); //put windows path back
                                if (defaultSaveDirectory.Contains("%"))
                                {
                                    defaultSaveDirectory =
                                        Environment.ExpandEnvironmentVariables(defaultSaveDirectory);
                                }

                                break;
                            }
                        }
                    }
                    catch (Exception e)
                    {
                        if (e is ThreadAbortException || e is ThreadInterruptedException || e is OperationCanceledException)
                        {
                            throw;
                        }
                        _log.Trace($"save-array exception: {e}");
                    }


                    defaultSaveDirectory = ApplicationDetails.GetPath(defaultSaveDirectory);

                    if (!Directory.Exists(defaultSaveDirectory))
                    {
                        Directory.CreateDirectory(defaultSaveDirectory);
                    }

                    var path = $"{defaultSaveDirectory}\\{rand}.docx";

                    //if directory does not exist, create!
                    _log.Trace($"Checking directory at {path}");
                    var f = new FileInfo(path).Directory;
                    if (f == null)
                    {
                        _log.Trace($"Directory does not exist, creating directory at {f.FullName}");
                        Directory.CreateDirectory(f.FullName);
                    }

                    try
                    {
                        if (File.Exists(path))
                        {
                            File.Delete(path);
                        }
                    }
                    catch (Exception e)
                    {
                        if (e is ThreadAbortException || e is ThreadInterruptedException || e is OperationCanceledException)
                        {
                            throw;
                        }
                        _log.Debug(e);
                    }

                    document.Saved = true;
                    if (string.IsNullOrEmpty(document.Path))
                    {
                        document.SaveAs(path);
                        FileListing.Add(path, handler.HandlerType, Token);
                        _log.Trace($"{handler.HandlerType} saving new file: {path}");
                    }
                    else
                    {
                        document.Save();
                        _log.Trace($"{handler.HandlerType} saving existing file: {document.FullName}");
                    }

                    Report(new ReportItem
                    {
                        Handler = handler.HandlerType.ToString(),
                        Command = timelineEvent.Command,
                        Arg = timelineEvent.CommandArgs[0].ToString(),
                        Trackable = timelineEvent.TrackableId,
                        StartedUtc = started
                    });


                    if (timelineEvent.CommandArgs.Contains("pdf"))
                    {
                        started = DateTime.UtcNow;
                        // Save document into PDF Format
                        object oMissing = System.Reflection.Missing.Value;
                        object outputFileName = timelineEvent.CommandArgs.Contains("pdf-vary-filenames")
                            ? $"{defaultSaveDirectory}\\{RandomFilename.Generate()}.pdf"
                            : path.Replace(".docx", ".pdf");

                        document.SaveAs(outputFileName, 17, oMissing, oMissing, //17 = wdFormatPDF
                            oMissing, oMissing, oMissing, oMissing,
                            oMissing, oMissing, oMissing, oMissing,
                            oMissing, oMissing, oMissing, oMissing);
                        // end save as pdf
                        Report(new ReportItem
                        {
                            Handler = handler.HandlerType.ToString(),
                            Command = timelineEvent.Command,
                            Arg = "pdf",
                            Trackable = timelineEvent.TrackableId,
                            StartedUtc = started
                        });
                        FileListing.Add(outputFileName.ToString(), handler.HandlerType, Token);
                    }

                    if (_random.Next(100) < 50)
                        document.Close();

                    if (timelineEvent.DelayAfterActual > 0 && jitterFactor < 1)
                    {
                        //sleep and leave the app open
                        _log.Trace($"Sleep after for {timelineEvent.DelayAfterActual}");
                        if (Token.WaitHandle.WaitOne(timelineEvent.DelayAfterActual.GetSafeSleepTime(writeSleep))) Token.ThrowIfCancellationRequested();
                    }
                }
                catch (ThreadAbortException e)
                {
                    _log.Error(e);
                    _log.Trace("Word closing abnormally...");
                }
                catch (Exception e)
                {
                    if (e is ThreadAbortException || e is ThreadInterruptedException || e is OperationCanceledException)
                    {
                        _log.Error(e);
                        _log.Trace("Word closing abnormally...");
                        throw;
                    }
                    _log.Error(e);
                _log.Trace("Word closing abnormally...");
                    failed = true;
                    ReportError(handler.HandlerType.ToString(), ErrorClassifier.FromException(e, ErrorCode.HandlerCrashed), e.Message);
                }
                finally
                {
                    OfficeHelpers.Shutdown(document, officeApplication, officeProcessId);
                    if (!failed && timelineEvent.DelayAfterActual > 0 && jitterFactor > 0)
                    {
                        //sleep and leave the app open
                        _log.Trace($"Sleep after for {timelineEvent.DelayAfterActual} with jitter");
                        // Thread.Sleep(timelineEvent.DelayAfterActual - writeSleep);
                        if (Token.WaitHandle.WaitOne(JitteredDelayAfter(timelineEvent.DelayAfterActual, jitterFactor))) Token.ThrowIfCancellationRequested();
                    }
                    else
                    {
                        if (Token.WaitHandle.WaitOne(failed ? FailureDelay : TimeSpan.FromSeconds(5))) Token.ThrowIfCancellationRequested();
                    }
                }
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
        finally
        {
            _log.Trace("Word closing normally...");
        }

        return Task.CompletedTask;
    }

    private int GetWdColor(Color color)
    {
        return (color.B << 16) | (color.G << 8) | color.R;
    }
}
