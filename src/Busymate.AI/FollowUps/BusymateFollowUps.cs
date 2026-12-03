// Busymate AI — follow-ups (unread badge + message bubble) and proactive openers for a WebView2 chat.
//
// Not part of the frozen wire. The chat frame already posts to `window.BusymateEvents` when it exists:
// this class defines it, at document creation, in the chat's own origins only:
//
//   page → app:  window.BusymateEvents.postMessage(string)  ==  chrome.webview.postMessage(string)
//   app → page:  PostWebMessageAsString('{"type":"support.chat.v1.open"}'), which the same script
//                re-dispatches as window.postMessage({type:"support.chat.v1.open"}, location.origin)
//
// The frozen identity bridge and the microphone adapter use JSON objects ({ch,data}) on the same WebView2
// channel; a plain string is never theirs, and theirs are never ours (the hub ignores strings).
// The app re-checks the sender's origin from WebView2's Source on every message and validates the schema.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Web.WebView2.Core;

namespace Busymate.AI;

/// <summary>Options for <see cref="BusymateFollowUps"/>.</summary>
public sealed class BusymateFollowUpsOptions
{
    /// <summary>Your assistant's slug on busymate.ai.</summary>
    public string Assistant { get; init; } = "";

    /// <summary>The chat address your WebView loads. Its origin answers the unread question. Default https://busymate.ai/chat/w/&lt;assistant&gt;.</summary>
    public string? ChatUrl { get; init; }

    /// <summary>Extra EXACT https origins that serve your chat (a mapped chat host). No wildcards.</summary>
    public IReadOnlyList<string> Origins { get; init; } = Array.Empty<string>();

    /// <summary>Proactive openers (default true; false opts out: no request, no timer, no state, no UI work).</summary>
    public bool Openers { get; init; } = true;

    /// <summary>How often an opener may show (the Console's limits win when it sends its own).</summary>
    public BusymateOpenerCaps OpenerCaps { get; init; } = new();

    /// <summary>Preview the workspace's Testing openers.</summary>
    public bool OpenersTesting { get; init; }

    /// <summary>Locale sent with the opener request (default the UI culture, for example en or pt-BR).</summary>
    public string? Locale { get; init; }

    /// <summary>Where the visitor token and the caps live (default <see cref="BusymateFileStore"/>).</summary>
    public IBusymateStore? Store { get; init; }

    /// <summary>Diagnostics. Never receives tokens or message text.</summary>
    public Action<string>? Log { get; init; }

    /// <summary>For tests: the HTTP handler.</summary>
    internal HttpMessageHandler? Handler { get; init; }
}

/// <summary>
/// Follow-ups and openers for one assistant. Create it on the UI thread; its events fire on that thread.
/// Hosts can bind their own UI to <see cref="Unread"/>, <see cref="Teaser"/>, <see cref="Opener"/> and
/// <see cref="Badge"/>, or use the ready-made launchers.
/// </summary>
public sealed class BusymateFollowUps : IDisposable
{
    /// <summary>The SDK version, sent as <c>X-Busymate-SDK: windows/&lt;version&gt;</c>.</summary>
    public const string SdkVersion = "1.1.0";

    private readonly BusymateFollowUpsOptions options;
    private readonly IBusymateStore store;
    private readonly HttpClient http;
    private readonly SynchronizationContext? ui;
    private readonly string chatOrigin;
    private readonly string chatUrl;
    private readonly IReadOnlyList<string> allowedOrigins;
    private readonly BusymateOpenerEngine? engine;
    private readonly CancellationTokenSource lifetime = new();
    private readonly Dictionary<string, int> screenVisits = new(StringComparer.Ordinal);
    private readonly List<CoreWebView2> attached = new();
    private BusymateUnread unread = BusymateUnread.None;
    private string? teaserDismissedKey;
    private BusymateOpener? opener;
    private int openerBadge;
    private double? windowWidth;
    private IReadOnlyList<(string, string)>? pendingSeed;
    private bool pageReady;
    private bool pendingOpen;
    private bool disposed;

    /// <summary>Creates follow-ups for <paramref name="options"/>.</summary>
    public BusymateFollowUps(BusymateFollowUpsOptions options)
    {
        this.options = options ?? throw new ArgumentNullException(nameof(options));
        if (!BusymateOrigins.IsAssistantSlug(options.Assistant)) throw new ArgumentException("Use a valid assistant slug.", nameof(options));
        chatUrl = options.ChatUrl ?? "https://busymate.ai/chat/w/" + options.Assistant;
        chatOrigin = BusymateOrigins.FromUri(chatUrl) ?? throw new ArgumentException("The chat URL must use https.", nameof(options));
        var origins = new List<string> { "https://busymate.ai", chatOrigin };
        origins.AddRange(BusymateOrigins.ForAssistant(options.Assistant, options.Origins));
        allowedOrigins = origins.Distinct(StringComparer.Ordinal).ToList().AsReadOnly();
        store = options.Store ?? new BusymateFileStore();
        http = BusymateHttp.CreateClient(options.Handler);
        ui = SynchronizationContext.Current;
        if (options.Openers) engine = new BusymateOpenerEngine(new Env(this), options.OpenerCaps);
    }

