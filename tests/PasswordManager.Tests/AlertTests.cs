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

    static string[] Due(AlertFeed feed, DateTime day, AlertChannel channel = AlertChannel.Telegram) => feed.DueBatches(channel, day).SelectMany(b => b).Select(i => i.Name).ToArray();

    [Fact]
    public void Alerts_start_exactly_seven_days_before()
    {
        var feed = new AlertFeed();
        feed.Update(new[] { Expiring("eight", 8), Expiring("seven", 7), Expiring("today", 0), Expiring("old", -1), new Entry { Name = "none" } }, Today);
        Assert.Equal(new[] { "today", "seven" }, Due(feed, Today));
        Assert.Equal(new[] { "today", "seven", "eight" }, Due(feed, Today.AddDays(1)));
    }

    [Fact]
    public void Each_date_is_sent_once_and_a_new_date_again()
    {
        var entry = Expiring("web01", 3);
        var feed = new AlertFeed();
        feed.Update(new[] { entry }, Today);
        feed.Items[0].SentBy.Add(AlertChannel.Telegram);
        entry.Name = "renamed";
        feed.Update(new[] { entry }, Today);
        Assert.Empty(Due(feed, Today));
        Assert.Equal("renamed", feed.Items[0].Name);

        entry.Expires = Today.AddDays(90);
        feed.Update(new[] { entry }, Today);
        Assert.Empty(Due(feed, Today));
        Assert.Equal(new[] { "renamed" }, Due(feed, Today.AddDays(83)));

        feed.Update(Array.Empty<Entry>(), Today);
        Assert.Empty(feed.Items);
    }

    [Fact]
    public void Services_are_tracked_separately()
    {
        static AlertTarget To(AlertChannel c) => new(c, "a", "s", "l");
        var entries = new[] { Expiring("soon", 3), Expiring("past", 1) };
        var feed = new AlertFeed();
        feed.Update(entries, Today);
        feed.SetTarget(To(AlertChannel.Telegram), Today);
        feed.Items.ForEach(i => i.SentBy.Add(AlertChannel.Telegram));

        // Two days later Gmail is added: it gets what is still ahead, and Telegram repeats nothing.
        var later = Today.AddDays(2);
        feed.SetTarget(To(AlertChannel.Gmail), later);
        feed.Update(entries, later);
        Assert.Equal(new[] { "soon" }, Due(feed, later, AlertChannel.Gmail));
        Assert.Empty(Due(feed, later));

        feed.RemoveTarget(AlertChannel.Telegram);
        Assert.Equal(AlertChannel.Gmail, Assert.Single(feed.Targets).Channel);
    }

    [Fact]
    public void Files_from_the_first_version_still_load()
    {
        var feed = JsonSerializer.Deserialize<AlertFeed>(@"{""Target"":{""Channel"":0,""Address"":""42"",""Secret"":""s"",""Label"":""Sam""},""Items"":[],""LastError"":null}")!;
        feed = JsonSerializer.Deserialize<AlertFeed>(JsonSerializer.Serialize(feed))!;
        Assert.Equal("Sam", Assert.Single(feed.Targets).Label);
        Assert.Equal(TimeSpan.FromHours(9), feed.CheckTime);
    }

    [Fact]
    public void Next_check_is_today_or_tomorrow_at_the_chosen_time()
    {
        var feed = JsonSerializer.Deserialize<AlertFeed>(JsonSerializer.Serialize(new AlertFeed { CheckTime = new(21, 35, 0) }))!;
        Assert.Equal(Today.AddHours(21).AddMinutes(35), feed.NextCheck(Today.AddHours(21)));
        Assert.Equal(Today.AddDays(1).AddHours(21).AddMinutes(35), feed.NextCheck(Today.AddHours(22)));
    }

    [Fact]
    public void Missed_alerts_are_still_sent_after_the_date()
    {
        var entry = Expiring("web01", 3);
        var feed = new AlertFeed();
        feed.Update(new[] { entry }, Today);
        feed.Update(new[] { entry }, Today.AddDays(20));
        Assert.Equal(new[] { "web01" }, Due(feed, Today.AddDays(20)));
    }

    [Fact]
    public void Message_has_name_and_date_only_and_long_lists_are_split()
    {
        var feed = new AlertFeed();
        feed.Update(new[] { Expiring("Mail\nserver", 7) }, Today);
        Assert.Equal("Password Manager: time to change these passwords\n- Mail server: 22 Dec 2026 (in 7 days)", AlertFeed.Message(feed.Items, Today));
        feed.Update(Enumerable.Range(0, 40).Select(n => Expiring("e" + n, 1)), Today);
        Assert.Equal(new[] { 15, 15, 10 }, feed.DueBatches(AlertChannel.Telegram, Today).Select(b => b.Length));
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
        await AlertSender.Send(target, "hello é");
        Assert.Contains($"POST /bot{Token}/sendMessage", server.Requests[^1]);
        Assert.Contains(@"""chat_id"":""42""", server.Requests[^1]);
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
        await AlertSender.Send(target, "a&b c\nd");
        Assert.Contains("GET /whatsapp.php?phone=%2B447700900123&text=a%26b%20c%0Ad&apikey=123123 ", server.Requests[0]);
        // CallMeBot really answers 203 here.
        status = 203;
        Assert.Contains("not valid", (await Assert.ThrowsAsync<VaultException>(() => AlertSender.Send(target, "x"))).Message);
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
            await AlertSender.Send(target, "hello there");
            Assert.Contains("RCPT TO:<me@example.com>", server.Log);
            Assert.Contains("hello there", server.Log);
        }
        else Assert.Contains("refused the sign-in", (await Assert.ThrowsAsync<VaultException>(() => AlertSender.Send(target, "x"))).Message);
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
        Assert.Contains("on this PC", (await Assert.ThrowsAsync<VaultException>(() => AlertSender.Send(target, "x"))).Message);
        target = target with { TestServer = "http://127.0.0.1:1" };
        Assert.Contains("could not be reached", (await Assert.ThrowsAsync<VaultException>(() => AlertSender.Send(target, "x"))).Message);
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
