using System.Net;
using System.Net.Http.Json;
using System.Net.Mail;
using System.Net.Mime;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace PasswordManager.Core;

/// <summary>Sends alert text through the chosen service. Failures are <see cref="VaultException"/>s that never contain the secret.</summary>
public static class AlertSender
{
    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(30) };

    /// <summary>Checks and tidies what the user typed. For Telegram, also finds the chat that messaged the bot.</summary>
    public static async Task<AlertTarget> Prepare(AlertChannel channel, string address, string secret, string? testServer = null)
    {
        address = address.Trim();
        secret = Regex.Replace(secret, @"\s", "");
        switch (channel)
        {
            case AlertChannel.Telegram:
                if (!Regex.IsMatch(secret, @"^\d+:[A-Za-z0-9_-]{30,}$"))
                    throw new VaultException("That is not a complete bot token. Copy the whole token from BotFather.");
                return await FindTelegramChat(secret, testServer);
            case AlertChannel.Gmail:
                if (!MailAddress.TryCreate(address, out var mail) || mail.Address != address)
                    throw new VaultException("Enter your full Gmail address.");
                if (!Regex.IsMatch(secret, "^[A-Za-z]{16}$"))
                    throw new VaultException("Enter the 16-letter app password from Google, not your normal Gmail password.");
                return new(channel, address, secret, address, testServer);
            default:
                address = Regex.Replace(address, @"[\s().-]", "");
                if (!Regex.IsMatch(address, @"^\+[1-9]\d{7,14}$"))
                    throw new VaultException("Enter your WhatsApp number starting with + and the country code.");
                if (secret.Length == 0) throw new VaultException("Enter the API key that CallMeBot sent you.");
                return new(channel, address, secret, address, testServer);
        }
    }

    public static Task Send(AlertTarget target, AlertMessage message) => Friendly(target.Channel, () => target.Channel switch
    {
        AlertChannel.Telegram => Telegram(target.Secret, "sendMessage",
            new { chat_id = target.Address, text = message.TelegramHtml(), parse_mode = "HTML", disable_web_page_preview = true }, target.TestServer),
        AlertChannel.Gmail => SendMail(target, message),
        _ => SendWhatsApp(target, message.WhatsApp())
    });

    static async Task SendWhatsApp(AlertTarget target, string text)
    {
        // CallMeBot only accepts its key in the address of the request.
        using var response = await Http.GetAsync(Server(target.TestServer, "https://api.callmebot.com") +
            $"/whatsapp.php?phone={Uri.EscapeDataString(target.Address)}&text={Uri.EscapeDataString(text)}&apikey={Uri.EscapeDataString(target.Secret)}");
        // It answers 203, not an error code, when the key is wrong.
        if (response.StatusCode == HttpStatusCode.OK) return;
        var body = await response.Content.ReadAsStringAsync();
        throw new VaultException(body.Contains("APIKey is invalid", StringComparison.OrdinalIgnoreCase)
            ? "CallMeBot says the API key is not valid for this number."
            : $"CallMeBot did not accept the message (code {(int)response.StatusCode}).");
    }

    static async Task<AlertTarget> FindTelegramChat(string token, string? testServer)
    {
        AlertTarget? found = null;
        await Friendly(AlertChannel.Telegram, async () =>
        {
            var updates = await Telegram(token, "getUpdates", new { }, testServer);
            foreach (var update in updates.EnumerateArray())
            {
                if (!update.TryGetProperty("message", out var message)) continue;
                var chat = message.GetProperty("chat");
                if (chat.GetProperty("type").GetString() != "private") continue;
                var name = chat.TryGetProperty("first_name", out var first) ? first.GetString() : "";
                if (chat.TryGetProperty("username", out var user)) name += $" (@{user.GetString()})";
                found = new(AlertChannel.Telegram, chat.GetProperty("id").GetInt64().ToString(), token, name!.Trim(), testServer);
            }
        });
        return found ?? throw new VaultException("Your bot has no message from you yet. Open it in Telegram, press Start, send it any message, then try again.");
    }

    static async Task<JsonElement> Telegram(string token, string method, object body, string? testServer)
    {
        using var response = await Http.PostAsJsonAsync($"{Server(testServer, "https://api.telegram.org")}/bot{token}/{method}", body);
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        if (json.GetProperty("ok").GetBoolean()) return json.GetProperty("result");
        throw new VaultException(response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.NotFound
            ? "Telegram does not recognise that bot token."
            : "Telegram did not accept the message: " + json.GetProperty("description").GetString());
    }

    static async Task SendMail(AlertTarget target, AlertMessage message)
    {
        var test = target.TestServer == null ? null : new Uri(Server(target.TestServer, ""));
        using var smtp = new SmtpClient(test?.Host ?? "smtp.gmail.com", test?.Port ?? 587)
        {
            EnableSsl = test == null,
            Credentials = new NetworkCredential(target.Address, target.Secret)
        };
        // Quoted-printable keeps the text readable in the raw mail while allowing emoji.
        using var mail = new MailMessage(target.Address, target.Address)
        {
            Subject = message.Subject, SubjectEncoding = Encoding.UTF8,
            Body = message.Text(), BodyEncoding = Encoding.UTF8, BodyTransferEncoding = TransferEncoding.QuotedPrintable
        };
        var html = AlternateView.CreateAlternateViewFromString(message.Html(), Encoding.UTF8, "text/html");
        html.TransferEncoding = TransferEncoding.QuotedPrintable;
        mail.AlternateViews.Add(html);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await smtp.SendMailAsync(mail, timeout.Token);
    }

    static string Server(string? testServer, string real)
    {
        if (testServer == null) return real;
        if (!new Uri(testServer).IsLoopback) throw new VaultException("The test server must be on this PC.");
        return testServer.TrimEnd('/');
    }

    static async Task Friendly(AlertChannel channel, Func<Task> work)
    {
        var service = channel == AlertChannel.WhatsApp ? "CallMeBot" : channel.ToString();
        try { await work(); }
        // .NET ignores a refused sign-in and carries on, at which point Gmail often just hangs up.
        catch (SmtpException e) when (e.Message.Contains("5.7.") || e.InnerException is IOException { InnerException: null })
        {
            throw new VaultException("Gmail refused the sign-in. Check the address and the app password.", e);
        }
        catch (Exception e) when (e is HttpRequestException or SmtpException or OperationCanceledException)
        {
            throw new VaultException($"{service} could not be reached. Check the internet connection and try again.", e);
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException or NotSupportedException)
        {
            throw new VaultException($"{service} sent an answer this app does not understand.", e);
        }
    }
}
