using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using TradingPlatform.Application.Interfaces.Notifications;
using TradingPlatform.Infrastructure.Persistence;

namespace TradingPlatform.Infrastructure.Notifications;

public class TelegramAlertService(
    HttpClient httpClient,
    IConfiguration configuration,
    IServiceScopeFactory scopeFactory,
    ILogger<TelegramAlertService> logger) : ITelegramAlertService
{
    private string? GetToken() =>
        (configuration["Notification:TelegramBotToken"] ?? configuration["TELEGRAM_BOT_TOKEN"])?.Trim();

    private string? GetDefaultChatId() =>
        (configuration["Notification:TelegramChatId"] ?? configuration["TELEGRAM_CHAT_ID"])?.Trim();

    private string? GetGroupChatId() =>
        (configuration["Notification:TelegramGroupChatId"] ?? configuration["TELEGRAM_GROUP_CHAT_ID"])?.Trim();

    private async Task<string?> ResolveUserChatIdAsync(Guid userId, CancellationToken ct)
    {
        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TradingDbContext>();
        var user = await db.Users
            .AsNoTracking()
            .Where(u => u.Id == userId)
            .Select(u => new { u.TelegramChatId, u.Email })
            .FirstOrDefaultAsync(ct);

        if (!string.IsNullOrWhiteSpace(user?.TelegramChatId))
            return user.TelegramChatId.Trim();

        // Fallback to configured primary admin Chat ID only for the primary admin email if not yet linked in DB
        if (string.Equals(user?.Email, "hemanthmunikumar@gmail.com", StringComparison.OrdinalIgnoreCase))
            return GetDefaultChatId();

        return null;
    }

    public Task SendMessageAsync(string text, CancellationToken ct = default)
    {
        var chatId = GetDefaultChatId();
        return string.IsNullOrWhiteSpace(chatId)
            ? Task.CompletedTask
            : SendToChatIdAsync(chatId, text, ct);
    }

    public async Task SendToUserAsync(Guid userId, string text, CancellationToken ct = default)
    {
        var chatId = await ResolveUserChatIdAsync(userId, ct);
        if (!string.IsNullOrWhiteSpace(chatId))
            await SendToChatIdAsync(chatId, text, ct);
    }

    public Task SendToGroupAsync(string text, CancellationToken ct = default)
    {
        var groupChatId = GetGroupChatId();
        return string.IsNullOrWhiteSpace(groupChatId)
            ? Task.CompletedTask
            : SendToChatIdAsync(groupChatId, text, ct);
    }

    public async Task SendToChatIdAsync(string chatId, string text, CancellationToken ct = default)
    {
        var token = GetToken();
        if (string.IsNullOrWhiteSpace(token) || string.IsNullOrWhiteSpace(chatId))
            return;

        await PostTelegramAsync(token, "sendMessage", new
        {
            chat_id = chatId.Trim(),
            text,
            parse_mode = "HTML",
            disable_web_page_preview = true
        }, ct);
    }

    public async Task SendApprovalWithRejectButtonAsync(Guid approvalId, string text, Guid? userId = null, CancellationToken ct = default)
    {
        var token = GetToken();
        var chatId = userId.HasValue
            ? await ResolveUserChatIdAsync(userId.Value, ct)
            : GetDefaultChatId();

        if (string.IsNullOrWhiteSpace(token) || string.IsNullOrWhiteSpace(chatId))
            return;

        await PostTelegramAsync(token, "sendMessage", new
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
                        new { text = "✅ ACCEPT ORDER NOW", callback_data = $"accept:{approvalId}" },
                        new { text = "❌ REJECT ORDER NOW", callback_data = $"reject:{approvalId}" }
                    }
                }
            }
        }, ct);
    }

    public async Task AnswerCallbackQueryAsync(string callbackQueryId, string text, CancellationToken ct = default)
    {
        var token = GetToken();
        if (string.IsNullOrWhiteSpace(token) || string.IsNullOrWhiteSpace(callbackQueryId))
            return;

        await PostTelegramAsync(token, "answerCallbackQuery", new
        {
            callback_query_id = callbackQueryId,
            text,
            show_alert = true
        }, ct);
    }

    public async Task RegisterBotCommandsAsync(CancellationToken ct = default)
    {
        var token = GetToken();
        if (string.IsNullOrWhiteSpace(token))
            return;

        await PostTelegramAsync(token, "setMyCommands", new
        {
            commands = new[]
            {
                new { command = "status", description = "Your brokers, funds, NIFTY regime & open positions" },
                new { command = "pnl", description = "Your realized & unrealized P&L across brokers" },
                new { command = "killswitch", description = "Emergency halt all automated trading on your accounts" },
                new { command = "help", description = "Show StrikeSutra bot commands" }
            }
        }, ct);
    }

    private async Task PostTelegramAsync(string token, string method, object payload, CancellationToken ct)
    {
        try
        {
            var url = $"https://api.telegram.org/bot{token}/{method}";
            using var resp = await httpClient.PostAsJsonAsync(url, payload, ct);
            if (!resp.IsSuccessStatusCode)
            {
                var body = await resp.Content.ReadAsStringAsync(ct);
                logger.LogWarning("Telegram {Method} returned {Status}: {Body}", method, resp.StatusCode, body);
            }
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Failed calling Telegram {Method}", method);
        }
    }
}
