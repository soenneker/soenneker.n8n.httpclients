using System;

namespace Soenneker.N8n.HttpClients;

// Publish the lookup atomically without extending the lifetime of the original credential.
internal sealed record ClientLookup(Uri BaseUri, string Id)
{
    // Keep at most two endpoints per live credential.
    public volatile ClientLookup? Alternate;

    public ClientLookup? Find(string baseUrl)
    {
        if (BaseUri.OriginalString == baseUrl)
            return this;

        ClientLookup? alternate = Alternate;
        return alternate?.BaseUri.OriginalString == baseUrl ? alternate : null;
    }
}
