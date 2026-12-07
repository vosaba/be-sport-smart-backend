using System.Net;
using System.Text;
using Bss.Infrastructure.Email.Abstractions;
using Bss.Tests.Infrastructure;

namespace Bss.Tests.Email;

/// <summary>
/// The designed emails (redesign p09 "Emails", p10 "Staff emails", p13 reset email) as drafts in the app's layout,
/// with the designs' made-up Parker family. Later chunks move each draft into the module that sends it. With
/// <c>BSS_EMAIL_PREVIEW_DIR</c> set, the rendered emails are written there for review (an index.html shows them all).
/// </summary>
public class EmailPreviewTests
{
    public const string PreviewDirectoryVariable = "BSS_EMAIL_PREVIEW_DIR";
    private const string Site = "https://besportsmart.com";
    private const string Unsubscribe = Site + "/unsubscribe#t=sample-token";
    private static readonly Guid MiaId = Guid.Parse("6f1c1f8e-3c55-4a8e-9a43-1f1b0f6d0a11");
    private static readonly Guid AvaId = Guid.Parse("0d0c6c8a-77a4-4f0e-bb0b-5d9a3f7f2b22");

    private const string WhatToBring = "trainers, sports clothes and a water bottle. (placeholder text)";

    private static EmailTicket Ticket(string athlete, string colour, string date = "13", string time = "10:30", string? previous = null)
        => new(
            athlete,
            $"Sat {date} Mar, {time}",
            "Northside Sports Lab",
            "12 Fieldhouse Lane, Lakemont",
            "Shuttle run · throw · kick",
            "Sat", date, "Mar", time,
            colour,
            previous == null ? "Admit one athlete" : "Admit one athlete · new date",
            previous);

    public static IReadOnlyDictionary<string, EmailModel> Samples() => new Dictionary<string, EmailModel>
    {
        ["combine-day-requested"] = new EmailModel { UnsubscribeUrl = Unsubscribe }
            .Set("athletes", EmailBlocks.AndList(["Leo", "Mia"]))
            .Set("zip", "12345")
            .Set("preferredDays", "Sat, Sun")
            .Set("phone", "+1 555 0100"),
        ["combine-day-confirmed"] = new EmailModel { UnsubscribeUrl = Unsubscribe }
            .Set("tickets", EmailBlocks.Join(EmailBlocks.Ticket(Ticket("Leo, 14", "blue")), EmailBlocks.Ticket(Ticket("Mia, 11", "red"))))
            .Set("whatToBring", WhatToBring),
        ["combine-day-reminder"] = new EmailModel { UnsubscribeUrl = Unsubscribe }
            .Set("when", "Sat 13 Mar, 10:30")
            .Set("placeName", "Northside Sports Lab")
            .Set("placeAddress", "12 Fieldhouse Lane, Lakemont")
            .Set("tickets", EmailBlocks.Join(EmailBlocks.Ticket(Ticket("Leo, 14", "blue")), EmailBlocks.Ticket(Ticket("Mia, 11", "red"))))
            .Set("whatToBring", WhatToBring),
        ["combine-day-moved"] = new EmailModel { UnsubscribeUrl = Unsubscribe }
            .Set("athletes", EmailBlocks.AndList(["Mia"], bold: false))
            .Set("tickets", EmailBlocks.Ticket(Ticket("Mia, 11", "red", "20", "11:15", previous: "Sat 13 Mar, 10:30"))),
        ["combine-day-cancelled"] = new EmailModel { UnsubscribeUrl = Unsubscribe }
            .Set("athletes", EmailBlocks.AndList(["Ava"], bold: false))
            .Set("reasonLine", "We can’t run Combine Day in your area yet. We’ll write when we can."),
        ["combine-day-results"] = new EmailModel { UnsubscribeUrl = Unsubscribe }
            .Set("athleteName", "Mia")
            .Set("athleteId", MiaId.ToString())
            .Set("measuredOn", "Sat 13 Mar")
            .Set("possessive", "her")
            .Set("results", EmailBlocks.Rows([
                new("Shuttle run", "11.8 sec"),
                new("Throw speed", "14.2 m/s"),
                new("Kick speed", "didn’t test"),
            ])),
        ["measure-again"] = new EmailModel { UnsubscribeUrl = Unsubscribe }
            .Set("athleteLines", EmailBlocks.Join(
                EmailBlocks.Paragraph(EmailBlocks.Join(
                    EmailBlocks.Text("It’s been a while since "),
                    EmailBlocks.Bold("Ava"),
                    EmailBlocks.Text("’s last height (5 Sep). Kids grow; the card should too."))),
                EmailBlocks.Button("Add Ava’s height", $"{Site}/scorecard?a={AvaId}"))),
        ["staff-combine-day-new"] = new EmailModel()
            .Set("zip", "12345")
            .Set("count", "2 athletes")
            .Set("rows", EmailBlocks.Rows([
                new("Parent", "dana.parker@bss-seed.test"),
                new("Phone", "+1 555 0100"),
                new("ZIP", "12345"),
                new("Preferred days", "Sat, Sun"),
                new("Athletes", "Leo, 14, boy · Mia, 11, girl"),
            ])),
        ["staff-combine-day-changed"] = new EmailModel()
            .Set("zip", "12345")
            .Set("headline", "A parent asked to move")
            .Set("detail", EmailBlocks.Join(
                EmailBlocks.Paragraph("New preferred days: Sun."),
                EmailBlocks.Paragraph("The ticket keeps its date until you move it."))),
        ["password-reset"] = new EmailModel()
            .Set("resetUrl", $"{Site}/forgot-password#uid=3b6a2c1e-5f0d-4c1a-9e7b-2a4d6f8b0c33&token=sample-token"),
    };

