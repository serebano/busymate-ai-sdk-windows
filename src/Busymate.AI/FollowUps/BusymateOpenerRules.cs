// Busymate AI — the wire rules of GET /api/openers/v1, the screen key and the client caps.
// Pure: no WebView2 or UI types. Matches the iOS and Android SDKs.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Busymate.AI;

internal static class BusymateOpenerRules
{
    internal const int MaxBody = 8 * 1024;
    internal const int MaxMessages = 3;
    internal const int MaxReplies = 4;
    internal const int MaxMessage = 300;
    internal const int MaxReply = 60;
    internal const int MaxScreen = 120;
    internal const int MaxTriggerSeconds = 60;
    internal const string Platform = "windows";
    private const long DayMs = 24L * 60 * 60 * 1000;
    private const long WeekMs = 7 * DayMs;

    private static readonly Regex Id = new(@"\A[A-Za-z0-9_-]{1,64}\z", RegexOptions.CultureInvariant);
    private static readonly Regex Screen = new(@"\A[A-Za-z0-9 _./:-]*\z", RegexOptions.CultureInvariant);
    private static readonly Regex Uuid = new(@"\A[a-fA-F0-9-]{36}\z", RegexOptions.CultureInvariant);

    /// <summary>Trimmed; at most 120 characters of <c>[A-Za-z0-9 _./:-]</c>, else "" (no opener for that screen).</summary>
    internal static string NormaliseScreen(string? raw)
    {
        var key = raw?.Trim() ?? "";
        return key.Length <= MaxScreen && Screen.IsMatch(key) ? key : "";
    }

    internal abstract record Parsed
    {
        internal sealed record Opener(BusymateOpener Value) : Parsed;
        /// <summary>204, or anything the contract does not accept.</summary>
        internal sealed record None : Parsed;
        /// <summary>304: keep the cached one.</summary>
        internal sealed record NotModified : Parsed;
    }

    internal static Parsed Interpret(int status, string? body, string screen)
    {
        if (status == 304) return new Parsed.NotModified();
        if (status == 200 && body is not null && body.Length <= MaxBody && Parse(body, screen) is { } opener) return new Parsed.Opener(opener);
        return new Parsed.None();
    }

    internal static BusymateOpener? Parse(string body, string screen)
    {
        try
        {
            using var document = JsonDocument.Parse(body);
            var json = document.RootElement;
            if (json.ValueKind != JsonValueKind.Object) return null;
            var id = IdOf(json, "id", required: true, out var okId);
            var render = IdOf(json, "render", required: true, out var okRender);
            if (!okId || !okRender || id is null || render is null) return null;
            var variant = IdOf(json, "variant_id", required: false, out var okVariant);
            if (!okVariant) return null;
            var messages = Strings(json, "messages", MaxMessages, MaxMessage, required: true);
            if (messages is null || messages.Count == 0) return null;
            var replies = Strings(json, "replies", MaxReplies, MaxReply, required: false);
            if (replies is null) return null;
            if (!json.TryGetProperty("trigger", out var trigger) || trigger.ValueKind != JsonValueKind.Object) return null;
            if (!trigger.TryGetProperty("kind", out var kind) || kind.ValueKind != JsonValueKind.String) return null;
            var kindText = kind.GetString();
            if (kindText is not ("delay" or "scroll" or "exit")) return null;
            if (!trigger.TryGetProperty("value", out var value) || value.ValueKind != JsonValueKind.Number || !value.TryGetDouble(out var seconds) || double.IsNaN(seconds)) return null;
            BusymateOpenerCaps? caps = null;
            var followUpsWin = true;
            var badgeOnly = false;
            var sound = false;
            if (json.TryGetProperty("caps", out var rawCaps) && rawCaps.ValueKind == JsonValueKind.Object)
            {
                caps = new BusymateOpenerCaps(Cap(rawCaps, "per_visit", 1), Cap(rawCaps, "per_week", 3), Cap(rawCaps, "quiet_days", 7));
                followUpsWin = Bool(rawCaps, "followups_win", true);
                badgeOnly = Bool(rawCaps, "small_screen_badge_only", false);
                sound = Bool(rawCaps, "sound", false);
            }
            var test = Bool(json, "test", false);
            return new BusymateOpener(id, render, variant, messages, replies, new BusymateOpenerTrigger(kindText!, (int)Math.Min(Math.Max(seconds, 0), MaxTriggerSeconds)),
                screen, caps, followUpsWin, badgeOnly, test, sound);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string? IdOf(JsonElement json, string name, bool required, out bool ok)
    {
        ok = true;
        if (!json.TryGetProperty(name, out var value) || value.ValueKind == JsonValueKind.Null)
        {
            ok = !required;
            return null;
        }
        var text = value.ValueKind == JsonValueKind.String ? value.GetString() : null;
        if (text is null || !Id.IsMatch(text)) { ok = false; return null; }
        return text;
    }

    private static int Cap(JsonElement json, string name, int fallback)
    {
        if (json.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out var d) && !double.IsNaN(d) && !double.IsInfinity(d) && d >= 0)
            return (int)Math.Min(d, 100000);
        return fallback;
    }

    private static bool Bool(JsonElement json, string name, bool fallback) =>
        json.TryGetProperty(name, out var v) && (v.ValueKind == JsonValueKind.True || v.ValueKind == JsonValueKind.False) ? v.GetBoolean() : fallback;

    /// <summary>Control characters stripped, empty ones dropped; null when the list breaks the contract.</summary>
    private static List<string>? Strings(JsonElement json, string name, int maxCount, int maxLength, bool required)
    {
        if (!json.TryGetProperty(name, out var array) || array.ValueKind == JsonValueKind.Null) return required ? null : new List<string>();
        if (array.ValueKind != JsonValueKind.Array || array.GetArrayLength() > maxCount) return null;
        var list = new List<string>();
        foreach (var item in array.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.String) return null;
            var text = new string(item.GetString()!.Where(c => !char.IsControl(c)).ToArray()).Trim();
            if (text.Length > maxLength) return null;
            if (text.Length > 0) list.Add(text);
        }
        return list;
    }

