// Copyright 2017 Carnegie Mellon University. All Rights Reserved. See LICENSE.md file for terms.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Ghosts.Domain.Code;
using Ghosts.Domain.Code.Helpers;
using NLog;
// ReSharper disable InconsistentNaming

namespace Ghosts.Client.Universal.Infrastructure.Email;

/// <summary>
/// "CurrentUser|Other:string FromEmailAddress",
/// "Random|Other:string ToEmailAddress - comma separate multiples",
/// "Random|Other:string CcEmailAddress - comma separate multiples",
/// "Random|Other:string BccEmailAddress - comma separate multiples",
/// "Random|Other:string Subject",
/// "Random|Other:string Body",
/// "PlainText|RTF|HTML enum BodyType",
/// "string Attachments - comma separate multiples"
/// </summary>
public class EmailConfiguration
{
    public enum EmailBodyType
    {
        PlainText,
        RTF,
        HTML
    }

    private static readonly Logger _log = LogManager.GetCurrentClassLogger();

    public Guid Id { get; }
    /// <summary>
    /// email address sending from (ex: "me@somewhere.com") -- this account must exist in Outlook. Only one email address is allowed!
    /// </summary>
    public string From { get; }
    /// <summary>
    /// email address sending to. Can be multiple. In that case separate with commas (ex: "recipient@gmail.com", or "recipient1@mail.mil,recipient2@mail.mil")
    /// </summary>
    public List<string> To { get; }
    public List<string> Cc { get; }
    public List<string> Bcc { get; }
    public string Subject { get; }
    public string Body { get; }
    /// <summary>
    /// if not null, must be a list of absolute file paths to attach to the email
    /// </summary>
    public List<string> Attachments { get; }
    public EmailBodyType BodyType { get; }

    public EmailConfiguration(IList<object> args, List<string> domainEmailList = null)
    {
        var settings = Program.Configuration.Email;
        var emailConfigArray = args;
        if (emailConfigArray.Count != 8)
        {
            throw new Exception(
                $"Incorrect number of email config array items - got {emailConfigArray.Count}, expected 8");
        }

        Id = Guid.NewGuid();
        To = new List<string>();
        Cc = new List<string>();
        Bcc = new List<string>();
        Attachments = new List<string>();

        From = emailConfigArray[0].ToString();

        // just use the first account we find already registered in outlook
        //if (this.From.Equals("CurrentUser", StringComparison.CurrentCultureIgnoreCase))
        //{
        //    this.From = $"{Environment.UserName}@{System.Net.NetworkInformation.IPGlobalProperties.GetIPGlobalProperties().DomainName}";
        //}

        To = ParseEmail(emailConfigArray[1].ToString(), settings.RecipientsToMin, settings.RecipientsToMax, domainEmailList);
        Cc = ParseEmail(emailConfigArray[2].ToString(), settings.RecipientsCcMin, settings.RecipientsCcMax, domainEmailList);
        Bcc = ParseEmail(emailConfigArray[3].ToString(), settings.RecipientsBccMin, settings.RecipientsBccMax, domainEmailList);

        var emailContent = new EmailContentManager();

        Subject = emailConfigArray[4].ToString();

        if (Subject.Equals("random", StringComparison.InvariantCultureIgnoreCase))
        {
            Id = emailContent.Id;
            Subject = emailContent.Subject;
        }

        Body = emailConfigArray[5].ToString();
        if (Body.Equals("random", StringComparison.InvariantCultureIgnoreCase))
        {
            Id = emailContent.Id;
            Body = emailContent.Body;

            var footer = GetFooter(From, Id);
            if (footer.Length > 0)
                Body += "\n\n" + footer;
        }

        BodyType = EmailBodyType.PlainText;


        if (!string.IsNullOrEmpty(emailConfigArray[6].ToString()))
        {
            emailConfigArray[6] = emailConfigArray[6].ToString().Trim();
            if (emailConfigArray[6].ToString().Equals("HTML", StringComparison.InvariantCultureIgnoreCase))
                BodyType = EmailBodyType.HTML;
            else if (emailConfigArray[6].ToString().Equals("RTF", StringComparison.InvariantCultureIgnoreCase))
                BodyType = EmailBodyType.RTF;
        }

        if (!string.IsNullOrEmpty(emailConfigArray[7].ToString()))
        {
            var a = emailConfigArray[7].ToString().Split(Convert.ToChar(","));
            foreach (var o in a)
            {
                if (File.Exists(o))
                    Attachments.Add(o);
                else
                    _log.Debug($"Can't add attachment {o} - file was not found");
            }
        }
    }

