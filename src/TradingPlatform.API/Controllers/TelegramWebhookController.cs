using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using TradingPlatform.Application.Interfaces.AI;
using TradingPlatform.Application.Interfaces.Approvals;
using TradingPlatform.Application.Interfaces.Notifications;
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
    [HttpPost("webhook")]
    public async Task<IActionResult> ReceiveUpdate([FromBody] JsonElement update, CancellationToken ct)
    {
        var allowedChatId = (configuration["Notification:TelegramChatId"] ?? configuration["TELEGRAM_CHAT_ID"])?.Trim();
        if (string.IsNullOrWhiteSpace(allowedChatId))
            return Ok();

        try
        {
            // 1. Handle inline button press (e.g., ❌ REJECT ORDER NOW)
            if (update.TryGetProperty("callback_query", out var cq))
            {
                var cqId = cq.TryGetProperty("id", out var idEl) ? idEl.GetString() ?? "" : "";
                var fromId = cq.TryGetProperty("from", out var fEl) && fEl.TryGetProperty("id", out var fid)
                    ? fid.GetRawText()
                    : "";

                if (!string.Equals(fromId, allowedChatId, StringComparison.Ordinal))
                    return Ok();

                var data = cq.TryGetProperty("data", out var dEl) ? dEl.GetString() ?? "" : "";
                if (data.StartsWith("reject:", StringComparison.OrdinalIgnoreCase)
                    && Guid.TryParse(data.AsSpan(7), out var approvalId))
                {
                    var res = await approvalService.RejectApprovalAsync(approvalId, "Rejected via Telegram 1-tap button", null, ct);
                    await telegramService.AnswerCallbackQueryAsync(cqId, res.Message, ct);
                    await telegramService.SendMessageAsync(
                        res.Success
                            ? $"✅ <b>Order Rejected via Telegram</b>\n{res.Message}"
                            : $"ℹ️ <b>Rejection Notice:</b> {res.Message}",
                        ct);
                }
                return Ok();
            }

            // 2. Handle text commands (/status, /pnl, /killswitch, /help)
            if (update.TryGetProperty("message", out var msg))
            {
                var chatId = msg.TryGetProperty("chat", out var cEl) && cEl.TryGetProperty("id", out var cid)
                    ? cid.GetRawText()
                    : "";

                if (!string.Equals(chatId, allowedChatId, StringComparison.Ordinal))
                    return Ok();

                var text = msg.TryGetProperty("text", out var tEl) ? (tEl.GetString() ?? "").Trim() : "";
                var cmd = text.Split(' ', '@')[0].ToLowerInvariant();

                switch (cmd)
                {
                    case "/status":
                        await HandleStatusAsync(ct);
                        break;
                    case "/pnl":
                        await HandlePnlAsync(ct);
                        break;
                    case "/killswitch":
                        await HandleKillSwitchAsync(ct);
                        break;
                    case "/start":
                    case "/help":
                        await telegramService.SendMessageAsync(
                            "🤖 <b>StrikeSutra Bot Commands</b>\n" +
                            "/status — Active broker, funds, NIFTY regime &amp; open positions\n" +
                            "/pnl — Today's realized &amp; unrealized P&amp;L\n" +
                            "/killswitch — Emergency halt all automated trading\n" +
                            "/help — Show this command list\n\n" +
                            "<i>Tip: Tap the Telegram Menu (/) button anytime so you never need to memorize commands.</i>",
                            ct);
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

    private async Task HandleStatusAsync(CancellationToken ct)
    {
        var account = await dbContext.TradingAccounts
            .AsNoTracking()
            .Include(a => a.BrokerConnection).ThenInclude(b => b.BrokerProvider)
            .Include(a => a.Configuration)
            .Where(a => a.IsActive && a.BrokerConnection.IsActive)
            .OrderByDescending(a => a.TradingMode == Domain.Enums.TradingMode.Live)
            .FirstOrDefaultAsync(ct);

        var regime = await indiaDayTraderService.GetNiftyRegimeAsync(ct);

        if (account == null)
        {
            await telegramService.SendMessageAsync(
                $"📊 <b>StrikeSutra Status</b>\nNo active enabled broker.\nNIFTY 50: <b>{regime.Regime}</b> ({regime.ChangePercent:+0.00;-0.00}%)",
                ct);
            return;
        }

        var openCount = await dbContext.Positions
            .CountAsync(p => p.TradingAccountId == account.Id && p.TradingMode == account.TradingMode && p.IsOpen, ct);
        var kill = account.Configuration?.KillSwitchActive == true ? "🛑 ACTIVE" : "🟢 Armed";

        await telegramService.SendMessageAsync(
            $"📊 <b>StrikeSutra Status</b>\n" +
            $"Broker: <b>{account.BrokerConnection.DisplayName}</b> ({account.TradingMode})\n" +
            $"Available Funds: <b>₹{account.AvailableFunds:N2}</b>\n" +
            $"Open Positions: <b>{openCount}</b>\n" +
            $"Kill Switch: {kill}\n" +
            $"NIFTY 50: <b>{regime.Regime}</b> ({regime.Price:N2}, {regime.ChangePercent:+0.00;-0.00}%)",
            ct);
    }

    private async Task HandlePnlAsync(CancellationToken ct)
    {
        var account = await dbContext.TradingAccounts
            .AsNoTracking()
            .Include(a => a.BrokerConnection)
            .Where(a => a.IsActive && a.BrokerConnection.IsActive)
            .OrderByDescending(a => a.TradingMode == Domain.Enums.TradingMode.Live)
            .FirstOrDefaultAsync(ct);

        if (account == null)
        {
            await telegramService.SendMessageAsync("No active broker account found.", ct);
            return;
        }

        var openPositions = await dbContext.Positions
            .AsNoTracking()
            .Where(p => p.TradingAccountId == account.Id && p.TradingMode == account.TradingMode && p.IsOpen)
            .ToListAsync(ct);

        var unrealized = openPositions.Sum(p => (p.CurrentPrice - p.AverageBuyPrice) * p.Quantity);
        var realized = openPositions.Sum(p => p.RealizedNetPnL);

        await telegramService.SendMessageAsync(
            $"💰 <b>StrikeSutra P&amp;L ({account.TradingMode})</b>\n" +
            $"Open Positions: <b>{openPositions.Count}</b>\n" +
            $"Unrealized P&amp;L: <b>₹{unrealized:+N2;-N2;0.00}</b>\n" +
            $"Realized P&amp;L: <b>₹{realized:+N2;-N2;0.00}</b>",
            ct);
    }

    private async Task HandleKillSwitchAsync(CancellationToken ct)
    {
        var configs = await dbContext.AccountConfigurations
            .Where(c => c.TradingAccount.IsActive && c.TradingAccount.BrokerConnection.IsActive)
            .ToListAsync(ct);

        foreach (var c in configs)
        {
            c.KillSwitchActive = true;
        }
        await dbContext.SaveChangesAsync(ct);

        await telegramService.SendMessageAsync(
            "🛑 <b>KILL SWITCH ACTIVATED</b>\nAll automated scanning and new BUY/SELL executions are now halted.\nRe-enable from Risk &amp; Strategy when ready.",
            ct);
    }
}
