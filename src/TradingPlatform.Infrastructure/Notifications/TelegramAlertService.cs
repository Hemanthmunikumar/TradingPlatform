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
    private (string? Token, string? ChatId) GetCredentials() =>
        (configuration["Notification:TelegramBotToken"] ?? configuration["TELEGRAM_BOT_TOKEN"],
         configuration["Notification:TelegramChatId"] ?? configuration["TELEGRAM_CHAT_ID"]);

    public async Task SendMessageAsync(string text, CancellationToken ct = default)
    {
        var (token, chatId) = GetCredentials();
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

    public async Task SendApprovalWithRejectButtonAsync(Guid approvalId, string text, CancellationToken ct = default)
    {
        var (token, chatId) = GetCredentials();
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
                disable_web_page_preview = true,
                reply_markup = new
                {
                    inline_keyboard = new[]
                    {
                        new[]
                        {
                            new { text = "❌ REJECT ORDER NOW", callback_data = $"reject:{approvalId}" }
                        }
                    }
                }
            }, ct);

            if (!resp.IsSuccessStatusCode)
            {
                var body = await resp.Content.ReadAsStringAsync(ct);
                logger.LogWarning("Telegram sendApproval returned {Status}: {Body}", resp.StatusCode, body);
            }
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Failed sending Telegram approval button");
        }
    }

    public async Task AnswerCallbackQueryAsync(string callbackQueryId, string text, CancellationToken ct = default)
    {
        var (token, _) = GetCredentials();
        if (string.IsNullOrWhiteSpace(token) || string.IsNullOrWhiteSpace(callbackQueryId))
            return;

        try
        {
            var url = $"https://api.telegram.org/bot{token.Trim()}/answerCallbackQuery";
            await httpClient.PostAsJsonAsync(url, new
            {
                callback_query_id = callbackQueryId,
                text,
                show_alert = true
            }, ct);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Failed answering Telegram callback query");
        }
    }

    public async Task RegisterBotCommandsAsync(CancellationToken ct = default)
    {
        var (token, _) = GetCredentials();
        if (string.IsNullOrWhiteSpace(token))
            return;

        try
        {
            var url = $"https://api.telegram.org/bot{token.Trim()}/setMyCommands";
            await httpClient.PostAsJsonAsync(url, new
            {
                commands = new[]
                {
                    new { command = "status", description = "Active broker, funds, NIFTY regime & open positions" },
                    new { command = "pnl", description = "Today's realized & unrealized P&L" },
                    new { command = "killswitch", description = "Emergency halt all automated trading" },
                    new { command = "help", description = "Show all StrikeSutra bot commands" }
                }
            }, ct);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Failed registering Telegram bot commands");
        }
    }
}
