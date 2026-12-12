using System;
using System.Collections.Generic;
using System.IO;
using Ghosts.Client.Universal.Infrastructure.Email;
using Ghosts.Domain.Code;
using Xunit;

namespace Ghosts.Client.Universal.Tests;

[Collection("Email footer configuration")]
public class EmailFooterTests
{
    [Fact]
    public void RandomBodyUsesFooterFileAndOmitsFooterWhenMissing()
    {
        var path = ApplicationDetails.ConfigurationFiles.EmailsFooter;
        var original = File.Exists(path) ? File.ReadAllBytes(path) : null;
        var property = typeof(EmailConfiguration).Assembly.GetType("Ghosts.Client.Universal.Program")!
            .GetProperty("Configuration", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!;
        var configuration = property.GetValue(null);
        try
        {
            property.SetValue(null, new ClientConfiguration { Email = new ClientConfiguration.EmailSettings(), EmailContent = new Dictionary<string, string>() });
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, "Regards {{from}} / {{id}} / {{now}}");
            var args = new List<object> { "eroberts@jarn.gov.au", "", "", "", "Subject", "random", "PlainText", "" };
            var email = new EmailConfiguration(args);
            Assert.Contains("Regards eroberts@jarn.gov.au / " + email.Id + " / ", email.Body);
            Assert.DoesNotContain("{{", email.Body);
            Assert.DoesNotContain("DoD Privacy Act", email.Body);
            File.WriteAllText(path, "Updated footer");
            Assert.EndsWith("Updated footer", new EmailConfiguration(args).Body);
            File.WriteAllText(path, "");
            var bodyWithoutFooter = new EmailConfiguration(args).Body;
            Assert.DoesNotContain("CONFIDENTIALITY NOTICE", bodyWithoutFooter ?? "");
            File.Delete(path);
            Assert.Equal(bodyWithoutFooter, new EmailConfiguration(args).Body);
            args[5] = "Explicit body";
            Assert.Equal("Explicit body", new EmailConfiguration(args).Body);
        }
        finally
        {
            property.SetValue(null, configuration);
            if (original == null) File.Delete(path);
            else File.WriteAllBytes(path, original);
        }
    }

    [Fact]
    public void FooterFillsUserTokensWithLoginNameOffWindows()
    {
        var path = ApplicationDetails.ConfigurationFiles.EmailsFooter;
        var original = File.Exists(path) ? File.ReadAllBytes(path) : null;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, "[{{email}}|{{samaccountname}}|{{firstname}}|{{lastname}}|{{name}}]");
            var getFooter = typeof(EmailConfiguration).GetMethod("GetFooter", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!;
            Assert.Equal($"[|{Environment.UserName}|||{Environment.UserName}]", getFooter.Invoke(null, ["a@b.c", Guid.NewGuid()]));
        }
        finally
        {
            if (original == null) File.Delete(path);
            else File.WriteAllBytes(path, original);
        }
    }

    [Fact]
    public void RecipientCountIncludesMax()
    {
        var property = typeof(EmailConfiguration).Assembly.GetType("Ghosts.Client.Universal.Program")!
            .GetProperty("Configuration", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!;
        var configuration = property.GetValue(null);
        try
        {
            property.SetValue(null, new ClientConfiguration
            {
                Email = new ClientConfiguration.EmailSettings { RecipientsToMin = 1, RecipientsToMax = 2 },
                EmailContent = new Dictionary<string, string>()
            });
            var args = new List<object> { "a@b.c", "random:x@b.c,y@b.c", "", "", "Subject", "Body", "PlainText", "" };
            var counts = new HashSet<int>();
            for (var i = 0; i < 200; i++)
                counts.Add(new EmailConfiguration(args).To.Count);
            Assert.Equal(new HashSet<int> { 1, 2 }, counts);
        }
        finally
        {
            property.SetValue(null, configuration);
        }
    }

    [Fact]
    public void ReplyTextGoesAboveTheQuoteInsideTheHtmlBody()
    {
        var html = "<html><head></head><BODY lang=EN-US><div>quote</div></body></html>";
        Assert.Equal("<html><head></head><BODY lang=EN-US><p class=MsoNormal>a &lt; b<br><br>bye</p><div>quote</div></body></html>",
            EmailReplyManager.InsertIntoHtmlBody(html, "a < b\n\nbye\n\n"));
        Assert.Equal("<p class=MsoNormal>hi</p>quote", EmailReplyManager.InsertIntoHtmlBody("quote", "hi"));
    }
}


[CollectionDefinition("Email footer configuration", DisableParallelization = true)]
public class EmailFooterCollection { }
