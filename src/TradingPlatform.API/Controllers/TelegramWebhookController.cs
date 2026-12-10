using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using TradingPlatform.Application.Interfaces.AI;
using TradingPlatform.Application.Interfaces.Approvals;
using TradingPlatform.Application.Interfaces.Notifications;
using TradingPlatform.Domain.Entities;
using TradingPlatform.Infrastructure.Persistence;

namespace TradingPlatform.API.Controllers;

[ApiController]
[Route("api/v1/telegram")]
[AllowAnonymous]
public class TelegramWebhookController(
    IConfiguration configuration,
    TradingDbContext dbContext,
    ITradeApprovalService approvalService,
    IIndiaDayTraderService indiaDayTraderService,
    ITelegramAlertService telegramService,
    ILogger<TelegramWebhookController> logger) : ControllerBase
{
    private string? GetDefaultAdminChatId() =>
        (configuration["Notification:TelegramChatId"] ?? configuration["TELEGRAM_CHAT_ID"])?.Trim();

    [HttpPost("webhook")]
    public async Task<IActionResult> ReceiveUpdate([FromBody] JsonElement update, CancellationToken ct)
    {
        try
        {
            // 1. Handle inline button press (e.g., ❌ REJECT ORDER NOW)
            if (update.TryGetProperty("callback_query", out var cq))
            {
                await HandleCallbackQueryAsync(cq, ct);
                return Ok();
            }

            // 2. Handle text commands (/start, /status, /pnl, /killswitch, /help) in private DMs only
            if (update.TryGetProperty("message", out var msg))
            {
                var chatType = msg.TryGetProperty("chat", out var cEl) && cEl.TryGetProperty("type", out var ctEl)
                    ? ctEl.GetString() ?? ""
                    : "";
                var chatId = msg.TryGetProperty("chat", out cEl) && cEl.TryGetProperty("id", out var cid)
                    ? cid.GetRawText().Trim('"')
                    : "";

                if (string.IsNullOrWhiteSpace(chatId) || !string.Equals(chatType, "private", StringComparison.OrdinalIgnoreCase))
                {
                    // Never execute personal commands or leak personal data in group chats
                    return Ok();
                }

                var text = msg.TryGetProperty("text", out var tEl) ? (tEl.GetString() ?? "").Trim() : "";
                if (string.IsNullOrWhiteSpace(text))
                    return Ok();

                var parts = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                var cmd = parts[0].Split('@')[0].ToLowerInvariant();

                if (cmd == "/start" && parts.Length > 1)
                {
                    var username = msg.TryGetProperty("from", out var fEl) && fEl.TryGetProperty("username", out var uEl)
                        ? uEl.GetString()
                        : null;
                    await HandleLinkTokenAsync(chatId, username, parts[1].Trim(), ct);
                    return Ok();
                }

                if (cmd is "/start" or "/help")
                {
                    await telegramService.SendToChatIdAsync(chatId,
                        "🤖 <b>StrikeSutra Bot Commands</b>\n" +
                        "/status — Your brokers, funds, NIFTY regime &amp; open positions\n" +
                        "/pnl — Your realized &amp; unrealized P&amp;L across brokers\n" +
                        "/killswitch — Emergency halt all automated trading on your accounts\n" +
                        "/help — Show this command list\n\n" +
                        "<i>Tip: Tap the Telegram Menu (/) button anytime so you never need to memorize commands.</i>",
                        ct);
                    return Ok();
                }

                var user = await ResolveUserByChatIdAsync(chatId, ct);
                if (user == null)
                {
                    await telegramService.SendToChatIdAsync(chatId,
                        "🔗 Your Telegram is not linked to a StrikeSutra login yet.\nOpen <b>Risk &amp; Strategy</b> in StrikeSutra and click <b>Connect My Telegram</b>.",
                        ct);
                    return Ok();
                }

                switch (cmd)
                {
                    case "/status":
                        await HandleStatusAsync(user, chatId, ct);
                        break;
                    case "/pnl":
                        await HandlePnlAsync(user, chatId, ct);
                        break;
                    case "/killswitch":
                        await HandleKillSwitchAsync(user, chatId, ct);
                        break;
                }
            }
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Error processing Telegram webhook update");
        }

        return Ok();
    }

    private async Task HandleCallbackQueryAsync(JsonElement cq, CancellationToken ct)
    {
        var cqId = cq.TryGetProperty("id", out var idEl) ? idEl.GetString() ?? "" : "";
        var fromId = cq.TryGetProperty("from", out var fEl) && fEl.TryGetProperty("id", out var fid)
            ? fid.GetRawText().Trim('"')
            : "";
        var data = cq.TryGetProperty("data", out var dEl) ? dEl.GetString() ?? "" : "";

        var isAccept = data.StartsWith("accept:", StringComparison.OrdinalIgnoreCase);
        var isReject = data.StartsWith("reject:", StringComparison.OrdinalIgnoreCase);
        if ((!isAccept && !isReject) || !Guid.TryParse(data.AsSpan(7), out var approvalId))
            return;

        var approval = await dbContext.PendingTradeApprovals
            .AsNoTracking()
            .FirstOrDefaultAsync(p => p.Id == approvalId, ct);

        if (approval == null)
        {
            await telegramService.AnswerCallbackQueryAsync(cqId, "Trade approval not found.", ct);
            return;
        }

        var owner = await dbContext.Users
            .AsNoTracking()
            .FirstOrDefaultAsync(u => u.Id == approval.UserId, ct);

        var defaultAdminChatId = GetDefaultAdminChatId();
        var isOwner = owner != null && (
            string.Equals(owner.TelegramChatId, fromId, StringComparison.Ordinal) ||
            (string.IsNullOrWhiteSpace(owner.TelegramChatId)
                && string.Equals(owner.Email, "hemanthmunikumar@gmail.com", StringComparison.OrdinalIgnoreCase)
                && string.Equals(fromId, defaultAdminChatId, StringComparison.Ordinal)));

        if (!isOwner)
        {
            await telegramService.AnswerCallbackQueryAsync(cqId, "⛔ Only the account owner can decide this order.", ct);
            return;
        }

        if (isAccept)
        {
            var acceptRes = await approvalService.AcceptApprovalAsync(approvalId, "Accepted via Telegram 1-tap button", owner!.Id, ct);
            await telegramService.AnswerCallbackQueryAsync(cqId, acceptRes.Message, ct);
            await telegramService.SendToChatIdAsync(fromId,
                acceptRes.Success
                    ? $"✅ <b>Order Accepted &amp; Placed via Telegram</b>\n{approval.Symbol} × {approval.Quantity}: {acceptRes.Message}"
                    : $"⚠️ <b>Accept Failed:</b> {acceptRes.Message}",
                ct);
            return;
        }

        var res = await approvalService.RejectApprovalAsync(approvalId, "Rejected via Telegram 1-tap button", owner!.Id, ct);
        await telegramService.AnswerCallbackQueryAsync(cqId, res.Message, ct);
        await telegramService.SendToChatIdAsync(fromId,
            res.Success
                ? $"✅ <b>Order Rejected via Telegram</b>\n{approval.Symbol}: {res.Message}"
                : $"ℹ️ <b>Rejection Notice:</b> {res.Message}",
            ct);
    }

    private async Task HandleLinkTokenAsync(string chatId, string? username, string token, CancellationToken ct)
    {
        var user = await dbContext.Users
            .FirstOrDefaultAsync(u => u.TelegramLinkToken == token && u.TelegramLinkTokenExpiresAtUtc > DateTime.UtcNow, ct);

        if (user == null)
        {
            await telegramService.SendToChatIdAsync(chatId,
                "⚠️ This Telegram link token is invalid or expired. Please click <b>Connect My Telegram</b> again in Risk &amp; Strategy.",
                ct);
            return;
        }

        user.TelegramChatId = chatId;
        user.TelegramUsername = username;
        user.TelegramLinkToken = null;
        user.TelegramLinkTokenExpiresAtUtc = null;
        await dbContext.SaveChangesAsync(ct);

        await telegramService.SendToChatIdAsync(chatId,
            $"✅ <b>Telegram Connected!</b>\nLinked to <b>{user.Email}</b>.\nYou will now receive your personal trade approvals, fills, and EOD P&amp;L here. Tap <b>/</b> to use /status, /pnl, or /killswitch.",
            ct);
    }

    private async Task<User?> ResolveUserByChatIdAsync(string chatId, CancellationToken ct)
    {
        var user = await dbContext.Users
            .FirstOrDefaultAsync(u => u.IsActive && u.TelegramChatId == chatId, ct);
        if (user != null)
            return user;

        var defaultAdminChatId = GetDefaultAdminChatId();
        if (!string.IsNullOrWhiteSpace(defaultAdminChatId) && string.Equals(chatId, defaultAdminChatId, StringComparison.Ordinal))
        {
            var admin = await dbContext.Users
                .FirstOrDefaultAsync(u => u.IsActive && u.Email == "hemanthmunikumar@gmail.com", ct);
            if (admin != null && string.IsNullOrWhiteSpace(admin.TelegramChatId))
            {
                admin.TelegramChatId = chatId;
                await dbContext.SaveChangesAsync(ct);
                return admin;
            }
        }

        return null;
    }

    private async Task HandleStatusAsync(User user, string chatId, CancellationToken ct)
    {
        var accounts = await dbContext.TradingAccounts
            .AsNoTracking()
            .Include(a => a.BrokerConnection).ThenInclude(b => b.BrokerProvider)
            .Include(a => a.Configuration)
            .Where(a => a.UserId == user.Id && a.IsActive && a.BrokerConnection.IsActive)
            .OrderByDescending(a => a.TradingMode == Domain.Enums.TradingMode.Live)
            .ToListAsync(ct);

        var regime = await indiaDayTraderService.GetNiftyRegimeAsync(ct);

        if (accounts.Count == 0)
        {
            await telegramService.SendToChatIdAsync(chatId,
                $"📊 <b>StrikeSutra Status ({user.Email})</b>\nNo active enabled brokers.\nNIFTY 50: <b>{regime.Regime}</b> ({regime.ChangePercent:+0.00;-0.00}%)",
                ct);
            return;
        }

        var sb = new StringBuilder();
        sb.AppendLine($"📊 <b>StrikeSutra Status</b> (<i>{user.Email}</i>)");
        sb.AppendLine($"NIFTY 50: <b>{regime.Regime}</b> ({regime.Price:N2}, {regime.ChangePercent:+0.00;-0.00}%)");

        foreach (var account in accounts)
        {
            var openCount = await dbContext.Positions
                .CountAsync(p => p.TradingAccountId == account.Id && p.TradingMode == account.TradingMode && p.IsOpen, ct);
            var kill = account.Configuration?.KillSwitchActive == true ? "🛑 ACTIVE" : "🟢 Armed";
            sb.AppendLine($"\n🏦 <b>{account.BrokerConnection.DisplayName}</b> ({account.TradingMode})");
            sb.AppendLine($"• Funds: <b>₹{account.AvailableFunds:N2}</b> | Open Pos: <b>{openCount}</b> | {kill}");
        }

        await telegramService.SendToChatIdAsync(chatId, sb.ToString().TrimEnd(), ct);
    }

    private async Task HandlePnlAsync(User user, string chatId, CancellationToken ct)
    {
        var accounts = await dbContext.TradingAccounts
            .AsNoTracking()
            .Include(a => a.BrokerConnection)
            .Where(a => a.UserId == user.Id && a.IsActive && a.BrokerConnection.IsActive)
            .OrderByDescending(a => a.TradingMode == Domain.Enums.TradingMode.Live)
            .ToListAsync(ct);

        if (accounts.Count == 0)
        {
            await telegramService.SendToChatIdAsync(chatId, "No active broker accounts found.", ct);
            return;
        }

        var sb = new StringBuilder();
        sb.AppendLine($"💰 <b>StrikeSutra P&amp;L</b> (<i>{user.Email}</i>)");

        foreach (var account in accounts)
        {
            var openPositions = await dbContext.Positions
                .AsNoTracking()
                .Where(p => p.TradingAccountId == account.Id && p.TradingMode == account.TradingMode && p.IsOpen)
                .ToListAsync(ct);

            var unrealized = openPositions.Sum(p => (p.CurrentPrice - p.AverageBuyPrice) * p.Quantity);
            var realized = openPositions.Sum(p => p.RealizedNetPnL);
            sb.AppendLine($"\n🏦 <b>{account.BrokerConnection.DisplayName}</b> ({account.TradingMode})");
            sb.AppendLine($"• Open: <b>{openPositions.Count}</b> | Realized: <b>₹{realized:+N2;-N2;0.00}</b> | Unrealized: <b>₹{unrealized:+N2;-N2;0.00}</b>");
        }

        await telegramService.SendToChatIdAsync(chatId, sb.ToString().TrimEnd(), ct);
    }

    private async Task HandleKillSwitchAsync(User user, string chatId, CancellationToken ct)
    {
        var configs = await dbContext.AccountConfigurations
            .Where(c => c.UserId == user.Id && c.TradingAccount.IsActive && c.TradingAccount.BrokerConnection.IsActive)
            .ToListAsync(ct);

        foreach (var c in configs)
        {
            c.KillSwitchActive = true;
        }
        await dbContext.SaveChangesAsync(ct);

        await telegramService.SendToChatIdAsync(chatId,
            $"🛑 <b>KILL SWITCH ACTIVATED</b>\nAll automated scanning and new BUY/SELL executions for <b>{user.Email}</b> ({configs.Count} broker account(s)) are now halted.\nRe-enable from Risk &amp; Strategy when ready.",
            ct);
    }
}
