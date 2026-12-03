using System.Linq;
using Xunit;

namespace Busymate.AI.Tests;

public class BusymateOpenerRulesTests
{
    private const string Good = "{\"id\":\"op_1\",\"render\":\"r1\",\"variant_id\":null,\"messages\":[\"Hello\",\"Need help with plans?\"],\"replies\":[\"Yes\",\"No\"],\"trigger\":{\"kind\":\"delay\",\"value\":5}}";

    [Theory]
    [InlineData("Plans", "Plans")]
    [InlineData("  Order/123 ", "Order/123")]
    [InlineData("a:b_c-d.e f", "a:b_c-d.e f")]
    [InlineData("bad<script>", "")]
    [InlineData(null, "")]
    public void ScreenKeyIsNormalised(string? raw, string expected) => Assert.Equal(expected, BusymateOpenerRules.NormaliseScreen(raw));

    [Fact]
    public void ScreenKeyOverOneTwentyIsDropped()
    {
        Assert.Equal(new string('a', 120), BusymateOpenerRules.NormaliseScreen(new string('a', 120)));
        Assert.Equal("", BusymateOpenerRules.NormaliseScreen(new string('a', 121)));
    }

    [Fact]
    public void GoodOpenerIsParsed()
    {
        var o = BusymateOpenerRules.Parse(Good, "Plans")!;
        Assert.Equal("op_1", o.Id);
        Assert.Equal("r1", o.Render);
        Assert.Null(o.VariantId);
        Assert.Equal(new[] { "Hello", "Need help with plans?" }, o.Messages);
        Assert.Equal(new[] { "Yes", "No" }, o.QuickReplies);
        Assert.Equal(new BusymateOpenerTrigger("delay", 5), o.Trigger);
        Assert.Equal("Plans", o.Screen);
        Assert.Null(o.Caps);
        Assert.True(o.FollowUpsWin);
    }

    [Fact]
    public void ConsoleCapsAndFlagsArePicked()
    {
        var o = BusymateOpenerRules.Parse("{\"id\":\"a\",\"render\":\"b\",\"messages\":[\"x\"],\"trigger\":{\"kind\":\"exit\",\"value\":99},\"test\":true," +
            "\"caps\":{\"per_visit\":2,\"per_week\":5,\"quiet_days\":1,\"followups_win\":false,\"small_screen_badge_only\":true,\"sound\":true}}", "S")!;
        Assert.Equal(new BusymateOpenerCaps(2, 5, 1), o.Caps);
        Assert.False(o.FollowUpsWin);
        Assert.True(o.SmallScreenBadgeOnly);
        Assert.True(o.Sound);
        Assert.True(o.IsTest);
        Assert.Equal(60, o.Trigger.Value); // clamped
    }

    [Theory]
    [InlineData("{\"id\":\"bad id\",\"render\":\"r\",\"messages\":[\"x\"],\"trigger\":{\"kind\":\"delay\",\"value\":1}}")]
    [InlineData("{\"id\":\"a\",\"messages\":[\"x\"],\"trigger\":{\"kind\":\"delay\",\"value\":1}}")]
    [InlineData("{\"id\":\"a\",\"render\":\"r\",\"messages\":[],\"trigger\":{\"kind\":\"delay\",\"value\":1}}")]
    [InlineData("{\"id\":\"a\",\"render\":\"r\",\"messages\":[\"1\",\"2\",\"3\",\"4\"],\"trigger\":{\"kind\":\"delay\",\"value\":1}}")]
    [InlineData("{\"id\":\"a\",\"render\":\"r\",\"messages\":[\"x\"],\"replies\":[\"1\",\"2\",\"3\",\"4\",\"5\"],\"trigger\":{\"kind\":\"delay\",\"value\":1}}")]
    [InlineData("{\"id\":\"a\",\"render\":\"r\",\"messages\":[\"x\"],\"trigger\":{\"kind\":\"hover\",\"value\":1}}")]
    [InlineData("{\"id\":\"a\",\"render\":\"r\",\"messages\":[\"x\"]}")]
    [InlineData("{\"id\":\"a\",\"render\":\"r\",\"messages\":[5],\"trigger\":{\"kind\":\"delay\",\"value\":1}}")]
    [InlineData("{\"id\":\"a\",\"render\":\"r\",\"variant_id\":5,\"messages\":[\"x\"],\"trigger\":{\"kind\":\"delay\",\"value\":1}}")]
    [InlineData("nope")]
    public void BrokenOpenersAreRejected(string body) => Assert.Null(BusymateOpenerRules.Parse(body, "S"));

