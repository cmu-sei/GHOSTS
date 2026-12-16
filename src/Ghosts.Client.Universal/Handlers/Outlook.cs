// Copyright 2017 Carnegie Mellon University. All Rights Reserved. See LICENSE.md file for terms.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Ghosts.Client.Universal.Infrastructure;
using Ghosts.Client.Universal.Infrastructure.Email;
using Ghosts.Domain;
using Ghosts.Domain.Code;
using Ghosts.Domain.Messages.MesssagesForServer;
using MailKit;
using MailKit.Net.Imap;
using MailKit.Net.Smtp;
using MailKit.Search;
using MailKit.Security;
using MimeKit;
using ReportItem = Ghosts.Domain.Code.ReportItem;

namespace Ghosts.Client.Universal.Handlers;

/// <summary>
/// Sends and reads email over SMTP/IMAP. Commands: reply, read, download, anything else sends.
/// download: ["subject contains", "from contains or empty", "attachment file name or *", "destination folder", optional "open"]
/// saves that attachment of the most recently received INBOX email that matches into the folder, without overwriting,
/// and with "open" starts it with its default program.
/// </summary>
public class Outlook(Timeline timeline, TimelineHandler handler, CancellationToken token)
    : BaseHandler(timeline, handler, token)
{
    protected override async Task RunOnce()
    {
        // Read SMTP/IMAP settings from HandlerArgs
        if (!Handler.HandlerArgs.TryGetValue("smtp-host", out var smtpHostObj) ||
            string.IsNullOrWhiteSpace(smtpHostObj?.ToString()))
        {
            ReportError(Handler.HandlerType.ToString(), ErrorCode.HandlerCrashed, "smtp-host is not set in the timeline's handlerArgs");
            if (Handler.Loop && Token.WaitHandle.WaitOne(FailureDelay)) Token.ThrowIfCancellationRequested(); // with Loop, do not retry at once: the setting will not appear by itself
            return;
        }

        var smtpHost = smtpHostObj.ToString();
        var smtpPort = 587;
        if (Handler.HandlerArgs.TryGetValue("smtp-port", out var smtpPortObj))
            int.TryParse(smtpPortObj.ToString(), out smtpPort);

        var smtpUseSsl = true;
        if (Handler.HandlerArgs.TryGetValue("smtp-use-ssl", out var smtpSslObj))
            bool.TryParse(smtpSslObj.ToString(), out smtpUseSsl);

        var imapHost = smtpHost;
        if (Handler.HandlerArgs.TryGetValue("imap-host", out var imapHostObj) &&
            !string.IsNullOrWhiteSpace(imapHostObj?.ToString()))
            imapHost = imapHostObj.ToString();

        var imapPort = 993;
        if (Handler.HandlerArgs.TryGetValue("imap-port", out var imapPortObj))
            int.TryParse(imapPortObj.ToString(), out imapPort);

        var imapUseSsl = true;
        if (Handler.HandlerArgs.TryGetValue("imap-use-ssl", out var imapSslObj))
            bool.TryParse(imapSslObj.ToString(), out imapUseSsl);

        var username = string.Empty;
        if (Handler.HandlerArgs.TryGetValue("username", out var usernameObj))
            username = usernameObj?.ToString() ?? string.Empty;

        var password = string.Empty;
        if (Handler.HandlerArgs.TryGetValue("password", out var passwordObj))
            password = passwordObj?.ToString() ?? string.Empty;

        var jitterFactor = 0;
        if (Handler.HandlerArgs.TryGetValue("delay-jitter", out var jitterObj))
            jitterFactor = Jitter.JitterFactorParse(jitterObj.ToString());

        foreach (var timelineEvent in Handler.TimeLineEvents)
        {
            Token.ThrowIfCancellationRequested();

            WorkingHours.Is(Handler);

            if (timelineEvent.DelayBeforeActual > 0)
                Thread.Sleep(timelineEvent.DelayBeforeActual);

            try
            {
                switch (timelineEvent.Command?.ToUpper())
                {
                    case "REPLY":
                        await HandleReply(smtpHost, smtpPort, smtpUseSsl, imapHost, imapPort, imapUseSsl, username, password, timelineEvent);
                        break;
                    case "READ":
                        await HandleRead(imapHost, imapPort, imapUseSsl, username, password, timelineEvent);
                        break;
                    case "DOWNLOAD":
                        await HandleDownload(imapHost, imapPort, imapUseSsl, username, password, timelineEvent);
                        break;
                    default:
                        await HandleSend(smtpHost, smtpPort, smtpUseSsl, username, password, timelineEvent);
                        break;
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception e)
            {
                _log.Error($"Outlook handler error during {timelineEvent.Command}: {e}");
                ReportError(Handler.HandlerType.ToString(), ErrorClassifier.FromException(e, ErrorCode.HandlerCrashed),
                    $"{timelineEvent.Command}: {e.Message}", ErrorTarget(timelineEvent.Command, smtpHost, imapHost));
            }

            if (timelineEvent.DelayAfterActual > 0)
                Thread.Sleep(Jitter.JitterFactorDelay(timelineEvent.DelayAfterActual, jitterFactor));
        }
    }

    /// <summary>The server a command talks to: IMAP for read, both for reply (it reads over IMAP, then sends over SMTP), SMTP otherwise.</summary>
    internal static string ErrorTarget(string command, string smtpHost, string imapHost) => command?.ToUpper() switch
    {
        "READ" => imapHost,
        "REPLY" when imapHost != smtpHost => $"{imapHost}, {smtpHost}",
        _ => smtpHost
    };

    private async Task HandleSend(string smtpHost, int smtpPort, bool smtpUseSsl,
        string username, string password, TimelineEvent timelineEvent)
    {
        var started = DateTime.UtcNow;
        var emailConfig = new EmailConfiguration(timelineEvent.CommandArgs);
        _log.Trace($"Outlook sending email: {emailConfig}");

        var message = BuildMimeMessage(emailConfig);

        using var smtp = new SmtpClient();
        await smtp.ConnectAsync(smtpHost, smtpPort,
            smtpUseSsl ? SecureSocketOptions.StartTls : SecureSocketOptions.None, Token);
        await smtp.AuthenticateAsync(username, password, Token);
        await smtp.SendAsync(message, Token);
        await smtp.DisconnectAsync(true, Token);

        _log.Trace($"Outlook email sent successfully to {string.Join(",", emailConfig.To)}");
        Report(new ReportItem
        {
            Handler = Handler.HandlerType.ToString(),
            Command = timelineEvent.Command,
            Arg = emailConfig.ToString(),
            Trackable = timelineEvent.TrackableId,
            StartedUtc = started
        });
    }

    private async Task HandleReply(string smtpHost, int smtpPort, bool smtpUseSsl,
        string imapHost, int imapPort, bool imapUseSsl,
        string username, string password, TimelineEvent timelineEvent)
    {
        var started = DateTime.UtcNow;
        using var imap = new ImapClient();
        await imap.ConnectAsync(imapHost, imapPort, imapUseSsl, Token);
        await imap.AuthenticateAsync(username, password, Token);

        var inbox = imap.Inbox;
        await inbox.OpenAsync(FolderAccess.ReadWrite, Token);

        var (subject, from) = MatchFilter(timelineEvent.Command, timelineEvent.CommandArgs);
        if (await PickUid(inbox, subject, from, Token) is not { } uid)
        {
            _log.Trace("Outlook REPLY: no unread messages found");
            await imap.DisconnectAsync(true, Token);
            return;
        }

        var original = await inbox.GetMessageAsync(uid, Token);

        // Compose reply
        var emailReply = new EmailReplyManager();
        var replyBody = new StringWriter();
        replyBody.WriteLine(emailReply.Reply);
        replyBody.WriteLine();
        replyBody.WriteLine();
        replyBody.WriteLine($"On {original.Date:f}, {original.From} wrote:");
        using (var reader = new StringReader(original.TextBody ?? string.Empty))
        {
            string line;
            while ((line = reader.ReadLine()) != null)
            {
                replyBody.Write("> ");
                replyBody.WriteLine(line);
            }
        }

        var sender = ReplySender(timelineEvent.CommandArgs, username);
        var reply = new MimeMessage();
        reply.From.Add(new MailboxAddress(sender, sender));
        if (original.ReplyTo.Count > 0)
            reply.To.AddRange(original.ReplyTo);
        else
            reply.To.AddRange(original.From);
        reply.Subject = $"RE: {original.Subject}";
        reply.InReplyTo = original.MessageId;
        reply.Body = new TextPart("plain") { Text = replyBody.ToString() };

        // Send reply via SMTP
        using var smtp = new SmtpClient();
        await smtp.ConnectAsync(smtpHost, smtpPort,
            smtpUseSsl ? SecureSocketOptions.StartTls : SecureSocketOptions.None, Token);
        await smtp.AuthenticateAsync(username, password, Token);
        await smtp.SendAsync(reply, Token);
        await smtp.DisconnectAsync(true, Token);

        // Mark original as read
        await inbox.AddFlagsAsync(uid, MessageFlags.Seen, true, Token);
        await imap.DisconnectAsync(true, Token);

        _log.Trace($"Outlook replied to message from {original.From}");
        Report(new ReportItem
        {
            Handler = Handler.HandlerType.ToString(),
            Command = timelineEvent.Command,
            Arg = $"Reply to {original.From} RE: {original.Subject}",
            Trackable = timelineEvent.TrackableId,
            StartedUtc = started
        });
    }

    private async Task HandleRead(string imapHost, int imapPort, bool imapUseSsl,
        string username, string password, TimelineEvent timelineEvent)
    {
        var started = DateTime.UtcNow;
        using var imap = new ImapClient();
        await imap.ConnectAsync(imapHost, imapPort, imapUseSsl, Token);
        await imap.AuthenticateAsync(username, password, Token);

        var inbox = imap.Inbox;
        await inbox.OpenAsync(FolderAccess.ReadWrite, Token);

        var (subject, from) = MatchFilter(timelineEvent.Command, timelineEvent.CommandArgs);
        if (await PickUid(inbox, subject, from, Token) is not { } uid)
        {
            _log.Trace("Outlook READ: no unread messages found");
            await imap.DisconnectAsync(true, Token);
            return;
        }

        var message = await inbox.GetMessageAsync(uid, Token);

        // Mark as read
        await inbox.AddFlagsAsync(uid, MessageFlags.Seen, true, Token);
        await imap.DisconnectAsync(true, Token);

        _log.Trace($"Outlook read message: {message.Subject} from {message.From}");
        Report(new ReportItem
        {
            Handler = Handler.HandlerType.ToString(),
            Command = timelineEvent.Command,
            Arg = $"Read: {message.Subject} from {message.From}",
            Trackable = timelineEvent.TrackableId,
            StartedUtc = started
        });
    }

    private async Task HandleDownload(string imapHost, int imapPort, bool imapUseSsl,
        string username, string password, TimelineEvent timelineEvent)
    {
        var started = DateTime.UtcNow;
        var args = timelineEvent.CommandArgs ?? [];
        string Arg(int i) => args.ElementAtOrDefault(i)?.ToString() ?? string.Empty;

        using var imap = new ImapClient();
        await imap.ConnectAsync(imapHost, imapPort, imapUseSsl, Token);
        await imap.AuthenticateAsync(username, password, Token);

        var inbox = imap.Inbox;
        await inbox.OpenAsync(FolderAccess.ReadWrite, Token);

        // Fetches every envelope in INBOX; a server-side SEARCH would scale better for large inboxes
        var summaries = await inbox.FetchAsync(0, -1, MessageSummaryItems.UniqueId | MessageSummaryItems.Envelope, Token);
        var uid = NewestMatch(summaries, Arg(0), Arg(1)).UniqueId;
        var message = await inbox.GetMessageAsync(uid, Token);
        var attachment = PickAttachment(message, Arg(2));

        var path = SavePath(Arg(3), attachment.ContentDisposition?.FileName ?? attachment.ContentType.Name);
        await SaveAttachment(attachment, path, Token);

        await inbox.AddFlagsAsync(uid, MessageFlags.Seen, true, Token);
        await imap.DisconnectAsync(true, Token);

        var open = string.Equals(Arg(4), "open", StringComparison.OrdinalIgnoreCase);
        if (open)
            Process.Start(OpenStartInfo(path))?.Dispose();

        _log.Trace($"Outlook downloaded {path} from {message.Subject}{(open ? " and opened it" : "")}");
        Report(new ReportItem
        {
            Handler = Handler.HandlerType.ToString(),
            Command = timelineEvent.Command,
            Arg = $"{message.Subject} -> {path}{(open ? " (opened)" : "")}",
            Trackable = timelineEvent.TrackableId,
            StartedUtc = started
        });
    }

    /// <summary>
    /// The email to read or reply to: the oldest unread one (null when none is unread) without a subject, otherwise the
    /// newest one, read or unread, whose subject (and sender, if given) contains the text.
    /// </summary>
    internal static async Task<UniqueId?> PickUid(IMailFolder inbox, string subject, string from, CancellationToken token)
    {
        if (string.IsNullOrEmpty(subject))
        {
            var uids = await inbox.SearchAsync(SearchQuery.NotSeen, token);
            return uids.Count > 0 ? uids[0] : null;
        }

        var summaries = await inbox.FetchAsync(0, -1, MessageSummaryItems.UniqueId | MessageSummaryItems.Envelope, token);
        return NewestMatch(summaries, subject, from).UniqueId;
    }

    /// <summary>The subject and sender to match: read's args 0 and 1, reply's args 8 and 9 (after its send args).</summary>
    internal static (string Subject, string From) MatchFilter(string command, List<object> commandArgs)
    {
        var first = string.Equals(command, "reply", StringComparison.OrdinalIgnoreCase) ? 8 : 0;
        string Arg(int i) => commandArgs?.ElementAtOrDefault(i)?.ToString() ?? string.Empty;
        return (Arg(first), Arg(first + 1));
    }

    internal static IMessageSummary NewestMatch(IEnumerable<IMessageSummary> messages, string subject, string from)
    {
        return messages
                   .Where(m => (m.Envelope?.Subject ?? string.Empty).Contains(subject, StringComparison.OrdinalIgnoreCase))
                   .Where(m => string.IsNullOrEmpty(from) ||
                               (m.Envelope?.From?.ToString() ?? string.Empty).Contains(from, StringComparison.OrdinalIgnoreCase))
                   .MaxBy(m => m.UniqueId.Id)
               ?? throw new FileNotFoundException(string.IsNullOrEmpty(from)
                   ? $"no email with subject '{subject}'"
                   : $"no email with subject '{subject}' from '{from}'");
    }

    internal static MimeEntity PickAttachment(MimeMessage message, string fileName)
    {
        return message.Attachments.FirstOrDefault(a => fileName == "*" ||
                   string.Equals(a.ContentDisposition?.FileName ?? a.ContentType.Name, fileName, StringComparison.OrdinalIgnoreCase))
               ?? throw new FileNotFoundException($"no attachment '{fileName}' in '{message.Subject}'");
    }

    /// <summary>Starts the file with the program the OS associates with its extension; an executable runs itself.</summary>
    internal static ProcessStartInfo OpenStartInfo(string path) => new(path) { UseShellExecute = true };

    internal static async Task SaveAttachment(MimeEntity attachment, string path, CancellationToken token)
    {
        var file = new FileStream(path, FileMode.CreateNew);
        try
        {
            await using (file)
            {
                if (attachment is MessagePart attached)
                    await attached.Message.WriteToAsync(file, token);
                else
                    await ((MimePart)attachment).Content.DecodeToAsync(file, token);
            }
        }
        catch
        {
            File.Delete(path);
            throw;
        }
    }

    /// <summary>
    /// The path to save an attachment to: the folder with %VAR% and $VAR expanded (created if missing), the attachment's
    /// own file name without any path from the email, and " (1)", " (2)"... added instead of overwriting.
    /// </summary>
    internal static string SavePath(string folder, string attachmentName)
    {
        folder = Regex.Replace(Environment.ExpandEnvironmentVariables(folder), @"\$(\w+)",
            m => Environment.GetEnvironmentVariable(m.Groups[1].Value) ?? m.Value);
        Directory.CreateDirectory(folder);

        var name = Regex.Replace(Path.GetFileName((attachmentName ?? string.Empty).Replace('\\', '/')), @"[\x00-\x1f:*?""<>|]", "_");
        if (name.Trim('.', ' ').Length == 0)
            name = "attachment";

        var path = Path.Combine(folder, name);
        for (var i = 1; File.Exists(path) || Directory.Exists(path); i++)
            path = Path.Combine(folder, $"{Path.GetFileNameWithoutExtension(name)} ({i}){Path.GetExtension(name)}");
        return path;
    }

    internal static string ReplySender(List<object> commandArgs, string username)
    {
        var sender = commandArgs?.FirstOrDefault()?.ToString();
        return MailboxAddress.TryParse(sender, out var address) && address.Address.Contains('@')
            ? address.Address
            : username;
    }

    private static MimeMessage BuildMimeMessage(EmailConfiguration emailConfig)
    {
        var message = new MimeMessage();

        message.From.Add(new MailboxAddress(emailConfig.From, emailConfig.From));

        foreach (var to in emailConfig.To)
            message.To.Add(new MailboxAddress(to, to));
        foreach (var cc in emailConfig.Cc)
            message.Cc.Add(new MailboxAddress(cc, cc));
        foreach (var bcc in emailConfig.Bcc)
            message.Bcc.Add(new MailboxAddress(bcc, bcc));

        message.Subject = emailConfig.Subject;

        // Build body
        var textPart = emailConfig.BodyType switch
        {
            EmailConfiguration.EmailBodyType.HTML => new TextPart("html") { Text = emailConfig.Body },
            EmailConfiguration.EmailBodyType.RTF => new TextPart("rtf") { Text = emailConfig.Body },
            _ => new TextPart("plain") { Text = emailConfig.Body }
        };

        if (emailConfig.Attachments.Count > 0)
        {
            var multipart = new Multipart("mixed");
            multipart.Add(textPart);

            foreach (var attachmentPath in emailConfig.Attachments)
            {
                var attachment = new MimePart()
                {
                    Content = new MimeContent(File.OpenRead(attachmentPath)),
                    ContentDisposition = new ContentDisposition(ContentDisposition.Attachment),
                    ContentTransferEncoding = ContentEncoding.Base64,
                    FileName = Path.GetFileName(attachmentPath)
                };
                multipart.Add(attachment);
            }

            message.Body = multipart;
        }
        else
        {
            message.Body = textPart;
        }

        return message;
    }
}
