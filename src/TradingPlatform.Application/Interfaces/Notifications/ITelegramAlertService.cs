namespace TradingPlatform.Application.Interfaces.Notifications;

public interface ITelegramAlertService
{
    Task SendMessageAsync(string text, CancellationToken ct = default);
    Task SendApprovalWithRejectButtonAsync(Guid approvalId, string text, CancellationToken ct = default);
    Task AnswerCallbackQueryAsync(string callbackQueryId, string text, CancellationToken ct = default);
    Task RegisterBotCommandsAsync(CancellationToken ct = default);
}
