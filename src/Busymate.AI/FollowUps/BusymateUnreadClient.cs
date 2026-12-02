// Busymate AI — POST <chat origin>/api/chat/unread: the badge's one question, asked without a WebView.

using System;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Busymate.AI;

internal static class BusymateUnreadClient
{
    internal const int MaxBody = 4096;

    internal abstract record Answer
    {
        /// <summary>200 with a valid body, or 204 (nothing unread).</summary>
        internal sealed record Known(BusymateUnread Unread) : Answer;

        /// <summary>Anything else: keep what is shown.</summary>
        internal sealed record Unchanged : Answer;
    }

    /// <summary>{"a":"slug","v":"token"}</summary>
    internal static string Body(string assistant, string token) =>
        JsonSerializer.Serialize(new { a = assistant, v = token });

    /// <summary>Pure reading of the server's answer.</summary>
    internal static Answer Interpret(int status, string? body)
    {
        if (status == 204) return new Answer.Known(BusymateUnread.None);
        if (status != 200 || body is null || body.Length > MaxBody) return new Answer.Unchanged();
        try
        {
            using var document = JsonDocument.Parse(body);
            var unread = BusymateMessages.ReadUnread(document.RootElement);
            return unread is null ? new Answer.Unchanged() : new Answer.Known(unread);
        }
        catch (JsonException)
        {
            return new Answer.Unchanged();
        }
    }

    /// <summary>No cookies, no redirects, 8 s, never throws, never logs the token.</summary>
    internal static async Task<Answer> AskAsync(HttpClient client, string origin, string assistant, string token, string sdkVersion, CancellationToken cancel)
    {
        if (BusymateOrigins.Normalize(origin) is not { } chatOrigin) return new Answer.Unchanged();
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, chatOrigin + "/api/chat/unread");
            request.Content = new StringContent(Body(assistant, token), new UTF8Encoding(false), "text/plain");
            request.Headers.TryAddWithoutValidation("X-Busymate-SDK", "windows/" + sdkVersion);
            request.Headers.TryAddWithoutValidation("Accept", "application/json");
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancel).ConfigureAwait(false);
            var status = (int)response.StatusCode;
            string? text = null;
            if (status == 200) text = await BusymateHttp.ReadBoundedAsync(response, MaxBody, cancel).ConfigureAwait(false);
            return Interpret(status, text);
        }
        catch (Exception)
        {
            return new Answer.Unchanged();
        }
    }
}

internal static class BusymateHttp
{
    /// <summary>One HttpClient per process: no cookies, no redirects, no proxy-credential leaks, 8 s.</summary>
    internal static HttpClient CreateClient(HttpMessageHandler? handler = null) =>
        new(handler ?? new SocketsHttpHandler { UseCookies = false, AllowAutoRedirect = false }, true) { Timeout = TimeSpan.FromSeconds(8) };

    /// <summary>The body as text, or null when it is longer than <paramref name="max"/> characters of UTF-8 bytes.</summary>
    internal static async Task<string?> ReadBoundedAsync(HttpResponseMessage response, int max, CancellationToken cancel)
    {
        using var stream = await response.Content.ReadAsStreamAsync(cancel).ConfigureAwait(false);
        var buffer = new byte[max + 1];
        var size = 0;
        while (size < buffer.Length)
        {
            var read = await stream.ReadAsync(buffer.AsMemory(size, buffer.Length - size), cancel).ConfigureAwait(false);
            if (read <= 0) break;
            size += read;
        }
        return size > max ? null : Encoding.UTF8.GetString(buffer, 0, size);
    }
}
