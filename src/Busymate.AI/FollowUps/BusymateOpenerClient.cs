// Busymate AI — GET /api/openers/v1 and POST /api/openers/v1/event: no cookies, no redirects, 8 s, nothing logged.

using System;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Busymate.AI;

internal static class BusymateOpenerClient
{
    internal abstract record Fetch
    {
        internal sealed record Got(BusymateOpener Opener, string? Etag, bool Cacheable = true) : Fetch;
        internal sealed record Held(BusymateOpener Opener) : Fetch;
        internal sealed record None : Fetch;
        internal sealed record UncachedNone : Fetch;
        internal sealed record NotModified : Fetch;
    }

    /// <summary>Never throws. <paramref name="baseOrigin"/> is the chat origin (https).</summary>
    internal static async Task<Fetch> FetchAsync(HttpClient client, string baseOrigin, string assistant, string screen, string locale, bool returning,
        string? visitor, string? etag, string sdkVersion, bool testing, int visits, CancellationToken cancel)
    {
        try
        {
            var query = BusymateOpenerRules.Query(assistant, screen, locale, returning, visitor, testing, visits);
            using var request = new HttpRequestMessage(HttpMethod.Get, baseOrigin + "/api/openers/v1?" + query);
            request.Headers.TryAddWithoutValidation("Accept", "application/json");
            request.Headers.TryAddWithoutValidation("X-Busymate-SDK", "windows/" + sdkVersion);
            if (etag is not null) request.Headers.TryAddWithoutValidation("If-None-Match", etag);
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancel).ConfigureAwait(false);
            var status = (int)response.StatusCode;
            var cacheControl = response.Headers.CacheControl?.ToString();
            var headersCacheable = Cacheable(cacheControl, null);
            if (status == 204 && response.Headers.TryGetValues("x-opener-holdout", out var values) &&
                BusymateOpenerRules.Holdout(values.FirstOrDefault()) is { } hold)
            {
                var control = new BusymateOpener(hold.Id, "", hold.Variant, Array.Empty<string>(), Array.Empty<string>(), new BusymateOpenerTrigger("delay", 0), screen, IsTest: testing);
                return new Fetch.Held(control);
            }
            string? text = null;
            if (status == 200) text = await BusymateHttp.ReadBoundedAsync(response, BusymateOpenerRules.MaxBody, cancel).ConfigureAwait(false);
            switch (BusymateOpenerRules.Interpret(status, text, screen))
            {
                case BusymateOpenerRules.Parsed.Opener o:
                {
                    var tag = response.Headers.ETag?.ToString();
                    if (tag is not null && (tag.Length > 256 || tag.Any(char.IsControl))) tag = null;
                    return new Fetch.Got(o.Value, tag, headersCacheable && Cacheable(null, text));
                }
                case BusymateOpenerRules.Parsed.NotModified:
                    return headersCacheable ? new Fetch.NotModified() : new Fetch.UncachedNone();
                default:
                    return headersCacheable ? new Fetch.None() : new Fetch.UncachedNone();
            }
        }
        catch (Exception)
        {
            return new Fetch.None();
        }
    }

    /// <summary>False for <c>private</c> / <c>no-store</c> answers and for a body with <c>"private": true</c> (or one that does not parse).</summary>
    internal static bool Cacheable(string? cacheControl, string? body)
    {
        var directives = (cacheControl ?? "").ToLowerInvariant().Split(',').Select(d => d.Trim().Split('=')[0].Trim());
        if (directives.Contains("private") || directives.Contains("no-store")) return false;
        if (body is null) return true;
        try
        {
            using var document = JsonDocument.Parse(body);
            return !(document.RootElement.ValueKind == JsonValueKind.Object && document.RootElement.TryGetProperty("private", out var p) && p.ValueKind == JsonValueKind.True);
        }
        catch (JsonException)
        {
            return false;
        }
    }

    /// <summary>Fire and forget: one attempt, no retry; the answer (204) is not read.</summary>
    internal static async Task PostEventAsync(HttpClient client, string baseOrigin, string body, string sdkVersion, CancellationToken cancel)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, baseOrigin + "/api/openers/v1/event");
            request.Content = new StringContent(body, new UTF8Encoding(false), "text/plain");
            request.Headers.TryAddWithoutValidation("X-Busymate-SDK", "windows/" + sdkVersion);
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancel).ConfigureAwait(false);
        }
        catch (Exception)
        {
            // Events are best effort.
        }
    }
}
