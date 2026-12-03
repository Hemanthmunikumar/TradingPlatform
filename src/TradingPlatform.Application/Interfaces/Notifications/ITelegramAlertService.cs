namespace TradingPlatform.Application.Interfaces.Notifications;

public interface ITelegramAlertService
{
    Task SendMessageAsync(string text, CancellationToken ct = default);
}
