using Microsoft.Extensions.Logging.Abstractions;
using Soenneker.Utils.HttpClientCache.Ssrf;
using Soenneker.Validators.IpAddresses.Ssrf;
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Configuration;
using Soenneker.Utils.HttpClientCache;

namespace Soenneker.N8n.HttpClients.Tests;

public sealed class ClientConfigurationTests
{
    [Test]
    public async Task CachedClientAndNewProviderUseIndependentSettings(CancellationToken cancellationToken)
    {
        using var cache = new HttpClientCache();
        using var ssrf = new SsrfHttpClientCache(cache, new SsrfIpAddressValidator(NullLogger<SsrfIpAddressValidator>.Instance));
        IConfiguration config = new ConfigurationBuilder().AddInMemoryCollection().Build();
        config["N8n:ClientBaseUrl"] = "https://initial.invalid/";
        config["N8n:ApiKey"] = "sample";

        await using var first = new N8nOpenApiHttpClient(cache, ssrf, config);
        var original = await first.Get(cancellationToken);
        if (original.BaseAddress != new Uri("https://initial.invalid/"))
            throw new InvalidOperationException("Unexpected initial endpoint.");
        if (original.DefaultRequestHeaders.GetValues("X-N8N-API-KEY").Single() != "sample")
            throw new InvalidOperationException("Unexpected default header.");

        config["N8n:ClientBaseUrl"] = "https://override.invalid/api/";
        config["N8n:AuthHeaderName"] = "X-Example";
        config["N8n:AuthHeaderValueTemplate"] = "key-{token}-{token}";
        if (!ReferenceEquals(original, await first.Get(cancellationToken)))
            throw new InvalidOperationException("The cached client changed.");

        await using var second = new N8nOpenApiHttpClient(cache, ssrf, config);
        var client = await second.Get(cancellationToken);
        if (ReferenceEquals(original, client) || client.BaseAddress != new Uri("https://override.invalid/api/"))
            throw new InvalidOperationException("New provider did not use the configured endpoint.");
        if (client.DefaultRequestHeaders.GetValues("X-Example").Single() != "key-sample-sample")
            throw new InvalidOperationException("Custom token substitution failed.");
        var other = await second.Get("other", cancellationToken);
        if (ReferenceEquals(client, other) || other.DefaultRequestHeaders.GetValues("X-Example").Single() != "key-other-other")
            throw new InvalidOperationException("Credentials shared a client.");

        var alternate = await second.Get("other", "https://alternate.invalid/", cancellationToken);
        if (ReferenceEquals(other, alternate) || alternate.BaseAddress != new Uri("https://alternate.invalid/"))
            throw new InvalidOperationException("Endpoints shared a client.");

        if (!ReferenceEquals(other, await second.Get("other", cancellationToken)))
            throw new InvalidOperationException("The configured client was lost.");
    }
}
