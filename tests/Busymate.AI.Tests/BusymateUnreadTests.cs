using System;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace Busymate.AI.Tests;

public class BusymateUnreadTests
{
    private const string Token = "bv1.abcdefghijklmnop.qrstuvwxyz012345";

    [Fact]
    public void UnreadMessageIsParsed()
    {
        var m = BusymateMessages.Parse("{\"type\":\"support.chat.v1.unread\",\"n\":2,\"t\":\"  Hi there \",\"at\":\"2026-12-02T10:00:00.123Z\"}");
        Assert.NotNull(m);
        Assert.Equal(BusymateMessages.Kind.Unread, m!.Value.Kind);
        Assert.Equal(new BusymateUnread(2, "Hi there", "2026-12-02T10:00:00.123Z"), m.Value.Unread);
    }

    [Fact]
    public void SeenMessageHasNoPreview()
    {
        var m = BusymateMessages.Parse("{\"type\":\"support.chat.v1.unread\",\"n\":0}");
        Assert.Equal(BusymateUnread.None, m!.Value.Unread);
        Assert.False(m.Value.Unread!.HasUnread);
    }

    [Theory]
    [InlineData("{\"type\":\"support.chat.v1.unread\",\"n\":-1}")]
    [InlineData("{\"type\":\"support.chat.v1.unread\",\"n\":10000}")]
    [InlineData("{\"type\":\"support.chat.v1.unread\",\"n\":1.5}")]
    [InlineData("{\"type\":\"support.chat.v1.unread\",\"n\":\"2\"}")]
    [InlineData("{\"type\":\"support.chat.v1.unread\"}")]
    [InlineData("{\"type\":\"support.chat.v1.unread\",\"n\":1,\"t\":5}")]
    [InlineData("{\"type\":\"support.chat.v1.unread\",\"n\":1,\"at\":\"yesterday\"}")]
    [InlineData("{\"type\":\"support.chat.v1.unknown\",\"n\":1}")]
    [InlineData("{\"type\":\"support.chat.v1.open\"}")]
    [InlineData("{\"n\":1}")]
    [InlineData("[1]")]
    [InlineData("not json")]
    [InlineData("")]
    [InlineData(null)]
    public void BrokenMessagesAreDropped(string? text) => Assert.Null(BusymateMessages.Parse(text));

    [Fact]
    public void IntegerValuedFloatIsAccepted() =>
        Assert.Equal(3, BusymateMessages.Parse("{\"type\":\"support.chat.v1.unread\",\"n\":3.0,\"t\":\"x\"}")!.Value.Unread!.Count);

    [Fact]
    public void PreviewIsCutToEightyAndControlsStripped()
    {
        var long80 = new string('a', 200);
        var m = BusymateMessages.Parse("{\"type\":\"support.chat.v1.unread\",\"n\":1,\"t\":\"x\\u0000y" + long80 + "\"}");
        Assert.Equal(80, m!.Value.Unread!.Preview!.Length);
        Assert.StartsWith("xy", m.Value.Unread.Preview);
    }

    [Fact]
    public void OversizeMessageIsDropped()
    {
        var big = "{\"type\":\"support.chat.v1.unread\",\"n\":1,\"t\":\"" + new string('a', BusymateMessages.MaxMessage) + "\"}";
        Assert.Null(BusymateMessages.Parse(big));
    }

    [Fact]
    public void IdentityNeedsAValidToken()
    {
        var ok = BusymateMessages.Parse("{\"type\":\"support.chat.v1.identity\",\"v\":\"" + Token + "\"}");
        Assert.Equal(Token, ok!.Value.Token);
        Assert.Null(BusymateMessages.Parse("{\"type\":\"support.chat.v1.identity\",\"v\":\"short\"}"));
        Assert.Null(BusymateMessages.Parse("{\"type\":\"support.chat.v1.identity\",\"v\":\"has space in it 123456\"}"));
        // The host -> frame sign-in offer of the same name has no `v`: not ours.
        Assert.Null(BusymateMessages.Parse("{\"type\":\"support.chat.v1.identity\",\"token\":\"x\",\"nonce\":\"y\"}"));
    }