    /// <summary>What waits unseen in the chat.</summary>
    public BusymateUnread Unread => unread;

    /// <summary>The follow-up message bubble to show (preview of the newest message), or null. Dismissing it leaves the message unread.</summary>
    public BusymateUnread? Teaser => unread.HasUnread && unread.Preview is not null && TeaserKey(unread) != teaserDismissedKey ? unread : null;

    /// <summary>The opener whose bubbles to show, or null. With the Console's "small screens: badge only" on, it is null while the window is narrower than 480 px (<see cref="SetWindowWidth"/>); <see cref="Badge"/> still counts it.</summary>
    public BusymateOpener? Opener => opener is not null && BusymateOpenerRules.ShowsBubbles(opener, windowWidth) ? opener : null;

    /// <summary>Tells the SDK how wide the window with your launcher is (device-independent pixels, 96 dpi = 1.0). Call it again on every resize; the built-in launchers do it for you. Raises <see cref="OpenerChanged"/> when the bubbles appear or hide.</summary>
    public void SetWindowWidth(double width)
    {
        if (double.IsNaN(width) || double.IsInfinity(width) || width < 0 || windowWidth == width) return;
        var before = Opener;
        windowWidth = width;
        var after = Opener;
        if (!ReferenceEquals(before, after)) OpenerChanged?.Invoke(this, after);
    }

    /// <summary>The launcher badge: the unread count, or the opener's bubble count when larger.</summary>
    public BusymateUnread Badge => openerBadge > unread.Count ? new BusymateUnread(openerBadge, null, null) : unread;

    /// <summary>True when openers are on.</summary>
    public bool OpenersEnabled => engine is not null;

    /// <summary>The exact https origins the chat channel accepts.</summary>
    public IReadOnlyList<string> AllowedOrigins => allowedOrigins;

    /// <summary>Raised with every unread change (UI thread).</summary>
    public event EventHandler<BusymateUnread>? UnreadChanged;

    /// <summary>Raised when the follow-up bubble shows (a message) or hides (null).</summary>
    public event EventHandler<BusymateUnread?>? TeaserChanged;

    /// <summary>Raised when the opener to show changes (null hides it).</summary>
    public event EventHandler<BusymateOpener?>? OpenerChanged;

    /// <summary>Raised when the launcher badge changes.</summary>
    public event EventHandler<BusymateUnread>? BadgeChanged;

    /// <summary>Raised when the person asked to open the chat (badge, bubble, opener). Show your chat UI; call <see cref="BusymateChat.Navigate"/> if <see cref="HasPendingSeed"/>.</summary>
    public event EventHandler? OpenChatRequested;

    /// <summary>True after an opener tap until the next chat URL is built with <see cref="SeedChatUrl"/>.</summary>
    public bool HasPendingSeed => pendingSeed is not null || engine?.ControlPending == true;

    /// <summary>Installs the channel on a CoreWebView2 BEFORE its first navigation.</summary>
    public async Task AttachAsync(CoreWebView2 core)
    {
        if (core is null) throw new ArgumentNullException(nameof(core));
        if (disposed) throw new ObjectDisposedException(nameof(BusymateFollowUps));
        await core.AddScriptToExecuteOnDocumentCreatedAsync(Shim(allowedOrigins)).ConfigureAwait(true);
        core.WebMessageReceived += OnWebMessage;
        core.NavigationStarting += OnNavigationStarting;
        attached.Add(core);
        Log("Follow-ups attached" + (OpenersEnabled ? " (openers on)." : "."));
        _ = RefreshUnreadAsync();
    }

    /// <summary>Removes the handlers (the WebView is being disposed).</summary>
    public void Detach(CoreWebView2 core)
    {
        try
        {
            core.WebMessageReceived -= OnWebMessage;
            core.NavigationStarting -= OnNavigationStarting;
        }
        catch (Exception)
        {
            // Already closed.
        }
        attached.Remove(core);
    }

    /// <summary>
    /// Asks the server how many messages wait, without a WebView: <c>POST &lt;chat origin&gt;/api/chat/unread</c> with the
    /// stored visitor token. Runs by itself on attach and on <see cref="NotifyResume"/>; one small request, no polling.
    /// </summary>
    public async Task RefreshUnreadAsync()
    {
        if (disposed) return;
        var token = store.LoadToken(options.Assistant);
        if (token is null) return;
        var answer = await BusymateUnreadClient.AskAsync(http, chatOrigin, options.Assistant, token, SdkVersion, lifetime.Token).ConfigureAwait(false);
        if (answer is BusymateUnreadClient.Answer.Known known) Post(() => ApplyUnread(known.Unread));
    }

