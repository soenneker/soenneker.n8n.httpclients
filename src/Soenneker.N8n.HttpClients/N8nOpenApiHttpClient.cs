using System;
using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Collections.Generic;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Configuration;
using Soenneker.Dtos.HttpClientOptions;
using Soenneker.Extensions.Configuration;
using Soenneker.Hashing.XxHash;
using Soenneker.N8n.HttpClients.Abstract;
using Soenneker.Utils.HttpClientCache.Abstract;
using Soenneker.Utils.HttpClientCache.Ssrf.Abstract;

namespace Soenneker.N8n.HttpClients;

public sealed class N8nOpenApiHttpClient : IN8nOpenApiHttpClient
{
    private readonly IHttpClientCache _httpClientCache;
    private readonly IConfiguration _configuration;
    private readonly string? _baseUrl;
    private volatile Uri? _configuredUri;
    private readonly string _authHeaderName;
    private const string _defaultTemplate = "{token}";
    private readonly string? _authHeaderValueTemplate;
    private readonly ConditionalWeakTable<string, ClientLookup> _lookups = new();
    private readonly ConcurrentDictionary<string, byte> _clientIds = new(concurrencyLevel: 4, capacity: 7);
    private readonly string _providerId = Guid.NewGuid().ToString("N");

    public N8nOpenApiHttpClient(IHttpClientCache httpClientCache, ISsrfHttpClientCache ssrfHttpClientCache, IConfiguration config)
    {
        _httpClientCache = config.GetValue<bool>("N8n:AllowPrivateNetworkAccess") ? httpClientCache : ssrfHttpClientCache;
        _configuration = config;
        _baseUrl = config["N8n:ClientBaseUrl"];
        _authHeaderName = config["N8n:AuthHeaderName"] ?? "X-N8N-API-KEY";
        _authHeaderValueTemplate = config["N8n:AuthHeaderValueTemplate"];
    }

    public ValueTask<HttpClient> Get(CancellationToken cancellationToken = default)
    {
        return Get(_configuration.GetStringStrict("N8n:ApiKey"), GetConfiguredBaseUrl(), cancellationToken);
    }

    public ValueTask<HttpClient> Get(string apiKey, CancellationToken cancellationToken = default)
    {
        return Get(apiKey, GetConfiguredBaseUrl(), cancellationToken);
    }

    public ValueTask<HttpClient> Get(string apiKey, string baseUrl, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(apiKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(baseUrl);

        if (!_lookups.TryGetValue(apiKey, out ClientLookup? lookup) || !string.Equals(lookup.BaseUrl, baseUrl, StringComparison.Ordinal))
        {
            Uri baseUri = baseUrl == _baseUrl
                ? _configuredUri ??= new Uri(baseUrl, UriKind.Absolute)
                : new Uri(baseUrl, UriKind.Absolute);
            string id = GetClientId(apiKey, baseUri);
            _clientIds.TryAdd(id, 0);
            lookup = new ClientLookup(baseUrl, baseUri, id);
            _lookups.AddOrUpdate(apiKey, lookup);
        }

        return _httpClientCache.Get(lookup.Id,
            (apiKey, baseUri: lookup.BaseUri, provider: this), static state =>
            {
                string authHeaderValue = state.provider._authHeaderValueTemplate is null
                    ? state.apiKey
                    : state.provider._authHeaderValueTemplate.Replace("{token}", state.apiKey, StringComparison.Ordinal);

                return new HttpClientOptions
                {
                    BaseAddress = state.baseUri,
                    AllowAutoRedirect = false,
                    DefaultRequestHeaders = new Dictionary<string, string>
                    {
                        {state.provider._authHeaderName, authHeaderValue},
                    }
                };
            }, cancellationToken);
    }

    private string GetClientId(string apiKey, Uri baseUri)
    {
        string value = $"{_providerId}\0{apiKey}\0{baseUri}\0{_authHeaderName}\0{_authHeaderValueTemplate ?? _defaultTemplate}";

        return $"{nameof(N8nOpenApiHttpClient)}:{XxHash3Util.Hash(value)}";
    }

    private string GetConfiguredBaseUrl()
    {
        return _baseUrl ?? throw new InvalidOperationException("N8n:ClientBaseUrl must be configured when a base URL is not supplied explicitly.");
    }

    public void Dispose()
    {
        foreach (string clientId in _clientIds.Keys)
        {
            _httpClientCache.RemoveSync(clientId);
        }
    }

    public async ValueTask DisposeAsync()
    {
        foreach (string clientId in _clientIds.Keys)
        {
            await _httpClientCache.Remove(clientId);
        }
    }
}
