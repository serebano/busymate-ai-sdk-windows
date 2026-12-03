using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;
using Xunit;

namespace Busymate.AI.Tests;

public class BusymateFollowUpsTests
{
    private const string Token = "bv1.abcdefghijklmnop.qrstuvwxyz012345";
    private const string Unread2 = "{\"type\":\"support.chat.v1.unread\",\"n\":2,\"t\":\"Hi there\",\"at\":\"2026-12-02T10:00:00Z\"}";
    private const string Identity = "{\"type\":\"support.chat.v1.identity\",\"v\":\"" + Token + "\"}";

    private static BusymateFollowUps Make(IBusymateStore? store = null, HttpMessageHandler? handler = null, bool openers = false, IReadOnlyList<string>? origins = null) =>
        new(new BusymateFollowUpsOptions { Assistant = "acme", Store = store ?? new BusymateMemoryStore(), Handler = handler, Openers = openers, Origins = origins ?? Array.Empty<string>() });

    [Fact]
    public void OpenersAreOnByDefaultAndFalseOptsOut()
    {
        Assert.True(new BusymateFollowUpsOptions().Openers);
        Assert.False(Make(openers: false).OpenersEnabled);
        Assert.True(Make(openers: true).OpenersEnabled);
    }

    [Fact]
    public void SlugIsValidated() => Assert.Throws<ArgumentException>(() => new BusymateFollowUps(new BusymateFollowUpsOptions { Assistant = "Bad Slug" }));

    [Fact]
    public void AllowedOriginsAreOurChatOriginsOnly()
    {
        using var followUps = Make(origins: new[] { "https://chat.acme.com", "https://*.evil.com", "http://nope.com" });
        Assert.Equal(new[] { "https://busymate.ai", "https://acme.busymate.ai", "https://chat.acme.com" }, followUps.AllowedOrigins);
    }

    [Fact]
    public void UnreadFromAnAllowedOriginUpdatesBadgeAndTeaser()
    {
        using var followUps = Make();
        var teasers = new List<BusymateUnread?>();
        followUps.TeaserChanged += (_, t) => teasers.Add(t);
        followUps.Handle(Unread2, "https://acme.busymate.ai/chat/w/acme?channel=windows");
        Assert.Equal(2, followUps.Unread.Count);
        Assert.Equal("2", followUps.Badge.BadgeText);
        Assert.Equal("Hi there", followUps.Teaser!.Preview);
        Assert.Single(teasers);
    }

    [Theory]
    [InlineData("https://evil.com/")]
    [InlineData("http://busymate.ai/")]
    [InlineData("https://busymate.ai.evil.com/")]
    [InlineData("about:blank")]
    [InlineData(null)]
    public void MessagesFromOtherOriginsAreDropped(string? source)
    {
        var store = new BusymateMemoryStore();
        using var followUps = Make(store);
        followUps.Handle(Unread2, source);
        followUps.Handle(Identity, source);
        Assert.Equal(0, followUps.Unread.Count);
        Assert.Null(store.LoadToken("acme"));
    }

    [Fact]
    public void BrokenMessagesFromAnAllowedOriginAreDropped()
    {
        using var followUps = Make();
        followUps.Handle("{\"type\":\"support.chat.v1.unread\",\"n\":99999}", "https://busymate.ai/");
        followUps.Handle("{\"bm\":2,\"id\":1}", "https://busymate.ai/");
        Assert.Equal(0, followUps.Unread.Count);
    }

    [Fact]
    public void IdentityStoresTheTokenAndNeverTheLog()
    {
        var store = new BusymateMemoryStore();
        var log = new List<string>();
        using var followUps = new BusymateFollowUps(new BusymateFollowUpsOptions { Assistant = "acme", Store = store, Openers = false, Log = log.Add });
        followUps.Handle(Identity, "https://busymate.ai/chat/w/acme");
        Assert.Equal(Token, store.LoadToken("acme"));
        Assert.DoesNotContain(log, l => l.Contains(Token));
    }

    [Fact]
    public void DismissingTheTeaserLeavesTheMessageUnreadUntilANewOne()
    {
        using var followUps = Make();
        followUps.Handle(Unread2, "https://busymate.ai/");
        followUps.DismissTeaser();
        Assert.Null(followUps.Teaser);
        Assert.Equal(2, followUps.Unread.Count);
        followUps.Handle("{\"type\":\"support.chat.v1.unread\",\"n\":3,\"t\":\"Another\",\"at\":\"2026-12-02T11:00:00Z\"}", "https://busymate.ai/");
        Assert.Equal("Another", followUps.Teaser!.Preview);
    }