    /// <summary>The app returned to the foreground: refresh the badge.</summary>
    public void NotifyResume() => _ = RefreshUnreadAsync();

    /// <summary>The person opened the chat from the badge or bubble: clears the opener badge, asks the host to show the chat and tells the page to scroll to the newest message.</summary>
    public void OpenChat()
    {
        engine?.OnChatOpened();
        OpenChatRequested?.Invoke(this, EventArgs.Empty);
        if (pageReady) SendOpen();
        else pendingOpen = true;
    }

    /// <summary>The follow-up bubble was dismissed (the message stays unread).</summary>
    public void DismissTeaser()
    {
        if (unread.HasUnread) teaserDismissedKey = TeaserKey(unread);
        TeaserChanged?.Invoke(this, Teaser);
    }

    /// <summary>Tells the SDK which screen is showing (openers). Same key twice does nothing; an unknown key means no opener.</summary>
    public void SetScreen(string? key) => engine?.SetScreen(key);

    /// <summary>A bubble (<paramref name="replyIndex"/> null) or quick reply was tapped: records the event, consumes the opener and opens the chat.</summary>
    public void OpenOpener(int? replyIndex = null)
    {
        if (engine is null) return;
        var seed = engine.Tap(replyIndex);
        if (seed is not null) pendingSeed = seed;
        OpenChat();
    }

    /// <summary>The close (x) was tapped: records the event and starts the quiet period. The badge stays until the chat opens.</summary>
    public void DismissOpener() => engine?.Dismiss();

    /// <summary>Appends the seed of a tapped opener (<c>opener=&lt;id&gt;.&lt;render&gt;</c>, <c>reply=&lt;index&gt;</c>) to a chat URL, once, then forgets it. <see cref="BusymateChat.Navigate"/> does this for you.</summary>
    public Uri SeedChatUrl(Uri url)
    {
        if (url is null) throw new ArgumentNullException(nameof(url));
        var items = new List<(string, string)>();
        if (pendingSeed is not null) items.AddRange(pendingSeed);
        if (engine is not null) items.AddRange(engine.ControlSeed());
        pendingSeed = null;
        pageReady = false;
        return items.Count == 0 ? url : new Uri(BusymateOpenerRules.AppendQuery(url.AbsoluteUri, items));
    }

    /// <summary>Sign-out or another account: deletes the stored token, clears the badge and forgets opener state (the caps stay).</summary>
    public void Reset()
    {
        store.DeleteToken(options.Assistant);
        pendingSeed = null;
        teaserDismissedKey = null;
        engine?.Reset();
        ApplyUnread(BusymateUnread.None);
    }

