using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using PasswordManager.Core;
using Xunit;

namespace PasswordManager.Tests;

public sealed class AlertTests
{
    static readonly DateTime Today = new(2026, 12, 15);
    const string Token = "123456:ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefgh";

    static Entry Expiring(string name, int days) => new() { Name = name, Password = "never-in-alerts", Expires = Today.AddDays(days) };

    static Entry Tagged(string name, int days, params string[] tags) => new() { Name = name, Password = "never-in-alerts", Expires = Today.AddDays(days), Tags = tags.ToList() };

    static AlertFeed Feed(params Entry[] entries)
    {
        var feed = new AlertFeed();
        feed.Update(entries);
        return feed;
    }

    static string[] Names(AlertSection section) => section.Items.Select(i => i.Name).ToArray();

    [Fact]
    public void Daily_message_starts_seven_days_before_and_lists_the_month_ahead()
    {
        Assert.False(Feed(Expiring("eight", 8), Expiring("month", 30), new Entry { Name = "none" }).IsDue(AlertChannel.Telegram, Today));
        var feed = Feed(Expiring("eight", 8), Expiring("seven", 7), Expiring("today", 0), Expiring("old", -400), Expiring("far", 31));
        Assert.True(feed.IsDue(AlertChannel.Telegram, Today));
        var sections = feed.Compose(Today).Sections;
        Assert.Equal(new[] { "🔴 EXPIRED (1)", "🟠 EXPIRES WITHIN 1 WEEK (2)", "🟡 EXPIRES WITHIN 1 MONTH (1)" }, sections.Select(s => s.Icon + " " + s.Title));
        Assert.Equal(new[] { "today", "seven" }, Names(sections[1]));
        Assert.Equal(new[] { "eight" }, Names(sections[2]));
    }

    [Fact]
    public void Repeats_daily_until_a_new_expiry_date_is_set()
    {
        var entry = Expiring("web01", -2);
        var feed = Feed(entry);
        feed.SentOn[AlertChannel.Telegram] = Today;
        Assert.False(feed.IsDue(AlertChannel.Telegram, Today));
        Assert.True(feed.IsDue(AlertChannel.Telegram, Today.AddDays(1)));
        entry.Expires = Today.AddDays(90);
        feed.Update(new[] { entry });
        Assert.False(feed.IsDue(AlertChannel.Telegram, Today.AddDays(1)));
        feed.Update(Array.Empty<Entry>());
        Assert.Empty(feed.Items);
    }

    [Fact]
    public void Services_are_tracked_separately()
    {
        static AlertTarget To(AlertChannel c) => new(c, "a", "s", "l");
        var feed = Feed(Expiring("soon", 3));
        feed.SetTarget(To(AlertChannel.Telegram));
        feed.SetTarget(To(AlertChannel.Gmail));
        feed.SentOn[AlertChannel.Telegram] = Today;
        Assert.True(feed.IsDue(AlertChannel.Gmail, Today));
        Assert.False(feed.IsDue(AlertChannel.Telegram, Today));
        feed.RemoveTarget(AlertChannel.Telegram);
        Assert.Equal(AlertChannel.Gmail, Assert.Single(feed.Targets).Channel);
        Assert.False(feed.SentOn.ContainsKey(AlertChannel.Telegram));
    }

    [Fact]
    public void Files_from_earlier_versions_still_load()
    {
        var feed = JsonSerializer.Deserialize<AlertFeed>(@"{""Target"":{""Channel"":0,""Address"":""42"",""Secret"":""s"",""Label"":""Sam""},""Items"":[{""Name"":""x"",""Expires"":""2026-12-20T00:00:00"",""SentBy"":[0]}],""LastError"":null}")!;
        feed = JsonSerializer.Deserialize<AlertFeed>(JsonSerializer.Serialize(feed))!;
        Assert.Equal("Sam", Assert.Single(feed.Targets).Label);
        Assert.Equal(TimeSpan.FromHours(9), feed.CheckTime);
        Assert.Empty(Assert.Single(feed.Items).Tags);
    }

    [Fact]
    public void Next_check_is_today_or_tomorrow_at_the_chosen_time()
    {
        var feed = JsonSerializer.Deserialize<AlertFeed>(JsonSerializer.Serialize(new AlertFeed { CheckTime = new(21, 35, 0) }))!;
        Assert.Equal(Today.AddHours(21).AddMinutes(35), feed.NextCheck(Today.AddHours(21)));
        Assert.Equal(Today.AddDays(1).AddHours(21).AddMinutes(35), feed.NextCheck(Today.AddHours(22)));
    }