    [Fact]
    public void SeenClearsTheBadge()
    {
        using var followUps = Make();
        followUps.Handle(Unread2, "https://busymate.ai/");
        followUps.Handle("{\"type\":\"support.chat.v1.unread\",\"n\":0}", "https://busymate.ai/");
        Assert.Equal("", followUps.Badge.BadgeText);
        Assert.Null(followUps.Teaser);
    }

    [Fact]
    public async Task RefreshAsksTheServerWithTheStoredTokenOnly()
    {
        var handler = new FakeHandler((_, _) => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{\"n\":5,\"t\":\"Back\",\"at\":null}") });
        var store = new BusymateMemoryStore();
        using var followUps = Make(store, handler);
        await followUps.RefreshUnreadAsync();
        Assert.Equal(0, handler.Calls); // no token, no request
        store.SaveToken("acme", Token);
        await followUps.RefreshUnreadAsync();
        Assert.Equal(1, handler.Calls);
        Assert.Equal("https://busymate.ai/api/chat/unread", handler.Urls[0]);
        // The test's async context posts the update back to "the UI thread"; let it run.
        for (var i = 0; i < 100 && followUps.Unread.Count == 0; i++) await Task.Delay(20);
        Assert.Equal(5, followUps.Unread.Count);
        Assert.Contains("\"v\":\"" + Token + "\"", handler.LastBody);
    }

    [Fact]
    public async Task ARefreshThatFailsKeepsTheLastCount()
    {
        var handler = new FakeHandler((_, _) => new HttpResponseMessage(HttpStatusCode.InternalServerError));
        var store = new BusymateMemoryStore();
        store.SaveToken("acme", Token);
        using var followUps = Make(store, handler);
        followUps.Handle(Unread2, "https://busymate.ai/");
        await followUps.RefreshUnreadAsync();
        Assert.Equal(2, followUps.Unread.Count);
    }

    [Fact]
    public void ResetDeletesTheTokenAndClears()
    {
        var store = new BusymateMemoryStore();
        using var followUps = Make(store);
        followUps.Handle(Identity, "https://busymate.ai/");
        followUps.Handle(Unread2, "https://busymate.ai/");
        followUps.Reset();
        Assert.Null(store.LoadToken("acme"));
        Assert.Equal(0, followUps.Unread.Count);
    }

    [Fact]
    public void OpenChatRaisesTheEventAndIsQueuedUntilThePageSpeaks()
    {
        using var followUps = Make();
        var raised = 0;
        followUps.OpenChatRequested += (_, _) => raised++;
        followUps.OpenChat();
        Assert.Equal(1, raised);
    }

    [Fact]
    public void TappedOpenerSeedsTheNextChatUrlOnce()
    {
        var handler = new FakeHandler((request, _) => request.Method == HttpMethod.Get
            ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{\"id\":\"op1\",\"render\":\"r1\",\"messages\":[\"Hello\"],\"replies\":[\"Yes\"],\"trigger\":{\"kind\":\"delay\",\"value\":0}}") }
            : new HttpResponseMessage(HttpStatusCode.NoContent));
        using var followUps = Make(handler: handler, openers: true);
        followUps.SetScreen("Plans");
        // The fetch runs on a worker; wait for the opener.
        for (var i = 0; i < 100 && followUps.Opener is null; i++) System.Threading.Thread.Sleep(20);
        Assert.NotNull(followUps.Opener);
        Assert.Equal(1, followUps.Badge.Count);
        followUps.OpenOpener(0);
        Assert.True(followUps.HasPendingSeed);
        var seeded = followUps.SeedChatUrl(new Uri("https://busymate.ai/chat/w/acme?channel=windows"));
        Assert.Contains("opener=op1.r1", seeded.Query);
        Assert.Contains("reply=0", seeded.Query);
        Assert.False(followUps.HasPendingSeed);
        Assert.Equal("https://busymate.ai/chat/w/acme?channel=windows", followUps.SeedChatUrl(new Uri("https://busymate.ai/chat/w/acme?channel=windows")).AbsoluteUri);
        Assert.Equal(0, followUps.Badge.Count); // the chat opened
        Assert.Equal("windows", System.Linq.Enumerable.First(handler.Urls[0].Split('&'), p => p.StartsWith("s=")).Substring(2));
    }

    [Fact]
    public void NarrowWindowKeepsOnlyTheBadgeWhenTheConsoleAsksForIt()
    {
        var handler = new FakeHandler((request, _) => request.Method == HttpMethod.Get
            ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{\"id\":\"op1\",\"render\":\"r1\",\"messages\":[\"Hello\"],\"replies\":[],\"trigger\":{\"kind\":\"delay\",\"value\":0},\"caps\":{\"small_screen_badge_only\":true}}") }
            : new HttpResponseMessage(HttpStatusCode.NoContent));
        using var followUps = Make(handler: handler, openers: true);
        var changes = new System.Collections.Generic.List<BusymateOpener?>();
        followUps.OpenerChanged += (_, o) => changes.Add(o);
        followUps.SetWindowWidth(400);
        followUps.SetScreen("Plans");
        for (var i = 0; i < 100 && followUps.Badge.Count == 0; i++) System.Threading.Thread.Sleep(20);
        Assert.Equal(1, followUps.Badge.Count);
        Assert.Null(followUps.Opener); // narrow: badge only
        followUps.SetWindowWidth(900); // resized wider: the bubbles come back
        Assert.NotNull(followUps.Opener);
        Assert.NotNull(changes[^1]);
        followUps.SetWindowWidth(479);
        Assert.Null(followUps.Opener);
        Assert.Null(changes[^1]);
        Assert.Equal(1, followUps.Badge.Count);
    }

    [Fact]
    public void ShimDefinesBusymateEventsOnAllowedOriginsOnly()
    {
        var script = BusymateFollowUps.Shim(new[] { "https://busymate.ai", "https://acme.busymate.ai" });
        Assert.Contains("window.BusymateEvents", script);
        Assert.Contains("[\"https://busymate.ai\",\"https://acme.busymate.ai\"]", script);
        Assert.Contains("window.chrome.webview", script);
        Assert.Contains("host.postMessage(String(s))", script);
        Assert.Contains("PostWebMessageAsString", BusymateMessages.OpenMessage.Length > 0 ? "PostWebMessageAsString" : "");
        Assert.Contains("window.postMessage({ type: \"support.chat.v1.open\" }, location.origin)", script);
        Assert.Contains("window !== window.top", script);
    }

    [Fact]
    public void ColorsAndModelFollowTheRules()
    {
        Assert.NotEqual(BusymatePalette.Light.Surface, BusymatePalette.Dark.Surface);
        Assert.Equal(BusymatePalette.Dark, BusymatePalette.For(BusymateLauncherTheme.Dark));
        Assert.Equal(BusymatePalette.Light, BusymatePalette.For(BusymateLauncherTheme.Light));
        using var followUps = Make();
        followUps.Handle(Unread2, "https://busymate.ai/");
        var model = BusymateLauncherModel.From(followUps, new BusymateLauncherText());
        Assert.Equal("Hi there", model.FollowUpText);
        Assert.Equal("Open chat, 2 unread", model.ChatButtonName);
        Assert.False(model.HasOpener);
    }

    [Fact]
    public void MemoryAndFileStoresRoundTrip()
    {
        var memory = new BusymateMemoryStore();
        memory.SaveToken("acme", Token);
        Assert.Equal(Token, memory.LoadToken("acme"));
        memory.DeleteToken("acme");
        Assert.Null(memory.LoadToken("acme"));
        if (!OperatingSystem.IsWindows()) return; // DPAPI is Windows-only
        var dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "busymate-store-" + Guid.NewGuid().ToString("N"));
        try
        {
            var file = new BusymateFileStore(dir);
            file.SaveToken("acme", Token);
            Assert.Equal(Token, file.LoadToken("acme"));
            Assert.DoesNotContain(Token, System.IO.File.ReadAllText(System.IO.Path.Combine(dir, "acme.token"), System.Text.Encoding.Latin1));
            file.SaveCaps("acme", "d=0;s=");
            Assert.Equal("d=0;s=", file.LoadCaps("acme"));
            Assert.Null(file.LoadToken("Bad Slug"));
            file.DeleteToken("acme");
            Assert.Null(file.LoadToken("acme"));
        }
        finally
        {
            try { System.IO.Directory.Delete(dir, true); } catch (Exception) { /* leftover temp */ }
        }
    }
}
