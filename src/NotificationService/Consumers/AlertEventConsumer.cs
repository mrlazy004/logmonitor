using MassTransit;
using NotificationService.Services;
using SharedModels;

namespace NotificationService.Consumers;

public class AlertEventConsumer : IConsumer<AlertEvent>
{
    private readonly INotificationDispatcher _dispatcher;
    private readonly ILogger<AlertEventConsumer> _logger;

    public AlertEventConsumer(INotificationDispatcher dispatcher, ILogger<AlertEventConsumer> logger)
    {
        _dispatcher = dispatcher;
        _logger = logger;
    }

    public async Task Consume(ConsumeContext<AlertEvent> context)
    {
        var alert = context.Message;
        _logger.LogInformation("Received alert {Id}: {AlertType} for {Service} [{Severity}]",
            alert.Id, alert.AlertType, alert.ServiceName, alert.Severity);

        await _dispatcher.DispatchAsync(alert);
    }
}
