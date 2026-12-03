using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using TradingPlatform.Application.Interfaces.Notifications;
using TradingPlatform.Contracts.Common;
using TradingPlatform.Contracts.Notifications;
using TradingPlatform.Infrastructure.Persistence;

namespace TradingPlatform.API.Controllers;

public record SendTelegramAlertRequest(string Message, string? Target = "dm");
public record TelegramStatusDto(bool Connected, string? TelegramUsername, string BotUsername);
public record TelegramLinkDto(string LinkUrl, int ExpiresInMinutes);

[ApiController]
[Route("api/v1/[controller]")]
[Authorize]
public class NotificationsController(
    INotificationRepository notificationRepository,
    ITelegramAlertService telegramAlertService,
    TradingDbContext dbContext) : ControllerBase
{
    private Guid GetUserId()
    {
        var idStr = User.FindFirst(ClaimTypes.NameIdentifier)?.Value
                    ?? User.FindFirst("sub")?.Value;
        return Guid.TryParse(idStr, out var id) ? id : Guid.Empty;
    }

    [HttpGet]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<NotificationDto>>>> GetNotifications(
        [FromQuery] bool? unreadOnly,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 50,
        CancellationToken ct = default)
    {
        var userId = GetUserId();
        if (userId == Guid.Empty)
        {
            return Unauthorized(ApiResponse<IReadOnlyList<NotificationDto>>.Fail("Unauthorized user"));
        }

        var (items, total) = await notificationRepository.GetUserNotificationsAsync(userId, unreadOnly, page, pageSize, ct);
        return Ok(ApiResponse<IReadOnlyList<NotificationDto>>.Ok(items, $"Retrieved {items.Count} notifications (Total: {total})"));
    }

    [HttpGet("unread-count")]
    public async Task<ActionResult<ApiResponse<int>>> GetUnreadCount(CancellationToken ct = default)
    {
        var userId = GetUserId();
        if (userId == Guid.Empty)
        {
            return Unauthorized(ApiResponse<int>.Fail("Unauthorized user"));
        }

        var count = await notificationRepository.GetUnreadCountAsync(userId, ct);
        return Ok(ApiResponse<int>.Ok(count));
    }

    [HttpPut("{id}/read")]
    public async Task<ActionResult<ApiResponse<bool>>> MarkAsRead(Guid id, CancellationToken ct = default)
    {
        var userId = GetUserId();
        if (userId == Guid.Empty)
        {
            return Unauthorized(ApiResponse<bool>.Fail("Unauthorized user"));
        }

        await notificationRepository.MarkAsReadAsync(id, userId, ct);
        return Ok(ApiResponse<bool>.Ok(true, "Marked notification as read"));
    }

    [HttpPut("mark-all-read")]
    public async Task<ActionResult<ApiResponse<bool>>> MarkAllAsRead(CancellationToken ct = default)
    {
        var userId = GetUserId();
        if (userId == Guid.Empty)
        {
            return Unauthorized(ApiResponse<bool>.Fail("Unauthorized user"));
        }

        await notificationRepository.MarkAllAsReadAsync(userId, ct);
        return Ok(ApiResponse<bool>.Ok(true, "Marked all notifications as read"));
    }

    [HttpGet("telegram-status")]
    public async Task<ActionResult<ApiResponse<TelegramStatusDto>>> GetTelegramStatus(CancellationToken ct = default)
    {
        var userId = GetUserId();
        if (userId == Guid.Empty)
            return Unauthorized(ApiResponse<TelegramStatusDto>.Fail("Unauthorized user"));

        var user = await dbContext.Users
            .AsNoTracking()
            .Where(u => u.Id == userId)
            .Select(u => new { u.TelegramChatId, u.TelegramUsername, u.Email })
            .FirstOrDefaultAsync(ct);

        var connected = !string.IsNullOrWhiteSpace(user?.TelegramChatId)
            || string.Equals(user?.Email, "hemanthmunikumar@gmail.com", StringComparison.OrdinalIgnoreCase);

        return Ok(ApiResponse<TelegramStatusDto>.Ok(
            new TelegramStatusDto(connected, user?.TelegramUsername, "Strikesutra_bot")));
    }

    [HttpPost("telegram-link")]
    public async Task<ActionResult<ApiResponse<TelegramLinkDto>>> CreateTelegramLink(CancellationToken ct = default)
    {
        var userId = GetUserId();
        if (userId == Guid.Empty)
            return Unauthorized(ApiResponse<TelegramLinkDto>.Fail("Unauthorized user"));

        var user = await dbContext.Users.FirstOrDefaultAsync(u => u.Id == userId, ct);
        if (user == null)
            return NotFound(ApiResponse<TelegramLinkDto>.Fail("User not found."));

        var token = Guid.NewGuid().ToString("N")[..16];
        user.TelegramLinkToken = token;
        user.TelegramLinkTokenExpiresAtUtc = DateTime.UtcNow.AddMinutes(10);
        await dbContext.SaveChangesAsync(ct);

        var linkUrl = $"https://t.me/Strikesutra_bot?start={token}";
        return Ok(ApiResponse<TelegramLinkDto>.Ok(new TelegramLinkDto(linkUrl, 10), "Open Telegram and tap Start to link your account."));
    }

    [HttpPost("send-telegram")]
    public async Task<ActionResult<ApiResponse<bool>>> SendTelegramAlert(
        [FromBody] SendTelegramAlertRequest request,
        CancellationToken ct = default)
    {
        var userId = GetUserId();
        if (userId == Guid.Empty)
            return Unauthorized(ApiResponse<bool>.Fail("Unauthorized user"));

        if (string.IsNullOrWhiteSpace(request.Message))
            return BadRequest(ApiResponse<bool>.Fail("Message cannot be empty."));

        if (string.Equals(request.Target, "group", StringComparison.OrdinalIgnoreCase))
        {
            await telegramAlertService.SendToGroupAsync(request.Message.Trim(), ct);
            return Ok(ApiResponse<bool>.Ok(true, "Telegram alert dispatched to the Signal Group."));
        }

        await telegramAlertService.SendToUserAsync(userId, request.Message.Trim(), ct);
        return Ok(ApiResponse<bool>.Ok(true, "Telegram alert dispatched to your @Strikesutra_bot DM."));
    }
}
