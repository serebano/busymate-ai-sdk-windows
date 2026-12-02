using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Busymate.AI.Tests;

public class BusymateOpenerEngineTests
{
    private sealed class Env : BusymateOpenerEngine.IEnv
    {
        public long Clock = 1_000_000_000_000;
        public readonly List<(string Screen, string? Etag, Action<BusymateOpenerClient.Fetch> Done)> Fetches = new();
        public readonly List<(long At, Action Task, bool Live)> Timers = new();
        public readonly List<string> Events = new();
        public string? Caps;
        public bool FollowUp;
        public BusymateOpener? Shown;
        public int Badge;
        public int Publishes;
        public readonly Dictionary<string, int> Visits = new();

        public long Now() => Clock;
        public Action PostDelayed(long delayMs, Action task)
        {
            var index = Timers.Count;
            Timers.Add((delayMs, task, true));
            return () => Timers[index] = Timers[index] with { Live = false };
        }
        public void Fetch(string screen, string locale, string? etag, int visits, Action<BusymateOpenerClient.Fetch> done) => Fetches.Add((screen, etag, done));
        public void SendEvent(BusymateOpener opener, string name, int? replyIndex) => Events.Add(name + (replyIndex is { } i ? ":" + i : ""));
        public string? LoadCaps() => Caps;
        public void SaveCaps(string value) => Caps = value;
        public int RecordScreenVisit(string screen) { Visits.TryGetValue(screen, out var n); return Visits[screen] = n + 1; }
        public string Locale() => "en";
        public bool FollowUpActive() => FollowUp;
        public void Publish(BusymateOpener? opener, int badge) { Shown = opener; Badge = badge; Publishes++; }
    }

    private static BusymateOpener Opener(string id = "op1", int delay = 0, BusymateOpenerCaps? caps = null, bool win = true) =>
        new(id, "r1", null, new[] { "Hello", "World" }, new[] { "Yes" }, new BusymateOpenerTrigger("delay", delay), "Plans", caps, win);

    private static BusymateOpenerClient.Fetch Got(BusymateOpener o, bool cacheable = true) => new BusymateOpenerClient.Fetch.Got(o, "\"e1\"", cacheable);

    [Fact]
    public void ShowsOnTheScreenAndCountsIt()
    {
        var env = new Env();
        var engine = new BusymateOpenerEngine(env, new BusymateOpenerCaps());
        engine.SetScreen("Plans");
        Assert.Single(env.Fetches);
        env.Fetches[0].Done(Got(Opener()));
        Assert.Equal("op1", env.Shown!.Id);
        Assert.Equal(2, env.Badge);
        Assert.Equal(new[] { "shown" }, env.Events);
        Assert.NotNull(env.Caps);
    }

    [Fact]
    public void NoFetchWithoutAValidScreen()
    {
        var env = new Env();
        var engine = new BusymateOpenerEngine(env, new BusymateOpenerCaps());
        engine.SetScreen("bad<>");
        engine.SetScreen(null);
        Assert.Empty(env.Fetches);
    }

    [Fact]
    public void SameScreenTwiceDoesNothingAndANewOneHidesTheOld()
    {
        var env = new Env();
        var engine = new BusymateOpenerEngine(env, new BusymateOpenerCaps());
        engine.SetScreen("Plans");
        engine.SetScreen("Plans");
        Assert.Single(env.Fetches);
        env.Fetches[0].Done(Got(Opener()));
        engine.SetScreen("Checkout");
        Assert.Null(env.Shown);
        Assert.Equal(0, env.Badge);
        Assert.Equal(2, env.Fetches.Count);
    }

    [Fact]
    public void StaleAnswerFromAnOldScreenIsIgnored()
    {
        var env = new Env();
        var engine = new BusymateOpenerEngine(env, new BusymateOpenerCaps());
        engine.SetScreen("Plans");
        engine.SetScreen("Checkout");
        env.Fetches[0].Done(Got(Opener()));
        Assert.Null(env.Shown);
    }