    /// <summary>The 204 control-group header <c>x-opener-holdout: &lt;id&gt;.&lt;variant&gt;</c> (two uuids), or null.</summary>
    internal static (string Id, string Variant)? Holdout(string? header)
    {
        var parts = header?.Split('.');
        return parts is { Length: 2 } && parts.All(p => Uuid.IsMatch(p)) ? (parts[0], parts[1]) : null;
    }

    /// <summary>?a=&amp;p=&amp;l=&amp;r=&amp;s=&amp;n=[&amp;x=1][&amp;v=], percent-encoded.</summary>
    internal static string Query(string assistant, string screen, string locale, bool returning, string? visitor, bool testing = false, int visits = 1)
    {
        var items = new List<(string, string)>
        {
            ("a", assistant), ("p", PageKey(screen)), ("l", locale), ("r", returning ? "1" : "0"), ("s", Platform),
            ("n", Math.Min(Math.Max(visits, 1), 1000000).ToString(CultureInfo.InvariantCulture)),
        };
        if (testing) items.Add(("x", "1"));
        if (visitor is not null) items.Add(("v", visitor));
        return string.Join("&", items.Select(i => Uri.EscapeDataString(i.Item1) + "=" + Uri.EscapeDataString(i.Item2)));
    }

    internal static string PageKey(string screen) => screen.StartsWith('/') || screen.StartsWith("screen:", StringComparison.Ordinal) ? screen : "screen:" + screen;

    /// <summary>The event POST body; <c>variant_id</c> and <c>v</c> are left out when there is none.</summary>
    internal static string EventBody(string assistant, BusymateOpener opener, string? visitor, string name, int? replyIndex = null)
    {
        var map = new System.Collections.Generic.Dictionary<string, object?> { ["a"] = assistant, ["id"] = opener.Id };
        if (name != "held") map["render"] = opener.Render;
        if (opener.VariantId is not null) map["variant_id"] = opener.VariantId;
        if (visitor is not null) map["v"] = visitor;
        if (name is "tapped" or "replied") map["i"] = replyIndex ?? -1;
        if (opener.IsTest) map["x"] = 1;
        map["s"] = Platform;
        map["p"] = PageKey(opener.Screen);
        map["e"] = name == "replied" ? "tapped" : name;
        return JsonSerializer.Serialize(map);
    }

