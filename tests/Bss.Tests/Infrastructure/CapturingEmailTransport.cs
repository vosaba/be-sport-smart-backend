using System.Collections.Concurrent;
using Bss.Infrastructure.Email.Abstractions;
using Bss.Infrastructure.Email.Configurations;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace Bss.Tests.Infrastructure;

/// <summary>
/// Stands in for every transport (whatever <c>Email:Mode</c> says): records each email the guard let through.
/// The guard (the app's <see cref="IEmailSender"/>) stays in place. A test can make it slow or make it fail.
/// </summary>
public sealed class CapturingEmailTransport(IOptions<EmailConfiguration> options) : IEmailTransport
{
    private readonly ConcurrentQueue<EmailMessage> _sent = new();

    public EmailMode Mode => options.Value.Mode;

    public IReadOnlyCollection<EmailMessage> Sent => _sent;

    /// <summary>Each send waits this long first (to make parallel dispatcher runs overlap).</summary>
    public TimeSpan Delay { get; set; } = TimeSpan.Zero;

    /// <summary>When set, a send throws what it returns (null: send).</summary>
    public Func<EmailMessage, Exception?>? Fail { get; set; }

    public async Task SendAsync(EmailMessage message, CancellationToken ct)
    {
        if (Delay > TimeSpan.Zero)
        {
            await Task.Delay(Delay, ct);
        }

        if (Fail?.Invoke(message) is { } error)
        {
            throw error;
        }

        _sent.Enqueue(message);
    }

    public void Clear()
    {
        _sent.Clear();
        Delay = TimeSpan.Zero;
        Fail = null;
    }
}

public static class CapturedEmailServiceCollectionExtensions
{
    /// <summary>
    /// Replaces every email transport with <see cref="CapturingEmailTransport"/>. The guarded sender stays: tests see
    /// exactly what would have left the app, and blocked recipients are still blocked.
    /// </summary>
    public static IServiceCollection UseCapturedEmail(this IServiceCollection services)
    {
        services.RemoveAll<IEmailTransport>();
        services.AddSingleton<CapturingEmailTransport>();
        services.AddSingleton<IEmailTransport>(sp => sp.GetRequiredService<CapturingEmailTransport>());
        return services;
    }
}