    [Fact]
    public void DelayWaitsAndAScreenChangeCancelsTheTimer()
    {
        var env = new Env();
        var engine = new BusymateOpenerEngine(env, new BusymateOpenerCaps());
        engine.SetScreen("Plans");
        env.Fetches[0].Done(Got(Opener(delay: 8)));
        Assert.Null(env.Shown);
        Assert.Equal(8000, env.Timers[0].At);
        env.Timers[0].Task();
        Assert.NotNull(env.Shown);

        var env2 = new Env();
        var engine2 = new BusymateOpenerEngine(env2, new BusymateOpenerCaps());
        engine2.SetScreen("Plans");
        env2.Fetches[0].Done(Got(Opener(delay: 8)));
        engine2.SetScreen("Other");
        Assert.False(env2.Timers[0].Live);
        env2.Timers[0].Task(); // even if it fires, the generation moved on
        Assert.Null(env2.Shown);
    }

    [Fact]
    public void FollowUpWinsThenTheOpenerShowsWhenNothingIsUnread()
    {
        var env = new Env { FollowUp = true };
        var engine = new BusymateOpenerEngine(env, new BusymateOpenerCaps());
        engine.SetScreen("Plans");
        env.Fetches[0].Done(Got(Opener()));
        Assert.Null(env.Shown);
        Assert.Empty(env.Events); // not shown, not counted
        Assert.Null(env.Caps);
        env.FollowUp = false;
        engine.OnFollowUpChanged();
        Assert.NotNull(env.Shown);
        Assert.Equal(new[] { "shown" }, env.Events);
    }

    [Fact]
    public void FollowUpsWinFalseShowsAnyway()
    {
        var env = new Env { FollowUp = true };
        var engine = new BusymateOpenerEngine(env, new BusymateOpenerCaps());
        engine.SetScreen("Plans");
        env.Fetches[0].Done(Got(Opener(win: false)));
        Assert.NotNull(env.Shown);
    }

    [Fact]
    public void CapsHoldOneOpenerPerVisitAndTheConsoleCapsWin()
    {
        var env = new Env();
        var engine = new BusymateOpenerEngine(env, new BusymateOpenerCaps());
        engine.SetScreen("Plans");
        env.Fetches[0].Done(Got(Opener("a")));
        engine.OnChatOpened();
        engine.SetScreen("Checkout");
        env.Fetches[1].Done(Got(Opener("b")));
        Assert.Null(env.Shown); // one per visit

        var env2 = new Env();
        var engine2 = new BusymateOpenerEngine(env2, new BusymateOpenerCaps());
        engine2.SetScreen("Plans");
        env2.Fetches[0].Done(Got(Opener("a", caps: new BusymateOpenerCaps(2, 3, 7))));
        engine2.OnChatOpened();
        engine2.SetScreen("Checkout");
        env2.Fetches[1].Done(Got(Opener("b", caps: new BusymateOpenerCaps(2, 3, 7))));
        Assert.Equal("b", env2.Shown!.Id);
    }

    [Fact]
    public void DismissStartsTheQuietPeriodAndKeepsTheBadge()
    {
        var env = new Env();
        var engine = new BusymateOpenerEngine(env, new BusymateOpenerCaps());
        engine.SetScreen("Plans");
        env.Fetches[0].Done(Got(Opener()));
        engine.Dismiss();
        Assert.Null(env.Shown);
        Assert.Equal(2, env.Badge);
        Assert.Equal(new[] { "shown", "dismissed" }, env.Events);
        var caps = BusymateOpenerRules.CapsState.Decode(env.Caps);
        Assert.NotEqual(0, caps.DismissedAt);
        // The quiet period blocks a fresh engine (a later launch) sharing the stored caps.
        var again = new BusymateOpenerEngine(env, new BusymateOpenerCaps());
        again.SetScreen("Plans");
        env.Fetches[1].Done(Got(Opener("c")));
        Assert.Null(env.Shown);
        engine.OnChatOpened();
        Assert.Equal(0, env.Badge);
    }

