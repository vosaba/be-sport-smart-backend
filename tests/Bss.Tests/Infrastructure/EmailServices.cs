using Bss.Infrastructure.Email;
using Bss.Infrastructure.Email.Configurations;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Bss.Tests.Infrastructure;

/// <summary>
/// The app's email registration (<c>AddEmailSender</c>, exactly what the Email module calls) in a small container,
/// with a chosen environment name and settings. Fast enough to check every row of the guard's truth table.
/// </summary>
public sealed class EmailServices : IDisposable
{
    private EmailServices(ServiceProvider provider, CapturingLoggerProvider logs)
    {
        Provider = provider;
        Logs = logs;
    }

    public ServiceProvider Provider { get; }

    public CapturingLoggerProvider Logs { get; }

    public static EmailServices Build(
        string environmentName,
        IDictionary<string, string?> settings,
        Action<IServiceCollection>? configure = null,
        bool captureTransport = true)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        var logs = new CapturingLoggerProvider();
        var services = new ServiceCollection();

        services.AddSingleton<IConfiguration>(configuration);
        services.AddSingleton<IHostEnvironment>(new TestHostEnvironment(environmentName));
        services.AddLogging(x => x.AddProvider(logs).SetMinimumLevel(LogLevel.Trace));
        services.Configure<EmailConfiguration>(configuration.GetSection("Email"));
        services.Configure<FrontendConfiguration>(configuration.GetSection("Frontend"));

        services.AddEmailSender();
        if (captureTransport)
        {
            services.UseCapturedEmail();
        }

        configure?.Invoke(services);
        return new EmailServices(services.BuildServiceProvider(validateScopes: true), logs);
    }

    public T Get<T>() where T : notnull => Provider.GetRequiredService<T>();

    public CapturingEmailTransport Transport => Get<CapturingEmailTransport>();

    public void Dispose() => Provider.Dispose();

    private sealed class TestHostEnvironment(string name) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = name;

        public string ApplicationName { get; set; } = "Bss.Tests";

        public string ContentRootPath { get; set; } = Directory.GetCurrentDirectory();

        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