    internal static string GetFooter(string from, Guid id)
    {
        if (!File.Exists(ApplicationDetails.ConfigurationFiles.EmailsFooter))
            return string.Empty;

        var user = _currentUser.Value;
        return File.ReadAllText(ApplicationDetails.ConfigurationFiles.EmailsFooter)
            .Replace("{{from}}", from.Equals("CurrentUser", StringComparison.OrdinalIgnoreCase) ? _currentUserName.Value : from)
            .Replace("{{now}}", DateTime.Now.ToString())
            .Replace("{{id}}", id.ToString())
            .Replace("{{email}}", user.Email)
            .Replace("{{samaccountname}}", user.SamAccountName)
            .Replace("{{firstname}}", user.FirstName)
            .Replace("{{lastname}}", user.LastName)
            .Replace("{{name}}", user.Name);
    }

    private record CurrentUser(string Email, string SamAccountName, string FirstName, string LastName, string Name);

    private static readonly Lazy<CurrentUser> _currentUser = new(GetCurrentUser);

    // The signed-in user's directory entry on Windows; elsewhere, or if the lookup fails, only the login name is known.
    private static CurrentUser GetCurrentUser()
    {
#if WINDOWS_BUILD
        try
        {
            using var user = System.DirectoryServices.AccountManagement.UserPrincipal.Current;
            return new CurrentUser(user.EmailAddress ?? "", user.SamAccountName ?? "", user.GivenName ?? "", user.Surname ?? "", user.Name ?? "");
        }
        catch (Exception e)
        {
            _log.Debug($"Can't read the current user principal: {e.Message}");
        }
#endif
        return new CurrentUser("", Environment.UserName, "", "", Environment.UserName);
    }

    private static readonly Lazy<string> _currentUserName = new(GetCurrentUserName);

    // The signed-in user's full name: AD display name on Windows, GECOS (SSSD) on Linux; else the login name.
    private static string GetCurrentUserName()
    {
        try
        {
            if (OperatingSystem.IsWindows())
            {
                var size = 256u;
                var name = new System.Text.StringBuilder((int)size);
                if (GetUserNameEx(NameDisplay, name, ref size) && name.Length > 0)
                    return name.ToString();
            }
            else
            {
                using var getent = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("getent", $"passwd {Environment.UserName}") { RedirectStandardOutput = true });
                var gecos = getent!.StandardOutput.ReadToEnd().Split(':').ElementAtOrDefault(4)?.Split(',')[0].Trim();
                getent.WaitForExit();
                if (!string.IsNullOrEmpty(gecos))
                    return gecos;
            }
        }
        catch (Exception e)
        {
            _log.Debug($"Can't read the current user's display name: {e.Message}");
        }
        return Environment.UserName;
    }

    private const int NameDisplay = 3;

    [System.Runtime.InteropServices.DllImport("secur32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern bool GetUserNameEx(int nameFormat, System.Text.StringBuilder name, ref uint size);

    public override string ToString()
    {
        return $"Sending email from: {From} to: {string.Join(",", To)} cc: {string.Join(",", Cc)} bcc: {string.Join(",", Bcc)}";
    }

    private static List<string> ParseEmail(string raw, int min, int max, List<string> domainEmailList = null)
    {
        var list = new List<string>();
        if (string.IsNullOrEmpty(raw)) return list;

        var rnd = new Random();
        var numberOfRecipients = rnd.Next(min, max + 1);

        if (numberOfRecipients < 1)
            return list;

        if (raw.StartsWith("random", StringComparison.InvariantCultureIgnoreCase))
        {
            var o = raw.Split(Convert.ToChar(":"));

            if (o.GetUpperBound(0) > 0) //supplied list
            {
                var l = o[1];
                var emails = l.Split(Convert.ToChar(","));

                for (var i = 0; i < numberOfRecipients; i++)
                    list.Add(emails.PickRandom());
            }
            else //build list
            {
                //add domain
                var emails = domainEmailList;

                if (emails == null)
                {
                    emails = EmailListManager.GetDomainList();
                }


                for (var i = 0; i < numberOfRecipients; i++)
                    list.Add(emails.PickRandom());

                //add outside
                var x = rnd.Next(Program.Configuration.Email.RecipientsOutsideMin, Program.Configuration.Email.RecipientsOutsideMax + 1);
                if (x < 1) return list;

                var outsideEmails = EmailListManager.GetOutsideList();
                for (var i = 0; i < x; i++)
                    list.Add(outsideEmails.PickRandom());
            }
        }
        else
        {
            var a = raw.Split(Convert.ToChar(","));
            list.AddRange(a.Where(IsValidEmail));
        }
        return list;
    }

    private static bool IsValidEmail(string email)
    {
        try
        {
            var address = new System.Net.Mail.MailAddress(email);
            return address.Address == email;
        }
        catch
        {
            return false;
        }
    }
}
