// Busymate AI — follow-ups: what waits unseen in the chat, and the channel's message schema.
//
// Pure code (no WebView2 types) so it is unit-tested. The rules match the iOS and Android SDKs
// and the contract note of 2026-12-02: a string of at most 16 KB, a JSON object, `type` one of
// the two below; anything else is dropped.

using System;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Busymate.AI;

/// <summary>
/// What waits unseen for this person in the chat: how many messages from the mate (follow-ups
/// included), the first sentence of the newest one and when it was sent.
/// </summary>
public sealed record BusymateUnread(int Count, string? Preview, string? At)
{
    /// <summary>Nothing unread.</summary>
    public static readonly BusymateUnread None = new(0, null, null);

    /// <summary>True when a badge should show.</summary>
    public bool HasUnread => Count > 0;

    /// <summary>The badge text: the count, "99+" above 99, empty when nothing is unread.</summary>
    public string BadgeText => Count <= 0 ? "" : Count > 99 ? "99+" : Count.ToString(CultureInfo.InvariantCulture);
}

/// <summary>The parsed, validated chat → app messages. Never trusts the page.</summary>
internal static class BusymateMessages
{
    internal const int MaxMessage = 16 * 1024;
    internal const int MaxCount = 9999;
    internal const int MaxPreview = 80;
    internal const int MaxAt = 40;
    internal const string UnreadType = "support.chat.v1.unread";
    internal const string IdentityType = "support.chat.v1.identity";
    internal const string OpenType = "support.chat.v1.open";

    private static readonly Regex Token = new(@"\A[A-Za-z0-9._~+/=:-]{16,2048}\z", RegexOptions.CultureInvariant);
    private static readonly Regex Iso = new(@"\A\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(\.\d{1,9})?(Z|[+-]\d{2}:\d{2})\z", RegexOptions.CultureInvariant);

    /// <summary>The kind of a valid message.</summary>
    internal enum Kind { Unread, Identity }

    internal readonly record struct Message(Kind Kind, BusymateUnread? Unread, string? Token);

    /// <summary>Parses one chat → app message; null when it breaks the schema or is not ours.</summary>
    internal static Message? Parse(string? text)
    {
        if (text is null || text.Length == 0 || text.Length > MaxMessage) return null;
        try
        {
            using var document = JsonDocument.Parse(text);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return null;
            if (!root.TryGetProperty("type", out var type) || type.ValueKind != JsonValueKind.String) return null;
            switch (type.GetString())
            {
                case UnreadType:
                {
                    var unread = ReadUnread(root);
                    return unread is null ? null : new Message(Kind.Unread, unread, null);
                }
                case IdentityType:
                {
                    // `identity` without `v` is the host -> frame sign-in offer of the same name: not ours.
                    if (!root.TryGetProperty("v", out var v) || v.ValueKind != JsonValueKind.String) return null;
                    var token = v.GetString();
                    return token is not null && Token.IsMatch(token) ? new Message(Kind.Identity, null, token) : null;
                }
                default:
                    return null;
            }
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>The unread object of a server answer (<c>{n, t, at}</c>), or null when invalid.</summary>
    internal static BusymateUnread? ReadUnread(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object) return null;
        if (!root.TryGetProperty("n", out var n) || n.ValueKind != JsonValueKind.Number) return null;
        if (!n.TryGetDouble(out var d) || double.IsNaN(d) || d < 0 || d > MaxCount || d != Math.Floor(d)) return null;
        var count = (int)d;
        string? preview = null;
        if (root.TryGetProperty("t", out var t) && t.ValueKind != JsonValueKind.Null)
        {
            if (t.ValueKind != JsonValueKind.String) return null;
            preview = Preview(t.GetString());
        }
        string? at = null;
        if (root.TryGetProperty("at", out var a) && a.ValueKind != JsonValueKind.Null)
        {
            if (a.ValueKind != JsonValueKind.String) return null;
            var value = a.GetString();
            if (value is null || value.Length > MaxAt || !Iso.IsMatch(value)) return null;
            at = value;
        }
        if (count == 0) return BusymateUnread.None;
        return new BusymateUnread(count, preview, at);
    }

    /// <summary>Control characters stripped, trimmed, cut to 80 characters; null when empty.</summary>
    internal static string? Preview(string? raw)
    {
        if (raw is null) return null;
        var chars = new char[raw.Length];
        var size = 0;
        foreach (var c in raw)
            if (!char.IsControl(c)) chars[size++] = c;
        var text = new string(chars, 0, size).Trim();
        if (text.Length > MaxPreview) text = text.Substring(0, MaxPreview).TrimEnd();
        return text.Length == 0 ? null : text;
    }

    /// <summary>The app → frame <c>open</c> string.</summary>
    internal const string OpenMessage = "{\"type\":\"" + OpenType + "\"}";
}
