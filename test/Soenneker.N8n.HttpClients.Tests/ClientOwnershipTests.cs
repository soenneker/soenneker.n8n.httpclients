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
    public async Task SwitchingEndpointsKeepsClientsSeparate(CancellationToken cancellationToken)
    {
        using var cache = new HttpClientCache();
        using var ssrf = new SsrfHttpClientCache(cache, new SsrfIpAddressValidator(NullLogger<SsrfIpAddressValidator>.Instance));
        IConfiguration config = new ConfigurationBuilder().AddInMemoryCollection().Build();
        config["N8n:ClientBaseUrl"] = "https://initial.invalid/";
        config["N8n:ApiKey"] = "sample";
        await using var provider = new N8nOpenApiHttpClient(cache, ssrf, config);
        const string key = "test-key";
        const string firstUrl = "https://first.invalid/";
        const string secondUrl = "https://second.invalid/";
        var first = await provider.Get(key, firstUrl, cancellationToken);
        var second = await provider.Get(key, secondUrl, cancellationToken);
        if (ReferenceEquals(first, second) || first.BaseAddress?.OriginalString != firstUrl || second.BaseAddress?.OriginalString != secondUrl)
            throw new InvalidOperationException("Different endpoints must receive distinct clients.");

        _ = await provider.Get(key, "https://third.invalid/", cancellationToken);
        if (!ReferenceEquals(first, await provider.Get(key, firstUrl, cancellationToken)) ||
            !ReferenceEquals(second, await provider.Get(key, secondUrl, cancellationToken)))
            throw new InvalidOperationException("Switching endpoints lost a cached client.");
    }

    [Test]
    public async Task ConcurrentFirstCallsShareOneClient(CancellationToken cancellationToken)
    {
        using var cache = new HttpClientCache();
        using var ssrf = new SsrfHttpClientCache(cache, new SsrfIpAddressValidator(NullLogger<SsrfIpAddressValidator>.Instance));
        IConfiguration config = new ConfigurationBuilder().AddInMemoryCollection().Build();
        config["N8n:ClientBaseUrl"] = "https://initial.invalid/";
        config["N8n:ApiKey"] = "sample";
        await using var provider = new N8nOpenApiHttpClient(cache, ssrf, config);
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        async Task<System.Net.Http.HttpClient> GetClient()
        {
            await start.Task;
            return await provider.Get(cancellationToken);
        }

        var calls = new Task<System.Net.Http.HttpClient>[16];
        for (int i = 0; i < calls.Length; i++)
            calls[i] = GetClient();

        start.SetResult();
        var clients = await Task.WhenAll(calls);
        foreach (var client in clients)
        {
            if (!ReferenceEquals(clients[0], client))
                throw new InvalidOperationException("Concurrent callers received different clients.");
        }
    }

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
