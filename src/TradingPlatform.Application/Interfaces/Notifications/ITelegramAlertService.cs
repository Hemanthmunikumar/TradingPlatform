namespace TradingPlatform.Application.Interfaces.Notifications;

public interface ITelegramAlertService
{
    Task SendMessageAsync(string text, CancellationToken ct = default);
    Task SendToChatIdAsync(string chatId, string text, CancellationToken ct = default);
    Task SendToUserAsync(Guid userId, string text, CancellationToken ct = default);
    Task SendToGroupAsync(string text, CancellationToken ct = default);
    Task SendApprovalWithRejectButtonAsync(Guid approvalId, string text, Guid? userId = null, CancellationToken ct = default);
    Task AnswerCallbackQueryAsync(string callbackQueryId, string text, CancellationToken ct = default);
    Task RegisterBotCommandsAsync(CancellationToken ct = default);
}