    [Theory]
    [InlineData(0, "")]
    [InlineData(7, "7")]
    [InlineData(99, "99")]
    [InlineData(100, "99+")]
    public void BadgeText(int count, string expected) => Assert.Equal(expected, new BusymateUnread(count, null, null).BadgeText);

    [Fact]
    public void ClientReadsTheServerAnswer()
    {
        Assert.Equal(new BusymateUnreadClient.Answer.Known(BusymateUnread.None), BusymateUnreadClient.Interpret(204, null));
        var known = (BusymateUnreadClient.Answer.Known)BusymateUnreadClient.Interpret(200, "{\"n\":4,\"t\":\"Hello\",\"at\":\"2026-12-02T10:00:00Z\"}");
        Assert.Equal(4, known.Unread.Count);
        Assert.IsType<BusymateUnreadClient.Answer.Unchanged>(BusymateUnreadClient.Interpret(500, null));
        Assert.IsType<BusymateUnreadClient.Answer.Unchanged>(BusymateUnreadClient.Interpret(200, "{\"n\":\"x\"}"));
        Assert.IsType<BusymateUnreadClient.Answer.Unchanged>(BusymateUnreadClient.Interpret(200, "{"));
        Assert.IsType<BusymateUnreadClient.Answer.Unchanged>(BusymateUnreadClient.Interpret(200, new string('a', 5000)));
    }

    [Fact]
    public void BodyIsAssistantAndToken() => Assert.Equal("{\"a\":\"acme\",\"v\":\"" + Token + "\"}", BusymateUnreadClient.Body("acme", Token));

    [Fact]
    public async Task AskPostsPlainTextWithSdkHeaderAndNoCookies()
    {
        var handler = new FakeHandler((request, _) =>
        {
            Assert.Equal(HttpMethod.Post, request.Method);
            Assert.Equal("https://busymate.ai/api/chat/unread", request.RequestUri!.AbsoluteUri);
            Assert.Equal("text/plain", request.Content!.Headers.ContentType!.MediaType);
            Assert.Equal("windows/1.1.0", string.Join(",", request.Headers.GetValues("X-Busymate-SDK")));
            Assert.False(request.Headers.Contains("Cookie"));
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{\"n\":2,\"t\":\"Hi\",\"at\":null}") };
        });
        using var client = BusymateHttp.CreateClient(handler);
        var answer = await BusymateUnreadClient.AskAsync(client, "https://busymate.ai", "acme", Token, "1.1.0", CancellationToken.None);
        Assert.Equal(2, ((BusymateUnreadClient.Answer.Known)answer).Unread.Count);
        Assert.Equal("{\"a\":\"acme\",\"v\":\"" + Token + "\"}", handler.LastBody);
    }

    [Fact]
    public async Task AskNeverThrowsAndRefusesHttp()
    {
        using var failing = BusymateHttp.CreateClient(new FakeHandler((_, _) => throw new HttpRequestException("down")));
        Assert.IsType<BusymateUnreadClient.Answer.Unchanged>(await BusymateUnreadClient.AskAsync(failing, "https://busymate.ai", "acme", Token, "1.1.0", CancellationToken.None));
        using var never = BusymateHttp.CreateClient(new FakeHandler((_, _) => throw new InvalidOperationException("must not be called")));
        Assert.IsType<BusymateUnreadClient.Answer.Unchanged>(await BusymateUnreadClient.AskAsync(never, "http://busymate.ai", "acme", Token, "1.1.0", CancellationToken.None));
    }
}

internal sealed class FakeHandler : HttpMessageHandler
{
    private readonly Func<HttpRequestMessage, string?, HttpResponseMessage> respond;

    public FakeHandler(Func<HttpRequestMessage, string?, HttpResponseMessage> respond) => this.respond = respond;

    public string? LastBody { get; private set; }

    public int Calls { get; private set; }

    public System.Collections.Generic.List<string> Urls { get; } = new();

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Calls++;
        Urls.Add(request.RequestUri!.AbsoluteUri);
        LastBody = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
        return respond(request, LastBody);
    }
}