    [Fact]
    public void LongMessageAndLongReplyAreRejected()
    {
        Assert.Null(BusymateOpenerRules.Parse("{\"id\":\"a\",\"render\":\"r\",\"messages\":[\"" + new string('a', 301) + "\"],\"trigger\":{\"kind\":\"delay\",\"value\":1}}", "S"));
        Assert.Null(BusymateOpenerRules.Parse("{\"id\":\"a\",\"render\":\"r\",\"messages\":[\"x\"],\"replies\":[\"" + new string('a', 61) + "\"],\"trigger\":{\"kind\":\"delay\",\"value\":1}}", "S"));
    }

    [Fact]
    public void ControlCharactersAreStrippedAndEmptyDropped()
    {
        var o = BusymateOpenerRules.Parse("{\"id\":\"a\",\"render\":\"r\",\"messages\":[\"a\\u0007b\",\"  \"],\"trigger\":{\"kind\":\"delay\",\"value\":0}}", "S")!;
        Assert.Equal(new[] { "ab" }, o.Messages);
    }

    [Fact]
    public void InterpretMapsStatuses()
    {
        Assert.IsType<BusymateOpenerRules.Parsed.NotModified>(BusymateOpenerRules.Interpret(304, null, "S"));
        Assert.IsType<BusymateOpenerRules.Parsed.None>(BusymateOpenerRules.Interpret(204, null, "S"));
        Assert.IsType<BusymateOpenerRules.Parsed.None>(BusymateOpenerRules.Interpret(500, Good, "S"));
        Assert.IsType<BusymateOpenerRules.Parsed.Opener>(BusymateOpenerRules.Interpret(200, Good, "S"));
        Assert.IsType<BusymateOpenerRules.Parsed.None>(BusymateOpenerRules.Interpret(200, new string(' ', 9000) + Good, "S"));
    }

    [Fact]
    public void QueryIsPercentEncodedWithPlatformWindows()
    {
        Assert.Equal("a=acme&p=screen%3APlans%20X&l=pt-BR&r=1&s=windows&n=2&v=tok", BusymateOpenerRules.Query("acme", "Plans X", "pt-BR", true, "tok", false, 2));
        Assert.Equal("a=acme&p=%2Fpricing&l=en&r=0&s=windows&n=1&x=1", BusymateOpenerRules.Query("acme", "/pricing", "en", false, null, true, 0));
    }

    [Fact]
    public void EventBodyCarriesVariantVisitorAndReplyIndex()
    {
        var o = new BusymateOpener("op1", "r1", "var1", new[] { "m" }, new[] { "y" }, new BusymateOpenerTrigger("delay", 0), "Plans", IsTest: true);
        Assert.Equal("{\"a\":\"acme\",\"id\":\"op1\",\"render\":\"r1\",\"variant_id\":\"var1\",\"v\":\"tok\",\"i\":1,\"x\":1,\"s\":\"windows\",\"p\":\"screen:Plans\",\"e\":\"tapped\"}",
            BusymateOpenerRules.EventBody("acme", o, "tok", "tapped", 1));
        Assert.Contains("\"e\":\"tapped\"", BusymateOpenerRules.EventBody("acme", o, null, "replied", 0));
        Assert.DoesNotContain("\"render\"", BusymateOpenerRules.EventBody("acme", o, null, "held"));
        Assert.DoesNotContain("\"v\"", BusymateOpenerRules.EventBody("acme", o, null, "shown"));
    }

