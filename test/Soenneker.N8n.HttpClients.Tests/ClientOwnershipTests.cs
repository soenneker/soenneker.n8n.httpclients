using Microsoft.Extensions.Logging.Abstractions;
using Soenneker.Utils.HttpClientCache.Ssrf;
using Soenneker.Validators.IpAddresses.Ssrf;
using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Configuration;
using Soenneker.Utils.HttpClientCache;

namespace Soenneker.N8n.HttpClients.Tests;

public sealed class ClientOwnershipTests
{
    [Test]
    public async Task DisposingOneProviderPreservesAnotherProvidersClient(CancellationToken cancellationToken)
    {
        using var cache = new HttpClientCache();
        using var ssrf = new SsrfHttpClientCache(cache, new SsrfIpAddressValidator(NullLogger<SsrfIpAddressValidator>.Instance));
        IConfiguration config = new ConfigurationBuilder().AddInMemoryCollection().Build();
        config["N8n:ClientBaseUrl"] = "https://initial.invalid/";
        config["N8n:ApiKey"] = "sample";
        await using var surviving = new N8nOpenApiHttpClient(cache, ssrf, config);
        var client = await surviving.Get(cancellationToken);
        using (var other = new N8nOpenApiHttpClient(cache, ssrf, config))
            _ = await other.Get(cancellationToken);

        if (!ReferenceEquals(client, await surviving.Get(cancellationToken)))
            throw new InvalidOperationException("Disposing another provider evicted this client's cache entry.");
        client.CancelPendingRequests();
    }
}
