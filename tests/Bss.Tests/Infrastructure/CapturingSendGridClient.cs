using System.Collections.Concurrent;
using System.Net;
using System.Reflection;
using SendGrid;
using SendGrid.Helpers.Mail;

namespace Bss.Tests.Infrastructure;

/// <summary>
/// Stands in for SendGrid in every test: nothing is sent, each call is recorded.
/// </summary>
public sealed class CapturingSendGridClient
{
    private readonly ConcurrentQueue<SendGridMessage> _sent = new();
    private readonly ConcurrentQueue<string> _calls = new();

    public CapturingSendGridClient()
    {
        Client = DispatchProxy.Create<ISendGridClient, Proxy>();
        ((Proxy)(object)Client).Owner = this;
    }

    public ISendGridClient Client { get; }

    public IReadOnlyCollection<SendGridMessage> Sent => _sent;

    public IReadOnlyCollection<string> Calls => _calls;

    /// <summary>What every call answers (202 Accepted unless a test sets a failure, e.g. 401).</summary>
    public HttpStatusCode StatusCode { get; set; } = HttpStatusCode.Accepted;

    public void Clear()
    {
        _sent.Clear();
        _calls.Clear();
        StatusCode = HttpStatusCode.Accepted;
    }

    public class Proxy : DispatchProxy
    {
        internal CapturingSendGridClient Owner { get; set; } = null!;

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            Owner._calls.Enqueue(targetMethod?.Name ?? "?");

            foreach (var message in (args ?? []).OfType<SendGridMessage>())
            {
                Owner._sent.Enqueue(message);
            }

            var returnType = targetMethod?.ReturnType;
            if (returnType == typeof(Task<Response>))
            {
                return Task.FromResult(new Response(Owner.StatusCode, null, null));
            }

            return returnType is { IsValueType: true } ? Activator.CreateInstance(returnType) : null;
        }
    }
}
