using Bss.Infrastructure.Email.Abstractions;
using Bss.Notifications.Abstractions;
using Bss.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Bss.Tests.Email;

/// <summary>Unsubscribe tokens (made here for the email footer; G5-C3's UnsubscribeEmail reads them).</summary>
[Collection(EmailCollection.Name)]
public class UnsubscribeLinksTests(EmailAppFactory factory)
{
    private IUnsubscribeLinks Links => factory.Services.GetRequiredService<IUnsubscribeLinks>();

    [Theory]
    [InlineData(EmailCategory.CombineDay)]
    [InlineData(EmailCategory.MeasureAgain)]
    public void A_token_reads_back_as_its_parent_and_category(EmailCategory category)
    {
        var parent = Guid.NewGuid();

        Links.TryReadToken(Links.CreateToken(parent, category), out var who, out var what).ShouldBeTrue();

        who.ShouldBe(parent);
        what.ShouldBe(category);
    }

    [Fact]
    public void The_link_points_at_the_frontend_with_the_token_in_the_fragment()
    {
        var url = Links.CreateUrl(Guid.NewGuid(), EmailCategory.CombineDay);

        url.ShouldStartWith(EmailAppFactory.BaseUrl + "/unsubscribe#t=");
        new Uri(url).Query.ShouldBeEmpty();
    }

    [Fact]
    public void A_tampered_expired_or_empty_token_is_refused()
    {
        var token = Links.CreateToken(Guid.NewGuid(), EmailCategory.CombineDay);
        var tampered = token[..^3] + (token[^3] == 'A' ? "B" : "A") + token[^2..];
        var expired = Links.CreateToken(Guid.NewGuid(), EmailCategory.CombineDay, DateTimeOffset.UtcNow.AddMinutes(-1));

        Links.TryReadToken(tampered, out _, out _).ShouldBeFalse();
        Links.TryReadToken(expired, out _, out _).ShouldBeFalse();
        Links.TryReadToken("", out _, out _).ShouldBeFalse();
        Links.TryReadToken("not-a-token", out _, out _).ShouldBeFalse();
    }

    [Theory]
    [InlineData(EmailCategory.Staff)]
    [InlineData(EmailCategory.Account)]
    public void Staff_and_account_emails_have_no_unsubscribe_token(EmailCategory category)
        => Should.Throw<ArgumentException>(() => Links.CreateToken(Guid.NewGuid(), category));
}