    [Fact]
    public async Task Every_designed_email_renders_in_the_layout()
    {
        using var email = EmailServices.Build(
            "Testing",
            new Dictionary<string, string?> { ["Frontend:BaseUrl"] = Site },
            EmailTestTemplates.RegisterDesigned);
        var renderer = email.Get<IEmailRenderer>();
        var samples = Samples();

        samples.Keys.ShouldBe(EmailTestTemplates.Designed.Keys, ignoreOrder: true);

        var rendered = new List<RenderedEmail>();
        foreach (var (name, model) in samples)
        {
            var result = renderer.Render(name, model);
            rendered.Add(result);

            foreach (var child in new[] { "Leo", "Mia", "Ava" })
            {
                result.Subject.ShouldNotContain(child);
            }

            var notification = EmailTestTemplates.Designed[name].IsParentNotification();
            result.Html.Contains("/unsubscribe#t=").ShouldBe(notification, name);
            result.Text.Contains("/unsubscribe#t=").ShouldBe(notification, name);
        }

        rendered.Single(x => x.Template == "staff-combine-day-new").Subject.ShouldBe("New Combine Day request · ZIP 12345 · 2 athletes");
        rendered.Single(x => x.Template == "combine-day-confirmed").Html.ShouldContain("Admit one athlete");
        rendered.Single(x => x.Template == "combine-day-moved").Html.ShouldContain("text-decoration:line-through");

        var folder = Environment.GetEnvironmentVariable(PreviewDirectoryVariable);
        if (!string.IsNullOrWhiteSpace(folder))
        {
            await WriteAsync(folder, rendered);
        }
    }

    private static async Task WriteAsync(string folder, IReadOnlyList<RenderedEmail> emails)
    {
        Directory.CreateDirectory(folder);
        var index = new StringBuilder("<!DOCTYPE html><html lang=\"en\"><head><meta charset=\"utf-8\"><title>G5-C2 email previews</title></head>")
            .Append("<body style=\"font-family:Arial,sans-serif;background:#eee;margin:24px;\"><h1>Email previews (G5-C2 layout, design drafts)</h1>");

        foreach (var email in emails)
        {
            await File.WriteAllTextAsync(Path.Combine(folder, email.Template + ".html"), email.Html);
            await File.WriteAllTextAsync(Path.Combine(folder, email.Template + ".txt"), $"Subject: {email.Subject}\n\n{email.Text}");
            index.Append($"<h2 style=\"margin:28px 0 6px;\">{WebUtility.HtmlEncode(email.Template)} ({email.Category})</h2>")
                .Append($"<p style=\"margin:0 0 8px;\">Subject: <b>{WebUtility.HtmlEncode(email.Subject)}</b></p>")
                .Append($"<iframe src=\"{email.Template}.html\" style=\"width:640px;height:760px;border:1px solid #999;background:#fff;\"></iframe>");
        }

        await File.WriteAllTextAsync(Path.Combine(folder, "index.html"), index.Append("</body></html>").ToString());
    }
}