    /// <summary>A window narrower than this many device-independent pixels is a small screen (the web embed's breakpoint).</summary>
    internal const double SmallWindowWidth = 480;

    /// <summary>False when the Console asks for badge-only on small screens and the window is narrower than <see cref="SmallWindowWidth"/>. An unmeasured window (null) shows the bubbles.</summary>
    internal static bool ShowsBubbles(BusymateOpener opener, double? windowWidth) =>
        !opener.SmallScreenBadgeOnly || windowWidth is not { } width || width >= SmallWindowWidth;

    /// <summary>The chat URL's seeding items: <c>opener=&lt;id&gt;.&lt;render&gt;</c> and, for a quick reply, <c>reply=&lt;index&gt;</c>, plus <c>opener_surface=windows</c>.</summary>
    internal static List<(string, string)> SeedItems(BusymateOpener opener, int? replyIndex)
    {
        var list = new List<(string, string)> { ("opener", opener.Id + "." + opener.Render) };
        if (replyIndex is { } i) list.Add(("reply", i.ToString(CultureInfo.InvariantCulture)));
        if (opener.VariantId is not null) list.Add(("opener_variant", opener.VariantId));
        list.Add(("opener_page", PageKey(opener.Screen)));
        // Desktop SDKs pin channel=desktop_sdk, so the frame needs the surface to seed (POST /api/openers/v1/seed?s=).
        list.Add(("opener_surface", Platform));
        if (opener.IsTest) list.Add(("opener_test", "1"));
        return list;
    }

    /// <summary>Appends the items to a chat URL, replacing earlier ones of the same name.</summary>
    internal static string AppendQuery(string url, IEnumerable<(string, string)> items)
    {
        var builder = new UriBuilder(url);
        var names = new HashSet<string>(items.Select(i => i.Item1), StringComparer.Ordinal);
        var kept = (builder.Query.TrimStart('?')).Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Where(p => !names.Contains(Uri.UnescapeDataString(p.Split('=')[0])));
        var added = items.Select(i => Uri.EscapeDataString(i.Item1) + "=" + Uri.EscapeDataString(i.Item2));
        builder.Query = string.Join("&", kept.Concat(added));
        return builder.Uri.AbsoluteUri;
    }

    /// <summary>What is persisted per assistant: when openers were shown (last 7 days) and when one was last dismissed.</summary>
    internal sealed record CapsState(IReadOnlyList<long> ShownAt, long DismissedAt)
    {
        internal static readonly CapsState Empty = new(Array.Empty<long>(), 0);

        internal bool Allows(long now, BusymateOpenerCaps caps, int shownThisVisit)
        {
            if (shownThisVisit >= caps.PerVisit) return false;
            if (ShownAt.Count(t => now - t >= 0 && now - t < WeekMs) >= caps.PerWeek) return false;
            if (DismissedAt != 0 && now - DismissedAt >= 0 && now - DismissedAt < caps.QuietDaysAfterDismiss * DayMs) return false;
            return true;
        }

        internal CapsState Shown(long now) =>
            new(ShownAt.Where(t => now - t >= 0 && now - t < WeekMs).Append(now).TakeLast(50).ToList(), DismissedAt);

        internal CapsState Dismissed(long now) => this with { DismissedAt = now };

        internal string Encode() => "d=" + DismissedAt.ToString(CultureInfo.InvariantCulture) + ";s=" +
            string.Join(",", ShownAt.Select(t => t.ToString(CultureInfo.InvariantCulture)));

        internal static CapsState Decode(string? raw)
        {
            if (raw is null) return Empty;
            try
            {
                var parts = raw.Split(';');
                var dismissed = long.Parse(parts.First(p => p.StartsWith("d=", StringComparison.Ordinal)).Substring(2), CultureInfo.InvariantCulture);
                var shown = parts.First(p => p.StartsWith("s=", StringComparison.Ordinal)).Substring(2)
                    .Split(',', StringSplitOptions.RemoveEmptyEntries).Select(s => long.Parse(s, CultureInfo.InvariantCulture)).TakeLast(50).ToList();
                return new CapsState(shown, dismissed);
            }
            catch (Exception)
            {
                return Empty;
            }
        }
    }
}