    [Fact]
    public void SmallWindowShowsBadgeOnlyWhenAsked()
    {
        var t = new BusymateOpenerTrigger("delay", 0);
        var badgeOnly = new BusymateOpener("op1", "r1", null, new[] { "m" }, new[] { "y" }, t, "Plans", SmallScreenBadgeOnly: true);
        var plain = badgeOnly with { SmallScreenBadgeOnly = false };
        Assert.True(BusymateOpenerRules.ShowsBubbles(badgeOnly, null));
        Assert.False(BusymateOpenerRules.ShowsBubbles(badgeOnly, 479.9));
        Assert.True(BusymateOpenerRules.ShowsBubbles(badgeOnly, 480));
        Assert.True(BusymateOpenerRules.ShowsBubbles(plain, 300));
    }

    [Fact]
    public void SeedItemsAndAppendQuery()
    {
        var o = new BusymateOpener("op1", "r1", null, new[] { "m" }, new[] { "y" }, new BusymateOpenerTrigger("delay", 0), "Plans");
        var items = BusymateOpenerRules.SeedItems(o, 0);
        Assert.Contains(("opener", "op1.r1"), items);
        Assert.Contains(("reply", "0"), items);
        Assert.Equal(new[] { ("opener", "op1.r1"), ("opener_page", "screen:Plans"), ("opener_surface", "windows") }, BusymateOpenerRules.SeedItems(o, null));
        var url = BusymateOpenerRules.AppendQuery("https://busymate.ai/chat/w/acme?channel=windows&opener=old", BusymateOpenerRules.SeedItems(o, null));
        Assert.Equal("https://busymate.ai/chat/w/acme?channel=windows&opener=op1.r1&opener_page=screen%3APlans&opener_surface=windows", url);
    }

    [Fact]
    public void HoldoutHeaderNeedsTwoUuids()
    {
        var a = "11111111-2222-3333-4444-555555555555";
        var b = "aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee";
        Assert.Equal((a, b), BusymateOpenerRules.Holdout(a + "." + b));
        Assert.Null(BusymateOpenerRules.Holdout(a));
        Assert.Null(BusymateOpenerRules.Holdout("x.y"));
        Assert.Null(BusymateOpenerRules.Holdout(null));
    }

    [Theory]
    [InlineData(null, null, true)]
    [InlineData("public, max-age=60", null, true)]
    [InlineData("private", null, false)]
    [InlineData("no-store", null, false)]
    [InlineData("max-age=60", "{\"private\":true}", false)]
    [InlineData("max-age=60", "{\"private\":false}", true)]
    [InlineData(null, "not json", false)]
    public void CacheableRules(string? cacheControl, string? body, bool expected) => Assert.Equal(expected, BusymateOpenerClient.Cacheable(cacheControl, body));

    [Fact]
    public void CapsStateRules()
    {
        const long day = 24L * 60 * 60 * 1000;
        var caps = new BusymateOpenerCaps(1, 3, 7);
        var s = BusymateOpenerRules.CapsState.Empty;
        Assert.True(s.Allows(1000 * day, caps, 0));
        Assert.False(s.Allows(1000 * day, caps, 1)); // one per visit
        var shown = s.Shown(1000 * day).Shown(1001 * day).Shown(1002 * day);
        Assert.False(shown.Allows(1003 * day, caps, 0)); // three a week
        Assert.True(shown.Allows(1010 * day, caps, 0)); // a week later
        var dismissed = s.Dismissed(1000 * day);
        Assert.False(dismissed.Allows(1003 * day, caps, 0)); // quiet for seven days
        Assert.True(dismissed.Allows(1008 * day, caps, 0));
    }

    [Fact]
    public void CapsStateRoundTripsAndFailsClosedToEmpty()
    {
        var s = BusymateOpenerRules.CapsState.Empty.Shown(5).Shown(6).Dismissed(9);
        var back = BusymateOpenerRules.CapsState.Decode(s.Encode());
        Assert.Equal(s.DismissedAt, back.DismissedAt);
        Assert.Equal(s.ShownAt.ToArray(), back.ShownAt.ToArray());
        Assert.Equal(0, BusymateOpenerRules.CapsState.Decode("garbage").DismissedAt);
        Assert.Empty(BusymateOpenerRules.CapsState.Decode(null).ShownAt);
    }
}
