using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;

namespace SharedModels;

public class LogEntry
{
    [BsonId]
    [BsonRepresentation(BsonType.ObjectId)]
    public string? Id { get; set; }

    public string ServiceName { get; set; } = string.Empty;
    public string Level { get; set; } = "INFO"; // INFO, WARN, ERROR, FATAL
    public string Message { get; set; } = string.Empty;
    public string? StackTrace { get; set; }
    public Dictionary<string, string> Metadata { get; set; } = new();
    public DateTime Timestamp { get; set; } = DateTime.UtcNow;
    public string? CorrelationId { get; set; }
    public int? HttpStatusCode { get; set; }
    public string? RequestPath { get; set; }
    public bool IsAnomaly { get; set; } = false;
    public double AnomalyScore { get; set; } = 0;
    public string? AnomalyReason { get; set; }
}

public class LogIngestRequest
{
    public string ServiceName { get; set; } = string.Empty;
    public string Level { get; set; } = "INFO";
    public string Message { get; set; } = string.Empty;
    public string? StackTrace { get; set; }
    public Dictionary<string, string>? Metadata { get; set; }
    public string? CorrelationId { get; set; }
    public int? HttpStatusCode { get; set; }
    public string? RequestPath { get; set; }
}

public class AlertEvent
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string LogEntryId { get; set; } = string.Empty;
    public string ServiceName { get; set; } = string.Empty;
    public string AlertType { get; set; } = string.Empty; // ERROR_SPIKE, ANOMALY, HTTP_500, EXCEPTION
    public string Message { get; set; } = string.Empty;
    public string Severity { get; set; } = "MEDIUM"; // LOW, MEDIUM, HIGH, CRITICAL
    public DateTime Timestamp { get; set; } = DateTime.UtcNow;
    public Dictionary<string, string> Context { get; set; } = new();
}

public class ProcessedLogMessage
{
    public LogEntry LogEntry { get; set; } = new();
    public List<AlertEvent> Alerts { get; set; } = new();
}

public class LogStats
{
    public long TotalLogs { get; set; }
    public long ErrorCount { get; set; }
    public long WarnCount { get; set; }
    public long InfoCount { get; set; }
    public long AnomalyCount { get; set; }
    public Dictionary<string, long> LogsByService { get; set; } = new();
    public Dictionary<string, long> ErrorsByService { get; set; } = new();
    public List<LogEntry> RecentErrors { get; set; } = new();
    public DateTime GeneratedAt { get; set; } = DateTime.UtcNow;
}
