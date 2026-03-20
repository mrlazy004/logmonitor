using MassTransit;
using ProcessingService.Services;
using SharedModels;

namespace ProcessingService.Consumers;

public class LogEntryConsumer : IConsumer<LogEntry>
{
    private readonly ILogProcessingService _processingService;
    private readonly ILogger<LogEntryConsumer> _logger;

    public LogEntryConsumer(ILogProcessingService processingService, ILogger<LogEntryConsumer> logger)
    {
        _processingService = processingService;
        _logger = logger;
    }

    public async Task Consume(ConsumeContext<LogEntry> context)
    {
        var entry = context.Message;
        _logger.LogInformation("Processing log {Id} from {Service}", entry.Id, entry.ServiceName);

        try
        {
            await _processingService.ProcessAsync(entry);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to process log {Id}", entry.Id);
            throw; // Let MassTransit retry
        }
    }
}
