using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Soenneker.N8n.HttpClients.Abstract;
using Soenneker.N8n.HttpClients.Registrars;

namespace Soenneker.N8n.HttpClients.Tests;

public sealed class ClientLookupTests
{
    [Test]
    public async Task KeyChangesSelectTheCorrectClient(CancellationToken cancellationToken)
    {
        IConfiguration config = new ConfigurationBuilder().AddInMemoryCollection().Build();
        config["N8n:ApiKey"] = "first";
        config["N8n:ClientBaseUrl"] = "https://example.invalid/";
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(config);
        services.AddN8nOpenApiHttpClientAsScoped();
        await using var provider = services.BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();
        var transport = scope.ServiceProvider.GetRequiredService<IN8nOpenApiHttpClient>();
        var first = await transport.Get(cancellationToken);
        if (!ReferenceEquals(first, await transport.Get(cancellationToken)))
            throw new InvalidOperationException("An unchanged key lost its cached client.");

        config["N8n:ApiKey"] = "second";
        if (ReferenceEquals(first, await transport.Get(cancellationToken)))
            throw new InvalidOperationException("A changed key reused the previous client.");

        config["N8n:ApiKey"] = "first";
        if (!ReferenceEquals(first, await transport.Get(cancellationToken)))
            throw new InvalidOperationException("Restoring a key did not select its original client.");
    }
}
