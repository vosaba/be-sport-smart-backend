using System.Collections.Concurrent;
using System.Linq.Expressions;
using System.Net;
using System.Text;
using Bss.Identity.Enums;
using Bss.Identity.Models;
using Bss.Infrastructure.Jobs.Abstractions;
using Hangfire.Common;
using Hangfire.Storage;
using Microsoft.AspNetCore.Authentication.Google;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Bss.Tests.Infrastructure;

/// <summary>
/// The app for G6-C1 (password reset): captured email with allow-list <c>*.test</c>, <c>Email:RestrictRecipients=false</c>
/// (ignored outside Production: the guard must stay on), a pickup folder for the guard's <c>blocked-…</c> markers, rate
/// limits on with forwarded headers (each test picks its client address with <see cref="CreateClientFrom"/>), logs
/// captured from Debug for the app and Identity, and two spies: <see cref="UserManagers"/> counts every
/// <see cref="UserManager{TUser}"/> the app creates, and <see cref="Jobs"/> can hold durable jobs back
/// (<see cref="SwitchableDurableJobs.Defer"/>) so a test sees exactly what a request queued.
/// </summary>
public class PasswordResetAppFactory : EmailAppFactory
{
    private const string ForwardedHeadersVariable = "ASPNETCORE_FORWARDEDHEADERS_ENABLED";
    private static int _nextAddress;

    public PasswordResetAppFactory()
        : this("password_reset")
    {
    }

    protected PasswordResetAppFactory(string databaseName)
        : base(databaseName)
    {
    }

    /// <summary>The reset link's lifespan in this app.</summary>
    protected virtual TimeSpan TokenLifespan => TimeSpan.FromHours(1);

    public string PickupDirectory { get; } = Path.Combine(Path.GetTempPath(), $"bss-reset-pickup-{Guid.NewGuid():N}");

    public UserManagerCounter UserManagers { get; } = new();

    public SwitchableDurableJobs Jobs => Services.GetRequiredService<SwitchableDurableJobs>();

    protected override bool UseCapturedTransport => true;

    protected override IDictionary<string, string?> EmailSettings => new Dictionary<string, string?>
    {
        ["Email:RestrictRecipients"] = "false",
        ["Email:PickupDirectory"] = PickupDirectory,
        ["RateLimiting:Enabled"] = "true",
        ["PasswordReset:TokenLifespan"] = TokenLifespan.ToString("c"),
        ["Logging:LogLevel:Default"] = "Information",
        ["Logging:LogLevel:Microsoft"] = "Information",
        ["Logging:LogLevel:Microsoft.AspNetCore.Identity"] = "Debug",
        ["Logging:LogLevel:Microsoft.AspNetCore.Authentication"] = "Debug",
        ["Logging:LogLevel:Bss"] = "Debug",
    };

    /// <summary>A client with its own cookies and its own client address (X-Forwarded-For), so rate limits don't mix.</summary>
    public HttpClient CreateClientFrom(string? address = null)
    {
        var client = CreateHttpsClient();
        client.DefaultRequestHeaders.Add("X-Forwarded-For", address ?? NewAddress());
        return client;
    }

    /// <summary>A client address no other test uses (from 198.18.0.0/15, reserved for testing).</summary>
    public static string NewAddress()
    {
        var n = Interlocked.Increment(ref _nextAddress);
        return $"198.{18 + n / 65536 % 2}.{n / 256 % 256}.{n % 256}";
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureTestServices(services =>
        {
            services.AddSingleton<SwitchableDurableJobs>();
            services.RemoveAll<IDurableJobs>();
            services.AddSingleton<IDurableJobs>(sp => sp.GetRequiredService<SwitchableDurableJobs>());

            // Google's backchannel answers like Google would, for a sign-in whose profile has no email (OAuth tests).
            services.PostConfigure<GoogleOptions>(SupportedOAuthProviders.Google.ToString(), options =>
                options.Backchannel = new HttpClient(new FakeGoogleBackchannel()));

            services.AddSingleton(UserManagers);
            services.RemoveAll<UserManager<ApplicationUser>>();
            services.AddScoped<UserManager<ApplicationUser>, CountingUserManager>();
        });
    }

    protected override async Task BeforeHostStartAsync()
    {
        await base.BeforeHostStartAsync();
        Environment.SetEnvironmentVariable(ForwardedHeadersVariable, "true");
    }

    protected override void AfterHostBuilt()
    {
        base.AfterHostBuilt();
        Environment.SetEnvironmentVariable(ForwardedHeadersVariable, null);
    }

