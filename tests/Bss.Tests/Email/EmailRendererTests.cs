using System.Text.RegularExpressions;
using Bss.Infrastructure.Email.Abstractions;
using Bss.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Bss.Tests.Email;

/// <summary>
/// G5-C2 item 3: the renderer and the shared layout. Values are encoded, a missing value throws, subjects can't carry
/// a name, every parent notification has an unsubscribe link and staff and account emails don't.
/// </summary>
[Collection(EmailCollection.Name)]
public partial class EmailRendererTests(EmailAppFactory factory)
{
    private const string Sentinel = "Zyxw";
    private const string Unsubscribe = EmailAppFactory.BaseUrl + "/unsubscribe#t=token-for-test";

    private IEmailRenderer Renderer => factory.Services.GetRequiredService<IEmailRenderer>();

    private static EmailModel ParentModel(string note) => new EmailModel
    {
        UnsubscribeUrl = Unsubscribe,
    }
        .Set("athletes", EmailBlocks.AndList(["Leo", "Mia"]))
        .Set("note", note)
        .Set("date", "13 Mar");

    [Fact]
    public void Script_in_a_value_stays_text()
    {
        var email = Renderer.Render(EmailTestTemplates.Parent, ParentModel("<script>alert('x')</script> & \"quotes\""));

        email.Html.ShouldNotContain("<script>");
        email.Html.ShouldContain("&lt;script&gt;alert(&#39;x&#39;)&lt;/script&gt; &amp; &quot;quotes&quot;");
        email.Text.ShouldContain("<script>alert('x')</script> & \"quotes\"");
    }

    [Fact]
    public void Blocks_encode_their_input()
    {
        var email = Renderer.Render(EmailTestTemplates.Parent, new EmailModel { UnsubscribeUrl = Unsubscribe }
            .Set("athletes", EmailBlocks.AndList(["<i>Leo</i>", "Mia & Ava"]))
            .Set("note", "n")
            .Set("date", "d"));

        email.Html.ShouldContain("<b>&lt;i&gt;Leo&lt;/i&gt;</b> and <b>Mia &amp; Ava</b>");
        email.Text.ShouldContain("<i>Leo</i> and Mia & Ava");
    }

    [Fact]
    public void A_missing_value_throws()
    {
        var model = new EmailModel { UnsubscribeUrl = Unsubscribe }.Set("athletes", "Leo").Set("date", "13 Mar");

        Should.Throw<EmailTemplateException>(() => Renderer.Render(EmailTestTemplates.Parent, model))
            .Message.ShouldContain("'note'");
    }

    [Fact]
    public void An_unknown_template_throws()
        => Should.Throw<EmailTemplateException>(() => Renderer.Render("no-such-template", new EmailModel()));

    [Theory]
    [InlineData("bad-child", "{{child}}")]
    [InlineData("bad-first-name", "{{firstName}}")]
    public void A_subject_with_a_key_that_is_not_listed_stops_the_start(string template, string key)
    {
        using var email = EmailServices.Build("Testing", new Dictionary<string, string?>(), services =>
            services.AddEmailTemplate(typeof(EmailRendererTests).Assembly, template, EmailCategory.CombineDay));

        Should.Throw<EmailTemplateException>(() => email.Get<IEmailRenderer>().Templates).Message.ShouldContain(key);
    }

    [Theory]
    [InlineData("bad-image", "<img")]
    [InlineData("bad-missing-text", "bad-missing-text.txt")]
    public void A_template_with_an_image_or_without_a_text_part_stops_the_start(string template, string why)
    {
        using var email = EmailServices.Build("Testing", new Dictionary<string, string?>(), services =>
            services.AddEmailTemplate(typeof(EmailRendererTests).Assembly, template, EmailCategory.Staff));

        Should.Throw<EmailTemplateException>(() => email.Get<IEmailRenderer>().Templates).Message.ShouldContain(why);
    }

    [Fact]
    public void Model_values_can_never_set_a_link_the_renderer_fills()
    {
        Should.Throw<ArgumentException>(() => new EmailModel().Set("unsubscribeUrl", "https://evil.example"));
        Should.Throw<ArgumentException>(() => new EmailModel().Set("baseUrl", "https://evil.example"));
        Should.Throw<ArgumentException>(() => new EmailModel().Set("settingsUrl", "https://evil.example"));
    }

    [Fact]
    public void A_parent_notification_without_an_unsubscribe_link_throws()
    {
        var model = ParentModel("n");
        model.UnsubscribeUrl = null;

        Should.Throw<EmailTemplateException>(() => Renderer.Render(EmailTestTemplates.Parent, model))
            .Message.ShouldContain("unsubscribe");
    }

