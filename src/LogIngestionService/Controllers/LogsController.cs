using LogIngestionService.Services;
using Microsoft.AspNetCore.Mvc;
using SharedModels;

namespace LogIngestionService.Controllers;

[ApiController]
[Route("api/[controller]")]
[Produces("application/json")]
public class LogsController : ControllerBase
{
    private readonly ILogIngestionService _ingestionService;
    private readonly ILogger<LogsController> _logger;

    public LogsController(ILogIngestionService ingestionService, ILogger<LogsController> logger)
    {
        _ingestionService = ingestionService;
        _logger = logger;
    }

    /// <summary>Ingest a single log entry</summary>
    [HttpPost]
    [ProducesResponseType(typeof(LogEntry), StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> IngestLog([FromBody] LogIngestRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.ServiceName))
            return BadRequest(new { error = "ServiceName is required" });

        var entry = await _ingestionService.IngestAsync(request);
        return CreatedAtAction(nameof(GetLog), new { id = entry.Id }, entry);
    }

    /// <summary>Ingest multiple log entries in batch</summary>
    [HttpPost("batch")]
    [ProducesResponseType(typeof(IEnumerable<LogEntry>), StatusCodes.Status201Created)]
    public async Task<IActionResult> IngestBatch([FromBody] List<LogIngestRequest> requests)
    {
        if (requests == null || requests.Count == 0)
            return BadRequest(new { error = "Request batch cannot be empty" });

        if (requests.Count > 1000)
            return BadRequest(new { error = "Batch size cannot exceed 1000 entries" });

        var entries = await _ingestionService.IngestBatchAsync(requests);
        return StatusCode(201, entries);
    }

    /// <summary>Get a specific log entry by ID</summary>
    [HttpGet("{id}")]
    [ProducesResponseType(typeof(LogEntry), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetLog(string id)
    {
        var entry = await _ingestionService.GetByIdAsync(id);
        if (entry == null) return NotFound();
        return Ok(entry);
    }

    /// <summary>Query logs with filters</summary>
    [HttpGet]
    [ProducesResponseType(typeof(IEnumerable<LogEntry>), StatusCodes.Status200OK)]
    public async Task<IActionResult> QueryLogs(
        [FromQuery] string? serviceName,
        [FromQuery] string? level,
        [FromQuery] DateTime? from,
        [FromQuery] DateTime? to,
        [FromQuery] bool? anomaliesOnly,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 50)
    {
        var logs = await _ingestionService.QueryLogsAsync(serviceName, level, from, to, anomaliesOnly, page, pageSize);
        return Ok(logs);
    }

    /// <summary>Get log statistics</summary>
    [HttpGet("stats")]
    [ProducesResponseType(typeof(LogStats), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetStats([FromQuery] string? serviceName, [FromQuery] int hours = 24)
    {
        var stats = await _ingestionService.GetStatsAsync(serviceName, hours);
        return Ok(stats);
    }

    /// <summary>Simulate test logs for demo</summary>
    [HttpPost("simulate")]
    public async Task<IActionResult> SimulateLogs([FromQuery] int count = 10)
    {
        var random = new Random();
        var services = new[] { "api-gateway", "auth-service", "payment-service", "order-service", "notification-service" };
        var levels = new[] { "INFO", "INFO", "INFO", "WARN", "ERROR" };
        var messages = new[]
        {
            "Request processed successfully",
            "Database query executed in 45ms",
            "Cache miss for key user:1234",
            "Slow query detected: 2300ms",
            "Connection pool exhausted",
            "NullReferenceException in OrderController",
            "HTTP 500: Internal Server Error on /api/payment",
            "Authentication failed for user admin@example.com",
            "Retry attempt 2 for external API call",
            "Circuit breaker OPEN for payment-gateway"
        };

        var requests = Enumerable.Range(0, count).Select(_ => new LogIngestRequest
        {
            ServiceName = services[random.Next(services.Length)],
            Level = levels[random.Next(levels.Length)],
            Message = messages[random.Next(messages.Length)],
            HttpStatusCode = random.Next(0, 5) == 0 ? 500 : random.Next(0, 3) == 0 ? 404 : 200,
            CorrelationId = Guid.NewGuid().ToString(),
            Metadata = new Dictionary<string, string> { ["env"] = "production", ["region"] = "us-east-1" }
        }).ToList();

        var entries = await _ingestionService.IngestBatchAsync(requests);
        return Ok(new { message = $"Simulated {entries.Count()} log entries", count = entries.Count() });
    }
}
