namespace Bss.Infrastructure.Email.Abstractions;

/// <summary>
/// One email to one recipient, already rendered (<see cref="IEmailRenderer"/>).
/// <see cref="To"/> must hold exactly one plain address (<c>name@host</c>, no display name); anything else is
/// refused by the guard as NotAllowed. <see cref="Template"/> and <see cref="Category"/> are what logs show.
/// </summary>
public sealed record EmailMessage(
    string To,
    string Subject,
    string Html,
    string Text,
    string Template,
    EmailCategory Category)
{
    /// <summary>Builds a message from a rendered email.</summary>
    public static EmailMessage From(RenderedEmail email, string to)
        => new(to, email.Subject, email.Html, email.Text, email.Template, email.Category);
}