    [Fact]
    public void Parent_notifications_have_Email_settings_and_Unsubscribe_for_their_category()
    {
        var combineDay = Renderer.Render(EmailTestTemplates.Parent, ParentModel("n"));
        combineDay.Html.ShouldContain($"href=\"{EmailAppFactory.BaseUrl}/family#notifications\"");
        combineDay.Html.ShouldContain(">Email settings</a>");
        combineDay.Html.ShouldContain($"href=\"{Unsubscribe}\"");
        combineDay.Html.ShouldContain("Unsubscribe from Combine Day emails");
        combineDay.Text.ShouldContain($"Unsubscribe from Combine Day emails: {Unsubscribe}");
        combineDay.Text.ShouldContain($"Email settings: {EmailAppFactory.BaseUrl}/family#notifications");

        var measureAgain = Renderer.Render("measure-again", new EmailModel { UnsubscribeUrl = Unsubscribe }
            .Set("athleteLines", EmailBlocks.Paragraph("Ava")));
        measureAgain.Html.ShouldContain("Unsubscribe from “time to measure again” emails");
    }

    [Fact]
    public void Staff_and_account_emails_have_no_unsubscribe_link()
    {
        var staff = Renderer.Render(EmailTestTemplates.Staff, new EmailModel().Set("athletes", "Leo").Set("zip", "12345").Set("count", "1"));
        var account = Renderer.Render("password-reset", new EmailModel().Set("resetUrl", EmailAppFactory.BaseUrl + "/forgot-password#uid=1&token=2"));

        foreach (var email in new[] { staff, account })
        {
            email.Html.ShouldNotContain("nsubscribe from");
            email.Html.ShouldNotContain("/unsubscribe");
            email.Text.ShouldNotContain("/unsubscribe");
        }

        staff.Html.ShouldContain("Staff email. Sent to the admin address only.");
        account.Html.ShouldContain("You get this email because someone asked to reset the password for this address.");
    }

    [Fact]
    public void A_subject_is_one_line_whatever_the_value()
    {
        var email = Renderer.Render(EmailTestTemplates.Staff, new EmailModel()
            .Set("athletes", "Leo").Set("zip", "12345\r\nBcc: someone@example.com").Set("count", "1\t2"));

        email.Subject.ShouldBe("Test staff email · ZIP 12345 Bcc: someone@example.com · 1 2 athletes");
    }

    /// <summary>
    /// Every registered template (the test ones and the drafts of all designed emails), rendered with the sentinel
    /// name in every model field except the three subject keys: the subject never shows it.
    /// </summary>
    [Fact]
    public void No_registered_subject_can_show_a_name()
    {
        Renderer.Templates.Count.ShouldBeGreaterThanOrEqualTo(EmailTestTemplates.Designed.Count + 3);

        foreach (var template in Renderer.Templates)
        {
            template.SubjectKeys.ShouldBeSubsetOf(EmailModel.SubjectKeys);

            var model = new EmailModel
            {
                UnsubscribeUrl = template.Category.IsParentNotification() ? Unsubscribe : null,
            };
            foreach (var key in template.BodyKeys.Concat(template.SubjectKeys).Distinct().Where(x => !EmailModel.ReservedKeys.Contains(x)))
            {
                model.Set(key, key switch
                {
                    "zip" => "12345",
                    "count" => "2",
                    "date" => "13 Mar",
                    _ => Sentinel,
                });
            }

            var email = Renderer.Render(template.Name, model);

            email.Subject.ShouldNotContain(Sentinel, Case.Insensitive, $"{template.Name}: {email.Subject}");
            if (template.BodyKeys.Except(EmailModel.ReservedKeys).Except(EmailModel.SubjectKeys).Any())
            {
                email.Html.ShouldContain(Sentinel, customMessage: template.Name);
            }
        }
    }

    [Fact]
    public void Emails_are_inline_styled_html_with_no_external_resource()
    {
        foreach (var template in Renderer.Templates)
        {
            var model = new EmailModel { UnsubscribeUrl = template.Category.IsParentNotification() ? Unsubscribe : null };
            foreach (var key in template.BodyKeys.Concat(template.SubjectKeys).Distinct().Where(x => !EmailModel.ReservedKeys.Contains(x)))
            {
                model.Set(key, key == "resetUrl" ? EmailAppFactory.BaseUrl + "/forgot-password#t=1" : "v");
            }

            var html = Renderer.Render(template.Name, model).Html;

            html.ShouldStartWith("<!DOCTYPE html>");
            foreach (var forbidden in new[] { "<img", "<link", "<style", "<script", "@import", "url(", " src=", " class=" })
            {
                html.ShouldNotContain(forbidden, Case.Insensitive, $"{template.Name}: {forbidden}");
            }

            foreach (Match href in Href().Matches(html))
            {
                href.Groups[1].Value.ShouldStartWith(EmailAppFactory.BaseUrl, customMessage: template.Name);
            }
        }
    }

    [GeneratedRegex("href=\"([^\"]*)\"")]
    private static partial Regex Href();
}