    [Fact]
    public void TapRecordsTheEventConsumesAndSeeds()
    {
        var env = new Env();
        var engine = new BusymateOpenerEngine(env, new BusymateOpenerCaps());
        engine.SetScreen("Plans");
        env.Fetches[0].Done(Got(Opener()));
        var seed = engine.Tap(0)!;
        Assert.Contains(("opener", "op1.r1"), seed);
        Assert.Contains(("reply", "0"), seed);
        Assert.Equal(new[] { "shown", "tapped:0" }, env.Events);
        Assert.Null(engine.Tap(null)); // consumed
        Assert.Null(env.Shown);
    }

    [Fact]
    public void ReplyIndexOutOfRangeIsABubbleTap()
    {
        var env = new Env();
        var engine = new BusymateOpenerEngine(env, new BusymateOpenerCaps());
        engine.SetScreen("Plans");
        env.Fetches[0].Done(Got(Opener()));
        var seed = engine.Tap(9)!;
        Assert.DoesNotContain(seed, i => i.Item1 == "reply");
    }

    [Fact]
    public void ANoneAnswerShowsNothingAndEachScreenVisitAsksOnce()
    {
        var env = new Env();
        var engine = new BusymateOpenerEngine(env, new BusymateOpenerCaps(1, 99, 7));
        engine.SetScreen("Plans");
        env.Fetches[0].Done(new BusymateOpenerClient.Fetch.None());
        engine.SetScreen("Other");
        env.Fetches[1].Done(new BusymateOpenerClient.Fetch.None());
        Assert.Null(env.Shown);
        Assert.Equal(2, env.Fetches.Count);
        Assert.Equal(new[] { "Plans", "Other" }, env.Fetches.Select(f => f.Screen).ToArray());
    }

    [Fact]
    public void PrivateAnswersAreNeverCached()
    {
        var env = new Env();
        var engine = new BusymateOpenerEngine(env, new BusymateOpenerCaps(5, 5, 7));
        engine.SetScreen("Plans");
        env.Fetches[0].Done(Got(Opener(), cacheable: false));
        // Nothing reusable is held: re-entering asks the server again (the visit count differs, so also a new key).
        engine.OnChatOpened();
        engine.SetScreen("X");
        engine.SetScreen("Plans");
        Assert.True(env.Fetches.Count >= 3);
    }

    [Fact]
    public void HeldControlGroupReportsAndSeedsOnce()
    {
        var env = new Env();
        var engine = new BusymateOpenerEngine(env, new BusymateOpenerCaps());
        engine.SetScreen("Plans");
        var control = new BusymateOpener("11111111-2222-3333-4444-555555555555", "", "aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee", Array.Empty<string>(), Array.Empty<string>(), new BusymateOpenerTrigger("delay", 0), "Plans");
        env.Fetches[0].Done(new BusymateOpenerClient.Fetch.Held(control));
        Assert.Null(env.Shown);
        Assert.Equal(new[] { "held" }, env.Events);
        Assert.True(engine.ControlPending);
        var seed = engine.ControlSeed();
        Assert.Equal("opener_held", seed[0].Item1);
        Assert.Empty(engine.ControlSeed());
    }

    [Fact]
    public void ResetForgetsMemoryButNotCaps()
    {
        var env = new Env();
        var engine = new BusymateOpenerEngine(env, new BusymateOpenerCaps());
        engine.SetScreen("Plans");
        env.Fetches[0].Done(Got(Opener()));
        engine.Reset();
        Assert.Null(env.Shown);
        Assert.Equal("", engine.CurrentScreen);
        Assert.NotNull(env.Caps);
    }
}
