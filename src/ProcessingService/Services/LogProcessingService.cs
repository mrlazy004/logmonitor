using MassTransit;
using MongoDB.Driver;
using SharedModels;

namespace ProcessingService.Services;

public interface ILogProcessingService
{
    Task<ProcessedLogMessage> ProcessAsync(LogEntry entry);
}

public class LogProcessingService : ILogProcessingService
{
    private readonly IAnomalyDetector _anomalyDetector;
    private readonly IMongoClient _mongoClient;
    private readonly IPublishEndpoint _bus;
    private readonly IConfiguration _config;
    private readonly ILogger<LogProcessingService> _logger;

    public LogProcessingService(
        IAnomalyDetector anomalyDetector,
        IMongoClient mongoClient,
        IPublishEndpoint bus,
        IConfiguration config,
        ILogger<LogProcessingService> logger)
    {
        _anomalyDetector = anomalyDetector;
        _mongoClient = mongoClient;
        _bus = bus;
        _config = config;
        _logger = logger;
    }

    public async Task<ProcessedLogMessage> ProcessAsync(LogEntry entry)
    {
        // Run anomaly detection
        var result = _anomalyDetector.Analyze(entry);

        entry.IsAnomaly = result.IsAnomaly;
        entry.AnomalyScore = result.Score;
        entry.AnomalyReason = result.Reason;

        // Persist updated entry
        var db = _mongoClient.GetDatabase(_config["MongoDB:DatabaseName"] ?? "LogMonitor");
        var collection = db.GetCollection<LogEntry>("logs");
        var filter = Builders<LogEntry>.Filter.Eq(x => x.Id, entry.Id);
        await collection.ReplaceOneAsync(filter, entry, new ReplaceOptions { IsUpsert = true });

        // Generate alerts
        var alerts = BuildAlerts(entry, result);

        // Publish alert events
        foreach (var alert in alerts)
        {
            await _bus.Publish(alert);
            _logger.LogWarning("Alert published: {AlertType} for {Service} - {Message}",
                alert.AlertType, alert.ServiceName, alert.Message);
        }

        return new ProcessedLogMessage { LogEntry = entry, Alerts = alerts };
    }

    private List<AlertEvent> BuildAlerts(LogEntry entry, AnomalyResult anomalyResult)
    {
        var alerts = new List<AlertEvent>();

        // HTTP 500 alert
        if (entry.HttpStatusCode >= 500)
        {
            alerts.Add(new AlertEvent
            {
                LogEntryId = entry.Id ?? "",
                ServiceName = entry.ServiceName,
                AlertType = "HTTP_500",
                Message = $"HTTP {entry.HttpStatusCode} error in {entry.ServiceName}: {entry.Message}",
                Severity = "HIGH",
                Context = new Dictionary<string, string>
                {
                    ["statusCode"] = entry.HttpStatusCode.ToString()!,
                    ["path"] = entry.RequestPath ?? "unknown"
                }
            });
        }

        // Exception alert
        if (!string.IsNullOrEmpty(entry.StackTrace))
        {
            alerts.Add(new AlertEvent
            {
                LogEntryId = entry.Id ?? "",
                ServiceName = entry.ServiceName,
                AlertType = "EXCEPTION",
                Message = $"Exception in {entry.ServiceName}: {entry.Message}",
                Severity = entry.Level == "FATAL" ? "CRITICAL" : "HIGH",
                Context = new Dictionary<string, string> { ["hasStackTrace"] = "true" }
            });
        }

        // Anomaly alert
        if (anomalyResult.IsAnomaly && anomalyResult.Score >= 0.7)
        {
            alerts.Add(new AlertEvent
            {
                LogEntryId = entry.Id ?? "",
                ServiceName = entry.ServiceName,
                AlertType = "ANOMALY",
                Message = $"Anomaly detected in {entry.ServiceName} (score={anomalyResult.Score:F2}): {anomalyResult.Reason}",
                Severity = anomalyResult.Score >= 0.9 ? "CRITICAL" : "HIGH",
                Context = new Dictionary<string, string>
                {
                    ["score"] = anomalyResult.Score.ToString("F2"),
                    ["reason"] = anomalyResult.Reason ?? ""
                }
            });
        }

        // FATAL alert
        if (entry.Level == "FATAL")
        {
            alerts.Add(new AlertEvent
            {
                LogEntryId = entry.Id ?? "",
                ServiceName = entry.ServiceName,
                AlertType = "FATAL_LOG",
                Message = $"FATAL log in {entry.ServiceName}: {entry.Message}",
                Severity = "CRITICAL",
                Context = new Dictionary<string, string> { ["level"] = "FATAL" }
            });
        }

        return alerts;
    }
}
