using System.Reflection;
using Microsoft.Extensions.DependencyInjection;

namespace Bss.Infrastructure.Email.Abstractions;

/// <summary>
/// A template owned by a module: three embedded resources in <see cref="Assembly"/>, found by their file names
/// <c>&lt;name&gt;.subject.txt</c>, <c>&lt;name&gt;.html</c> and <c>&lt;name&gt;.txt</c> (put them in the module's
/// <c>Emails/</c> folder as <c>EmbeddedResource</c>). <see cref="FooterNote"/> is the footer line of an
/// <see cref="EmailCategory.Account"/> email (e.g. why a reset email came).
/// </summary>
public sealed record EmailTemplateRegistration(string Name, EmailCategory Category, Assembly Assembly, string? FooterNote = null);

public static class EmailTemplateServiceCollectionExtensions
{
    /// <summary>
    /// Registers a template with the renderer. Checked when the app starts: the three files exist, the subject uses
    /// only <see cref="EmailModel.SubjectKeys"/>, and the HTML has no stylesheet, script or image.
    /// </summary>
    public static IServiceCollection AddEmailTemplate(
        this IServiceCollection services,
        Assembly assembly,
        string name,
        EmailCategory category,
        string? footerNote = null)
    {
        services.AddSingleton(new EmailTemplateRegistration(name, category, assembly, footerNote));
        return services;
    }
}