    /// <summary>The guard's markers for refused emails of a template (they hold no address and no content).</summary>
    public IReadOnlyList<string> BlockedMarkers(string template)
        => Directory.Exists(PickupDirectory)
            ? Directory.GetFiles(PickupDirectory, $"blocked-*-{template}*.eml")
            : [];

    /// <summary>Every file in the pickup folder (allowed emails go to the captured transport, never here).</summary>
    public IReadOnlyList<string> PickupFiles()
        => Directory.Exists(PickupDirectory) ? Directory.GetFiles(PickupDirectory) : [];
}

/// <summary>The same app with reset links that last 2 seconds (expiry is tested with the real clock).</summary>
public sealed class ShortLifespanPasswordResetAppFactory() : PasswordResetAppFactory("password_reset_short")
{
    public static readonly TimeSpan Lifespan = TimeSpan.FromSeconds(2);

    protected override TimeSpan TokenLifespan => Lifespan;
}

[CollectionDefinition(Name)]
public sealed class PasswordResetCollection : ICollectionFixture<PasswordResetAppFactory>
{
    public const string Name = "PasswordReset";
}

[CollectionDefinition(Name)]
public sealed class ShortLifespanPasswordResetCollection : ICollectionFixture<ShortLifespanPasswordResetAppFactory>
{
    public const string Name = "PasswordResetShortLifespan";
}

/// <summary>How many <see cref="UserManager{TUser}"/> instances the app has created (one per scope that asks).</summary>
public sealed class UserManagerCounter
{
    private int _created;

    public int Created => Volatile.Read(ref _created);

    public void Increment() => Interlocked.Increment(ref _created);
}

/// <summary>The app's user manager, counted.</summary>
public sealed class CountingUserManager(
    IUserStore<ApplicationUser> store,
    IOptions<IdentityOptions> optionsAccessor,
    IPasswordHasher<ApplicationUser> passwordHasher,
    IEnumerable<IUserValidator<ApplicationUser>> userValidators,
    IEnumerable<IPasswordValidator<ApplicationUser>> passwordValidators,
    ILookupNormalizer keyNormalizer,
    IdentityErrorDescriber errors,
    IServiceProvider services,
    ILogger<UserManager<ApplicationUser>> logger,
    UserManagerCounter counter)
    : UserManager<ApplicationUser>(store, optionsAccessor, passwordHasher, userValidators, passwordValidators, keyNormalizer, errors, services, logger)
{
    private readonly bool _counted = Count(counter);

    private static bool Count(UserManagerCounter counter)
    {
        counter.Increment();
        return true;
    }
}

/// <summary>
/// Durable jobs for the reset tests: inline (as every test app) unless <see cref="Defer"/> is on; then each call is held
/// with the arguments exactly as Hangfire would store them (<see cref="Held"/>), until <see cref="RunHeld"/>.
/// </summary>
public sealed class SwitchableDurableJobs(InlineDurableJobs inline) : IDurableJobs
{
    private readonly ConcurrentQueue<HeldJob> _held = new();

    public bool Defer { get; set; }

    public IReadOnlyCollection<HeldJob> Held => _held;

    public IReadOnlyCollection<JobFailure> Failures => inline.Failures;

    public string Enqueue<TJob>(Expression<Func<TJob, Task>> methodCall)
    {
        if (!Defer)
        {
            return inline.Enqueue(methodCall);
        }

        var stored = InvocationData.SerializeJob(Job.FromExpression(methodCall));
        _held.Enqueue(new HeldJob(typeof(TJob), stored.Type + "|" + stored.Method, stored.Arguments, () => inline.Enqueue(methodCall)));
        return Guid.NewGuid().ToString("N");
    }

    /// <summary>Runs and forgets every held job, in order, and turns deferring off.</summary>
    public void RunHeld()
    {
        Defer = false;
        while (_held.TryDequeue(out var job))
        {
            job.Run();
        }
    }

    public void Reset()
    {
        Defer = false;
        _held.Clear();
    }
}

/// <summary>A held durable job: its type, the stored invocation and arguments (JSON, as in Hangfire's tables).</summary>
public sealed record HeldJob(Type JobType, string Invocation, string Arguments, Action Run);

/// <summary>Google's token and user-info endpoints, answering for a profile without an email address.</summary>
public sealed class FakeGoogleBackchannel : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var json = request.Method == HttpMethod.Post
            ? """{"access_token":"fake-access-token","token_type":"Bearer","expires_in":3600}"""
            : """{"id":"1234567890","name":"No Email"}""";
        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json"),
        });
    }
}
