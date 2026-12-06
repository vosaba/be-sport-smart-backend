using System.Reflection;
using Bss.Infrastructure.Email.Abstractions;
using Microsoft.Extensions.DependencyInjection;

namespace Bss.Notifications.Abstractions;

public static class OutboxEmailServiceCollectionExtensions
{
    /// <summary>
    /// Registers an outbox email: its template (three embedded resources in <paramref name="assembly"/>, see
    /// <c>AddEmailTemplate</c>) and the model builder the dispatcher uses for it. <paramref name="category"/> is
    /// CombineDay or MeasureAgain (parent emails, with an unsubscribe link) or Staff.
    /// </summary>
    public static IServiceCollection AddOutboxEmail<TBuilder>(
        this IServiceCollection services,
        Assembly assembly,
        string template,
        EmailCategory category)
        where TBuilder : class, IEmailModelBuilder
    {
        if (category == EmailCategory.Account)
        {
            throw new ArgumentException("Account emails (e.g. a password reset) are sent directly, never through the outbox.", nameof(category));
        }

        services.AddEmailTemplate(assembly, template, category);
        services.AddKeyedScoped<IEmailModelBuilder, TBuilder>(template);
        return services;
    }
}