    [Fact]
    public void Message_is_a_table_with_name_date_and_tags_only()
    {
        var feed = Feed(Tagged("Mail\nserver `x`", 7, "work", "mail"), Tagged("Router <b>", -1, "net"), Expiring("Backup", 20));
        var message = feed.Compose(Today);
        Assert.Equal("SERVER PASSWORD CHANGE: 1 expired, 1 expire within 1 week, 1 expire within 1 month", message.Subject);
        var text = message.Text();
        Assert.StartsWith("🔑 SERVER PASSWORD CHANGE\n1 expired, 1 expire within 1 week, 1 expire within 1 month.", text);
        Assert.Contains("Name            Expires    When      Tags", text);
        Assert.Contains("Router <b>      14 Dec 26  1d ago    net", text);
        Assert.Contains("Mail server '…  22 Dec 26  in 7d     work, mail", text);
        Assert.Contains("set a new expiry date", text);
        Assert.DoesNotContain("never-in-alerts", text + message.Html() + message.WhatsApp() + message.TelegramHtml());

        Assert.Contains("<pre>", message.TelegramHtml());
        Assert.Contains("Router &lt;b&gt;", message.TelegramHtml());
        Assert.Contains("*🔴 EXPIRED (1)*\n```\n", message.WhatsApp());
        Assert.Contains("font-weight:600\">Router &lt;b&gt;</td>", message.Html());
        Assert.Contains(">yesterday</td>", message.Html());
    }

    [Fact]
    public void Long_sections_are_cut_short()
    {
        var message = Feed(Enumerable.Range(0, 45).Select(n => Expiring("e" + n, 1)).ToArray()).Compose(Today);
        var section = Assert.Single(message.Sections);
        Assert.Equal((20, 25), (section.Items.Count, section.Hidden));
        Assert.Contains("...and 25 more", message.TelegramHtml());
        Assert.True(message.TelegramHtml().Length < 4096);
    }

    [Fact]
    public async Task Telegram_finds_the_private_chat_and_sends()
    {
        using var server = new FakeServer(r => r.Contains("/getUpdates")
            ? (200, @"{""ok"":true,""result"":[{""update_id"":1,""message"":{""chat"":{""id"":-5,""type"":""group"",""title"":""g""}}},{""update_id"":2,""message"":{""chat"":{""id"":42,""type"":""private"",""first_name"":""Sam""}}}]}")
            : (200, @"{""ok"":true,""result"":{}}"));
        var target = await AlertSender.Prepare(AlertChannel.Telegram, "", $" {Token} ", server.Url);
        Assert.Equal(("42", "Sam"), (target.Address, target.Label));
        Assert.DoesNotContain(Token, target.ToString());
        await AlertSender.Send(target, AlertMessage.Plain("s", "hello é"));
        Assert.Contains($"POST /bot{Token}/sendMessage", server.Requests[^1]);
        Assert.Contains(@"""chat_id"":""42""", server.Requests[^1]);
        Assert.Contains(@"""parse_mode"":""HTML""", server.Requests[^1]);
    }

    [Theory]
    [InlineData(401, @"{""ok"":false,""description"":""Unauthorized""}", "does not recognise")]
    [InlineData(200, @"{""ok"":true,""result"":[]}", "no message from you")]
    [InlineData(502, "<html>", "does not understand")]
    public async Task Telegram_failures_are_explained_without_the_token(int status, string body, string expected)
    {
        using var server = new FakeServer(_ => (status, body));
        var e = await Assert.ThrowsAsync<VaultException>(() => AlertSender.Prepare(AlertChannel.Telegram, "", Token, server.Url));
        Assert.Contains(expected, e.Message);
        Assert.DoesNotContain(Token, e.ToString());
    }

    [Fact]
    public async Task WhatsApp_sends_the_encoded_text_and_detects_a_wrong_key()
    {
        var status = 200;
        using var server = new FakeServer(_ => (status, status == 200 ? "Message queued." : "<b>APIKey is invalid.</b>"));
        var target = await AlertSender.Prepare(AlertChannel.WhatsApp, "+44 7700-900123", "123123", server.Url);
        await AlertSender.Send(target, AlertMessage.Plain("s", "a&b c\nd"));
        Assert.Contains("GET /whatsapp.php?phone=%2B447700900123&text=a%26b%20c%0Ad&apikey=123123 ", server.Requests[0]);
        // CallMeBot really answers 203 here.
        status = 203;
        Assert.Contains("not valid", (await Assert.ThrowsAsync<VaultException>(() => AlertSender.Send(target, AlertMessage.Plain("s", "x")))).Message);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(false, true)]
    public async Task Gmail_sends_to_itself_and_explains_a_refused_sign_in(bool accept, bool hangUp)
    {
        using var server = new FakeSmtp(accept, hangUp);
        var target = await AlertSender.Prepare(AlertChannel.Gmail, "me@example.com", "abcd efgh ijkl mnop", server.Url);
        if (accept)
        {
            await AlertSender.Send(target, AlertMessage.Plain("SERVER PASSWORD CHANGE: test", "hello there"));
            Assert.Contains("RCPT TO:<me@example.com>", server.Log);
            Assert.Contains("hello there", server.Log);
            Assert.Contains("Subject: SERVER PASSWORD CHANGE: test", server.Log);
            Assert.Contains("text/html", server.Log);
        }
        else Assert.Contains("refused the sign-in", (await Assert.ThrowsAsync<VaultException>(() => AlertSender.Send(target, AlertMessage.Plain("s", "x")))).Message);
    }