    /// <summary>Stops everything.</summary>
    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        lifetime.Cancel();
        foreach (var core in attached.ToList()) Detach(core);
        http.Dispose();
        lifetime.Dispose();
    }

    // ---- page channel --------------------------------------------------------------------------------

    /// <summary>The document-created script: defines window.BusymateEvents on allowed origins (top document only).</summary>
    internal static string Shim(IReadOnlyList<string> origins)
    {
        var allowed = JsonSerializer.Serialize(origins);
        return "(function () {\n" +
               "  \"use strict\";\n" +
               "  var allowed = " + allowed + ";\n" +
               "  var origin;\n" +
               "  try { origin = String(self.origin); } catch (e) { return; }\n" +
               "  if (allowed.indexOf(origin) < 0) return;\n" +
               "  try { if (window !== window.top) return; } catch (e) { return; }\n" +
               "  var host = window.chrome && window.chrome.webview;\n" +
               "  if (!host || typeof host.postMessage !== \"function\" || window.BusymateEvents) return;\n" +
               "  var port = { postMessage: function (s) { host.postMessage(String(s)); } };\n" +
               "  try { Object.defineProperty(window, \"BusymateEvents\", { value: port, configurable: false, enumerable: false, writable: false }); } catch (e) { return; }\n" +
               "  host.addEventListener(\"message\", function (event) {\n" +
               "    var d = event && event.data;\n" +
               "    if (typeof d !== \"string\" || d.length > 1024) return;\n" +
               "    var m; try { m = JSON.parse(d); } catch (e) { return; }\n" +
               "    if (m && m.type === \"support.chat.v1.open\") window.postMessage({ type: \"support.chat.v1.open\" }, location.origin);\n" +
               "  });\n" +
               "})();\n";
    }

    private void OnNavigationStarting(object? sender, CoreWebView2NavigationStartingEventArgs e)
    {
        // A new document: it has not spoken yet, so an `open` waits for its first valid message.
        pageReady = false;
    }

    private void OnWebMessage(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        string? text;
        string? source;
        try
        {
            text = e.TryGetWebMessageAsString();
            source = e.Source;
        }
        catch (Exception)
        {
            return; // not a string: the identity bridge and the microphone adapter use objects
        }
        Handle(text, source);
    }

    /// <summary>One chat → app message from <paramref name="source"/> (the sender's document URI).</summary>
    internal void Handle(string? text, string? source)
    {
        if (disposed) return;
        var origin = BusymateOrigins.FromUri(source);
        if (origin is null || !allowedOrigins.Contains(origin)) return;
        if (BusymateMessages.Parse(text) is not { } message) return;
        pageReady = true;
        if (message.Kind == BusymateMessages.Kind.Identity)
        {
            store.SaveToken(options.Assistant, message.Token!);
            engine?.OnFollowUpChanged();
        }
        else ApplyUnread(message.Unread!);
        if (pendingOpen)
        {
            pendingOpen = false;
            SendOpen();
        }
    }

    private void SendOpen()
    {
        foreach (var core in attached.ToList())
        {
            try
            {
                var origin = BusymateOrigins.FromUri(core.Source);
                if (origin is not null && allowedOrigins.Contains(origin)) core.PostWebMessageAsString(BusymateMessages.OpenMessage);
            }
            catch (Exception)
            {
                // The WebView closed.
            }
        }
    }

    // ---- state ---------------------------------------------------------------------------------------

    private static string TeaserKey(BusymateUnread value) => value.At + "|" + value.Preview;

    private void ApplyUnread(BusymateUnread next)
    {
        var oldTeaser = Teaser;
        var oldBadge = Badge;
        if (next.Equals(unread)) return;
        unread = next;
        if (!next.HasUnread) teaserDismissedKey = null;
        UnreadChanged?.Invoke(this, unread);
        if (!Equals(oldTeaser, Teaser)) TeaserChanged?.Invoke(this, Teaser);
        if (!Equals(oldBadge, Badge)) BadgeChanged?.Invoke(this, Badge);
        engine?.OnFollowUpChanged();
    }

    private void Post(Action action)
    {
        if (disposed) return;
        if (ui is null) action();
        else ui.Post(_ => { if (!disposed) action(); }, null);
    }

    private void Log(string message)
    {
        try { options.Log?.Invoke(message); } catch (Exception) { /* diagnostics only */ }
    }

    private sealed class Env : BusymateOpenerEngine.IEnv
    {
        private readonly BusymateFollowUps owner;

        internal Env(BusymateFollowUps owner) => this.owner = owner;

        public long Now() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

        public Action PostDelayed(long delayMs, Action task)
        {
            var timer = new Timer(_ => owner.Post(task), null, delayMs, Timeout.Infinite);
            return () => timer.Dispose();
        }

        public void Fetch(string screen, string locale, string? etag, int visits, Action<BusymateOpenerClient.Fetch> done)
        {
            var token = owner.store.LoadToken(owner.options.Assistant);
            _ = Task.Run(async () =>
            {
                var result = await BusymateOpenerClient.FetchAsync(owner.http, owner.chatOrigin, owner.options.Assistant, screen, locale, token is not null, token, etag,
                    SdkVersion, owner.options.OpenersTesting, visits, owner.lifetime.Token).ConfigureAwait(false);
                owner.Post(() => done(result));
            });
        }

        public void SendEvent(BusymateOpener opener, string name, int? replyIndex)
        {
            var token = owner.store.LoadToken(owner.options.Assistant);
            var body = BusymateOpenerRules.EventBody(owner.options.Assistant, opener, token, name, replyIndex);
            _ = Task.Run(() => BusymateOpenerClient.PostEventAsync(owner.http, owner.chatOrigin, body, SdkVersion, owner.lifetime.Token));
        }

        public string? LoadCaps() => owner.store.LoadCaps(owner.options.Assistant);

        public void SaveCaps(string value) => owner.store.SaveCaps(owner.options.Assistant, value);

        public int RecordScreenVisit(string screen)
        {
            owner.screenVisits.TryGetValue(screen, out var n);
            owner.screenVisits[screen] = ++n;
            return n;
        }

        public string Locale()
        {
            var name = owner.options.Locale ?? CultureInfo.CurrentUICulture.Name;
            return name.Length == 0 ? "en" : name;
        }

        public bool FollowUpActive() => owner.unread.HasUnread;

        public void Publish(BusymateOpener? opener, int badge)
        {
            var oldBadge = owner.Badge;
            owner.opener = opener;
            owner.openerBadge = badge;
            owner.OpenerChanged?.Invoke(owner, owner.Opener);
            if (!Equals(oldBadge, owner.Badge)) owner.BadgeChanged?.Invoke(owner, owner.Badge);
        }
    }
}
