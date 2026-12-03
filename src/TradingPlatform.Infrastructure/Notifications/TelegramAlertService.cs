using System.Net.Http.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using TradingPlatform.Application.Interfaces.Notifications;

namespace TradingPlatform.Infrastructure.Notifications;

public class TelegramAlertService(
    HttpClient httpClient,
    IConfiguration configuration,
    ILogger<TelegramAlertService> logger) : ITelegramAlertService
{
    public async Task SendMessageAsync(string text, CancellationToken ct = default)
    {
        var token = configuration["Notification:TelegramBotToken"] ?? configuration["TELEGRAM_BOT_TOKEN"];
        var chatId = configuration["Notification:TelegramChatId"] ?? configuration["TELEGRAM_CHAT_ID"];

        if (string.IsNullOrWhiteSpace(token) || string.IsNullOrWhiteSpace(chatId))
            return;

        try
        {
            var url = $"https://api.telegram.org/bot{token.Trim()}/sendMessage";
            using var resp = await httpClient.PostAsJsonAsync(url, new
            {
                chat_id = chatId.Trim(),
                text,
                parse_mode = "HTML",
                disable_web_page_preview = true
            }, ct);

            if (!resp.IsSuccessStatusCode)
            {
                var body = await resp.Content.ReadAsStringAsync(ct);
                logger.LogWarning("Telegram sendMessage returned {Status}: {Body}", resp.StatusCode, body);
            }
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Failed sending Telegram alert");
        }
    }
}