    [Theory]
    [InlineData(AlertChannel.Telegram, "", "not-a-token")]
    [InlineData(AlertChannel.Gmail, "nobody", "abcdefghijklmnop")]
    [InlineData(AlertChannel.Gmail, "me@example.com", "My-normal-passw0rd")]
    [InlineData(AlertChannel.WhatsApp, "0123456789", "123")]
    [InlineData(AlertChannel.WhatsApp, "+447700900123", "")]
    public async Task Bad_details_are_refused_before_anything_is_sent(AlertChannel channel, string address, string secret) =>
        await Assert.ThrowsAsync<VaultException>(() => AlertSender.Prepare(channel, address, secret, "http://127.0.0.1:1"));

    [Fact]
    public async Task Test_server_must_be_on_this_pc()
    {
        var target = new AlertTarget(AlertChannel.WhatsApp, "+447700900123", "1", "", "http://example.com");
        Assert.Contains("on this PC", (await Assert.ThrowsAsync<VaultException>(() => AlertSender.Send(target, AlertMessage.Plain("s", "x")))).Message);
        target = target with { TestServer = "http://127.0.0.1:1" };
        Assert.Contains("could not be reached", (await Assert.ThrowsAsync<VaultException>(() => AlertSender.Send(target, AlertMessage.Plain("s", "x")))).Message);
    }

    sealed class FakeServer : IDisposable
    {
        readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        public List<string> Requests { get; } = new();
        public string Url => "http://127.0.0.1:" + ((IPEndPoint)_listener.LocalEndpoint).Port;

        public FakeServer(Func<string, (int Status, string Body)> answer)
        {
            _listener.Start();
            _ = Task.Run(async () =>
            {
                while (true)
                {
                    using var client = await _listener.AcceptTcpClientAsync();
                    var stream = client.GetStream();
                    var request = "";
                    var buffer = new byte[8192];
                    // A POST body arrives as chunks that end with an empty one.
                    while (!(request.StartsWith("GET") ? request.EndsWith("\r\n\r\n") : IsComplete(request)))
                        request += Encoding.UTF8.GetString(buffer, 0, await stream.ReadAsync(buffer));
                    Requests.Add(request);
                    var (status, body) = answer(request);
                    await stream.WriteAsync(Encoding.UTF8.GetBytes(
                        $"HTTP/1.1 {status} X\r\nContent-Type: application/json\r\nContent-Length: {Encoding.UTF8.GetByteCount(body)}\r\nConnection: close\r\n\r\n{body}"));
                }
            });
        }

        static bool IsComplete(string request)
        {
            var split = request.IndexOf("\r\n\r\n", StringComparison.Ordinal);
            if (split < 0) return false;
            var body = request[(split + 4)..];
            var length = request.Split("\r\n").FirstOrDefault(l => l.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase));
            return length != null ? Encoding.UTF8.GetByteCount(body) >= int.Parse(length.Split(':')[1]) : body.EndsWith("0\r\n\r\n");
        }

        public void Dispose() => _listener.Stop();
    }

    sealed class FakeSmtp : IDisposable
    {
        readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        readonly StringBuilder _log = new();
        public string Log => _log.ToString();
        public string Url => "http://127.0.0.1:" + ((IPEndPoint)_listener.LocalEndpoint).Port;

        public FakeSmtp(bool acceptLogin, bool hangUp)
        {
            _listener.Start();
            _ = Task.Run(async () =>
            {
                using var client = await _listener.AcceptTcpClientAsync();
                using var reader = new StreamReader(client.GetStream());
                using var writer = new StreamWriter(client.GetStream()) { NewLine = "\r\n", AutoFlush = true };
                await writer.WriteLineAsync("220 test");
                var (inData, loginSteps) = (false, 0);
                while (await reader.ReadLineAsync() is { } line)
                {
                    _log.AppendLine(line);
                    if (inData)
                    {
                        if (line != ".") continue;
                        inData = false;
                        await writer.WriteLineAsync("250 ok");
                    }
                    else if (loginSteps > 0)
                        await writer.WriteLineAsync(--loginSteps > 0 ? "334 UGFzc3dvcmQ6" : LoginAnswer());
                    else if (line.StartsWith("EHLO")) await writer.WriteLineAsync("250-test\r\n250 AUTH LOGIN");
                    else if (line.StartsWith("AUTH LOGIN"))
                    {
                        loginSteps = line.Length > 11 ? 1 : 2;
                        await writer.WriteLineAsync(loginSteps == 1 ? "334 UGFzc3dvcmQ6" : "334 VXNlcm5hbWU6");
                    }
                    else if (line.StartsWith("MAIL") && hangUp) return;
                    else if (line.StartsWith("MAIL") && !acceptLogin) await writer.WriteLineAsync("530 5.7.0 Authentication Required");
                    else if (line == "DATA") { inData = true; await writer.WriteLineAsync("354 go"); }
                    else await writer.WriteLineAsync("250 ok");
                }
            });

            string LoginAnswer() => acceptLogin ? "235 ok" : "535 5.7.8 Username and Password not accepted";
        }

        public void Dispose() => _listener.Stop();
    }
}
