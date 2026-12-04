// Busymate AI — which opener shows when, as one small state machine on the UI thread (no UI types).
//
// The host creates it only when openers are on. It never touches the network or a timer by itself:
// every effect goes through IEnv, which the tests replace.

using System;
using System.Collections.Generic;

namespace Busymate.AI;

internal sealed class BusymateOpenerEngine
{
    internal interface IEnv
    {
        /// <summary>Wall-clock milliseconds (for the persisted caps).</summary>
        long Now();

        /// <summary>Runs <paramref name="task"/> on the UI thread after <paramref name="delayMs"/>; the result cancels it.</summary>
        Action PostDelayed(long delayMs, Action task);

        /// <summary>Asks the server (off the UI thread) and calls <paramref name="done"/> on the UI thread.</summary>
        void Fetch(string screen, string locale, string? etag, int visits, Action<BusymateOpenerClient.Fetch> done);

        /// <summary>Fire and forget; <paramref name="name"/> is held, shown, tapped, replied or dismissed.</summary>
        void SendEvent(BusymateOpener opener, string name, int? replyIndex);

        string? LoadCaps();
        void SaveCaps(string value);
        int RecordScreenVisit(string screen);
        string Locale();

        /// <summary>True while an unread follow-up (count or teaser) is on screen or waiting: it wins.</summary>
        bool FollowUpActive();

        /// <summary>The opener to draw (null: none) and the number its badge adds. Called only when one of them changed.</summary>
        void Publish(BusymateOpener? opener, int badge);
    }

    /// <summary>A fetched answer (also "none") is reused this long before the server is asked again.</summary>
    internal const long FreshMs = 5L * 60 * 1000;

    private sealed record Cached(BusymateOpener? Opener, string? Etag, long At);

    private readonly IEnv env;
    private readonly BusymateOpenerCaps caps;
    private readonly Dictionary<string, Cached> cache = new(StringComparer.Ordinal);
    private readonly HashSet<string> consumed = new(StringComparer.Ordinal);
    private BusymateOpener? heldControl;
    private string screen = "";
    private int generation;
    private int visits = 1;
    private Action? cancelTimer;
    private BusymateOpener? presented;
    private BusymateOpener? held;
    private int shownThisVisit;
    private int badge;
    private BusymateOpenerRules.CapsState? capsState;
    private (BusymateOpener?, int) lastPublished = (null, 0);

    internal BusymateOpenerEngine(IEnv env, BusymateOpenerCaps caps)
    {
        this.env = env;
        this.caps = caps;
    }

    /// <summary>The key the host reported ("" when none or dropped).</summary>
    /// <summary>True when a control-group seed waits for the next chat URL.</summary>
    internal bool ControlPending => heldControl is not null;

    internal string CurrentScreen => screen;

    /// <summary>The opener showing now, or null.</summary>
    internal BusymateOpener? Presented => presented;

    /// <summary>The number the opener adds to the badge.</summary>
    internal int Badge => badge;

    /// <summary>Seeds for a control-group (held) visit, once.</summary>
    internal List<(string, string)> ControlSeed()
    {
        var control = heldControl;
        if (control is null) return new List<(string, string)>();
        heldControl = null;
        var list = new List<(string, string)>
        {
            ("opener_held", control.Id + "." + control.VariantId),
            ("opener_page", BusymateOpenerRules.PageKey(control.Screen)),
        };
        if (control.IsTest) list.Add(("opener_test", "1"));
        return list;
    }

    internal void SetScreen(string? raw)
    {
        var key = BusymateOpenerRules.NormaliseScreen(raw);
        if (key == screen) return;
        screen = key;
        generation++;
        cancelTimer?.Invoke();
        cancelTimer = null;
        held = null;
        if (presented is not null)
        {
            presented = null;
            badge = 0;
            Publish();
        }
        if (key.Length == 0) return;
        visits = env.RecordScreenVisit(key);
        Load(key, generation);
    }

