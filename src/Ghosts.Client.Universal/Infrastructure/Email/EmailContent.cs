// Copyright 2017 Carnegie Mellon University. All Rights Reserved. See LICENSE.md file for terms.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using FileHelpers;
using Ghosts.Domain.Code;
using Ghosts.Domain.Code.Helpers;
using NLog;

namespace Ghosts.Client.Universal.Infrastructure.Email;

public class EmailContentManager
{
    public Guid Id { private set; get; }
    public string Subject { private set; get; }
    public string Body { private set; get; }
    public ClientConfiguration Configuration { private set; get; }
    private static readonly Random _random = new();

    internal IList<EmailContent> Content { private set; get; }

    private static readonly Logger _log = LogManager.GetCurrentClassLogger();

    public static void Check()
    {
        var emailContentManager = new EmailContentManager();
        emailContentManager.LoadEmailFile();
        if (emailContentManager.Content.Count < 1)
        {
            const string msg = "Email content could not be loaded. Emails will not be sent";
            _log.Error(msg);
            Console.WriteLine(msg);
        }
        else
        {
            var msg = $"Email content loaded successfully with {emailContentManager.Content.Count} records found";
            _log.Info(msg);
            Console.WriteLine(msg);
        }
    }

    public EmailContentManager()
    {
        LoadEmailFile();

        var total = Content.Count;

        if (total <= 0) return;

        var o = Content[_random.Next(0, total)];
        Configuration = Program.Configuration;

        if (Guid.TryParse(o.Id, out var parsedGuid))
        {
            Id = parsedGuid;
        }
        else
        {
            Id = CreateGuidFromString(o.Id);
        }

        Subject = ReplaceTokens(o.Subject);
        Body = Parse(o.Body);
    }

    private static Guid CreateGuidFromString(string s)
    {
        var bytes = Encoding.UTF8.GetBytes(s);
        using var md5 = MD5.Create();
        var hash = md5.ComputeHash(bytes);
        return new Guid(hash);
    }

    public void LoadEmailFile()
    {
        try
        {
            var engine = new FileHelperEngine<EmailContent>();
            _log.Info($"Loading email content file: {ClientConfigurationResolver.EmailContent}");
            Content = engine.ReadFile(ClientConfigurationResolver.EmailContent).ToList();
        }
        catch (Exception e)
        {
            _log.Error($"email content file could not be loaded: {e}");
            Content = new List<EmailContent>();
        }
    }

    private string ReplaceTokens(string s)
    {
        var tokens = Configuration.EmailContent;
        foreach (var token in tokens)
        {
            var t = $"<{token.Key}/>";
            s = s.Replace(t, token.Value);
        }
        return s;
    }

    private string Parse(string x)
    {
        //foreach (var item in this.Configuration.EmailContent)
        //    x = x.ReplaceCaseInsensitive($"<{item.Key}/>", item.Value);

        var line = 0;
        var s = new StringBuilder();
        foreach (var word in x.Split(Convert.ToChar(" ")))
        {
            if (line > 0)
            {
                var splits = new string[] { "from:", "Original", "UNCLASSIFIED" };
                foreach (var split in splits)
                {
                    if (word.StartsWith(split, StringComparison.InvariantCultureIgnoreCase))
                    {
                        s.AppendLine(" ");
                        s.AppendLine(" ");
                    }
                }

                splits = new string[] { "subject:", "to:", "date:", "sent:", "timestamp:", "subject", "Timestamp:", "ID:" };
                foreach (var split in splits)
                {
                    if (word.StartsWith(split, StringComparison.InvariantCultureIgnoreCase))
                        s.AppendLine(" ");
                }
            }

            s.Append(word).Append(' ');
            line++;
        }

        var tokens = Configuration.EmailContent;
        foreach (var token in tokens)
        {
            var t = $"<{token.Key}/>";
            s.Replace(t, token.Value);
        }

        var o = s.ToString().Replace("\\n", Environment.NewLine).Trim(' ');
        o = o.RemoveFirstLines(3);

        if (o.StartsWith("Subject:", StringComparison.InvariantCultureIgnoreCase))
            o = o.Remove(0, 8).Trim();
        if (o.StartsWith("Subject", StringComparison.InvariantCultureIgnoreCase))
            o = o.Remove(0, 7).Trim();
        if (o.StartsWith("RE:", StringComparison.InvariantCultureIgnoreCase))
            o = o.Remove(0, 3).Trim();
        if (o.StartsWith("fw:", StringComparison.InvariantCultureIgnoreCase))
            o = o.Remove(0, 3).Trim();
        if (o.StartsWith("fwD:", StringComparison.InvariantCultureIgnoreCase))
            o = o.Remove(0, 4).Trim();
        return o.Trim();
    }
}

public class EmailReplyManager
{
    private static readonly Logger _log = LogManager.GetCurrentClassLogger();
    public string Reply { private set; get; }
    private static readonly Random _random = new();

    public Microsoft.Office.Interop.Outlook.MailItem CreateReply(Microsoft.Office.Interop.Outlook.MailItem original, string from)
    {
        var reply = original.Reply();
        try
        {
            // Redemption works on the saved item, without Outlook's security prompt.
            reply.Save();
            var quote = RedemptionLoader.new_SafeMailItem();
            quote.Item = reply;
            var footer = EmailConfiguration.GetFooter(from, Guid.NewGuid());
            var text = Reply + "\n\n" + (footer.Length > 0 ? footer + "\n\n" : "");
            // Insert above Outlook's native quote, keeping its format.
            if (reply.BodyFormat == Microsoft.Office.Interop.Outlook.OlBodyFormat.olFormatPlain)
                reply.Body = text.ReplaceLineEndings() + quote.Body;
            else
                reply.HTMLBody = InsertIntoHtmlBody(quote.HTMLBody, text);
            reply.Save();
            return reply;
        }
        catch
        {
            reply.Delete();
            throw;
        }
    }

    internal static string InsertIntoHtmlBody(string html, string text)
    {
        var paragraph = "<p class=MsoNormal>" + WebUtility.HtmlEncode(text.Trim()).ReplaceLineEndings("<br>") + "</p>";
        var body = Regex.Match(html, "<body[^>]*>", RegexOptions.IgnoreCase);
        return html.Insert(body.Success ? body.Index + body.Length : 0, paragraph);
    }

    public EmailReplyManager()
    {
        try
        {
            var engine = new FileHelperEngine<EmailReply>();

            //does file exist
            if (!File.Exists(ClientConfigurationResolver.EmailReply))
                throw new FileNotFoundException($"Email reply file not found at {ClientConfigurationResolver.EmailReply}");

            // To Read Use:
            var list = engine.ReadFile(ClientConfigurationResolver.EmailReply);
            var total = list.Length;

            var o = list[_random.Next(0, total)];
            Reply = o.Reply;
        }
        catch (Exception exc)
        {
            _log.Debug(exc);
            Reply = string.Empty;
        }
    }
}

[DelimitedRecord("|")]
internal class EmailContent
{
    [FieldQuoted]
    public string Id { get; set; }
    [FieldQuoted]
    public string Subject { get; set; }
    [FieldQuoted]
    public string Body { get; set; }
}

[DelimitedRecord("|")]
internal class EmailReply
{
    public string Reply { get; set; }
}