    private void Load(string key, int gen)
    {
        var locale = env.Locale();
        var cacheKey = key + "|" + locale + "|" + visits;
        cache.TryGetValue(cacheKey, out var cached);
        if (cached is not null && env.Now() - cached.At >= 0 && env.Now() - cached.At < FreshMs)
        {
            Arrive(cached.Opener, gen);
            return;
        }
        if (cache.Count >= 32) cache.Clear();
        env.Fetch(key, locale, cached?.Etag, visits, result =>
        {
            if (gen != generation) return;
            switch (result)
            {
                case BusymateOpenerClient.Fetch.Held h:
                    heldControl = h.Opener;
                    env.SendEvent(h.Opener, "held", null);
                    break;
                case BusymateOpenerClient.Fetch.Got g:
                    if (g.Cacheable) cache[cacheKey] = new Cached(g.Opener, g.Etag, env.Now()); else cache.Remove(cacheKey);
                    Arrive(g.Opener, gen);
                    break;
                case BusymateOpenerClient.Fetch.UncachedNone:
                    cache.Remove(cacheKey);
                    Arrive(null, gen);
                    break;
                case BusymateOpenerClient.Fetch.NotModified:
                    if (cached is not null)
                    {
                        cache[cacheKey] = cached with { At = env.Now() };
                        Arrive(cached.Opener, gen);
                    }
                    break;
                default:
                    cache[cacheKey] = new Cached(null, null, env.Now());
                    Arrive(null, gen);
                    break;
            }
        });
    }

    private void Arrive(BusymateOpener? opener, int gen)
    {
        if (opener is null) return;
        // delay waits; scroll and exit have no desktop signal, so they show at once.
        var delayMs = opener.Trigger.Kind == "delay" ? opener.Trigger.Value * 1000L : 0L;
        if (delayMs > 0)
            cancelTimer = env.PostDelayed(delayMs, () =>
            {
                cancelTimer = null;
                if (gen == generation) TryPresent(opener);
            });
        else TryPresent(opener);
    }

    private BusymateOpenerRules.CapsState Caps() => capsState ??= BusymateOpenerRules.CapsState.Decode(env.LoadCaps());

    private void TryPresent(BusymateOpener opener)
    {
        if (consumed.Contains(opener.Id) || presented is not null) return;
        var now = env.Now();
        var state = Caps();
        if (!state.Allows(now, opener.Caps ?? caps, shownThisVisit)) return;
        if (opener.FollowUpsWin && env.FollowUpActive())
        {
            held = opener; // follow-up wins: not shown, not counted
            return;
        }
        held = null;
        var next = state.Shown(now);
        capsState = next;
        env.SaveCaps(next.Encode());
        shownThisVisit++;
        presented = opener;
        badge = opener.Messages.Count;
        env.SendEvent(opener, "shown", null);
        Publish();
    }

    /// <summary>The follow-up state changed: a held opener shows once nothing unread is left.</summary>
    internal void OnFollowUpChanged()
    {
        var waiting = held;
        if (waiting is null) return;
        if (!env.FollowUpActive())
        {
            held = null;
            TryPresent(waiting);
        }
    }

    /// <summary>The person dismissed (x): the bubbles go, the badge stays until the chat opens.</summary>
    internal void Dismiss()
    {
        var opener = presented;
        if (opener is null) return;
        presented = null;
        consumed.Add(opener.Id);
        var next = Caps().Dismissed(env.Now());
        capsState = next;
        env.SaveCaps(next.Encode());
        env.SendEvent(opener, "dismissed", null);
        Publish();
    }

    /// <summary>
    /// The person tapped the bubble (<paramref name="replyIndex"/> null) or a quick reply. Records the event, consumes the
    /// opener and returns what to seed the chat URL with; null when no opener is showing.
    /// </summary>
    internal List<(string, string)>? Tap(int? replyIndex)
    {
        var opener = presented;
        if (opener is null) return null;
        int? reply = replyIndex is { } i && i >= 0 && i < opener.QuickReplies.Count ? i : null;
        presented = null;
        consumed.Add(opener.Id);
        env.SendEvent(opener, "tapped", reply);
        Publish();
        return BusymateOpenerRules.SeedItems(opener, reply);
    }

    /// <summary>The chat opened: the badge this opener added clears; a bubble still showing is consumed.</summary>
    internal void OnChatOpened()
    {
        var opener = presented;
        if (opener is not null)
        {
            presented = null;
            consumed.Add(opener.Id);
        }
        held = null;
        if (opener is not null || badge != 0)
        {
            badge = 0;
            Publish();
        }
    }

    /// <summary>Sign-out or another assistant: forget everything in memory (the persisted caps stay).</summary>
    internal void Reset()
    {
        generation++;
        cancelTimer?.Invoke();
        cancelTimer = null;
        screen = "";
        heldControl = null;
        held = null;
        presented = null;
        badge = 0;
        cache.Clear();
        consumed.Clear();
        shownThisVisit = 0;
        capsState = null;
        Publish();
    }

    private void Publish()
    {
        var now = (presented, badge);
        if (now.Equals(lastPublished)) return;
        lastPublished = now;
        env.Publish(presented, badge);
    }
}
