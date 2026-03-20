using MassTransit;
using MongoDB.Driver;
using SharedModels;

namespace LogIngestionService.Services;

public interface ILogIngestionService
{
    Task<LogEntry> IngestAsync(LogIngestRequest request);
    Task<IEnumerable<LogEntry>> IngestBatchAsync(List<LogIngestRequest> requests);
    Task<LogEntry?> GetByIdAsync(string id);
    Task<IEnumerable<LogEntry>> QueryLogsAsync(string? serviceName, string? level, DateTime? from, DateTime? to, bool? anomaliesOnly, int page, int pageSize);
    Task<LogStats> GetStatsAsync(string? serviceName, int hours);
}

public interface ILogRepository
{
    Task<LogEntry> InsertAsync(LogEntry entry);
    Task InsertManyAsync(IEnumerable<LogEntry> entries);
    Task<LogEntry?> FindByIdAsync(string id);
    Task<IEnumerable<LogEntry>> QueryAsync(FilterDefinition<LogEntry> filter, int page, int pageSize);
    Task<long> CountAsync(FilterDefinition<LogEntry> filter);
    Task<IEnumerable<LogEntry>> GetRecentErrorsAsync(int hours);
}

// ─── Repository Implementation ───────────────────────────────────────────────

public class MongoLogRepository : ILogRepository
{
    private readonly IMongoCollection<LogEntry> _collection;

    public MongoLogRepository(IMongoClient client, IConfiguration config)
    {
        var dbName = config["MongoDB:DatabaseName"] ?? "LogMonitor";
        var db = client.GetDatabase(dbName);
        _collection = db.GetCollection<LogEntry>("logs");

        // Indexes
        var indexKeys = Builders<LogEntry>.IndexKeys;
        _collection.Indexes.CreateMany(new[]
        {
            new CreateIndexModel<LogEntry>(indexKeys.Descending(x => x.Timestamp)),
            new CreateIndexModel<LogEntry>(indexKeys.Ascending(x => x.ServiceName)),
            new CreateIndexModel<LogEntry>(indexKeys.Ascending(x => x.Level)),
            new CreateIndexModel<LogEntry>(indexKeys.Combine(
                indexKeys.Ascending(x => x.ServiceName),
                indexKeys.Descending(x => x.Timestamp)))
        });
    }

    public async Task<LogEntry> InsertAsync(LogEntry entry)
    {
        await _collection.InsertOneAsync(entry);
        return entry;
    }

    public async Task InsertManyAsync(IEnumerable<LogEntry> entries)
        => await _collection.InsertManyAsync(entries);

    public async Task<LogEntry?> FindByIdAsync(string id)
        => await _collection.Find(x => x.Id == id).FirstOrDefaultAsync();

    public async Task<IEnumerable<LogEntry>> QueryAsync(FilterDefinition<LogEntry> filter, int page, int pageSize)
        => await _collection.Find(filter)
            .SortByDescending(x => x.Timestamp)
            .Skip((page - 1) * pageSize)
            .Limit(pageSize)
            .ToListAsync();

    public async Task<long> CountAsync(FilterDefinition<LogEntry> filter)
        => await _collection.CountDocumentsAsync(filter);

    public async Task<IEnumerable<LogEntry>> GetRecentErrorsAsync(int hours)
    {
        var since = DateTime.UtcNow.AddHours(-hours);
        var filter = Builders<LogEntry>.Filter.And(
            Builders<LogEntry>.Filter.Gte(x => x.Timestamp, since),
            Builders<LogEntry>.Filter.In(x => x.Level, new[] { "ERROR", "FATAL" })
        );
        return await _collection.Find(filter).SortByDescending(x => x.Timestamp).Limit(50).ToListAsync();
    }
}

// ─── Service Implementation ───────────────────────────────────────────────────

public class LogIngestionService : ILogIngestionService
{
    private readonly ILogRepository _repo;
    private readonly IPublishEndpoint _bus;
    private readonly ILogger<LogIngestionService> _logger;

    public LogIngestionService(ILogRepository repo, IPublishEndpoint bus, ILogger<LogIngestionService> logger)
    {
        _repo = repo;
        _bus = bus;
        _logger = logger;
    }

    public async Task<LogEntry> IngestAsync(LogIngestRequest request)
    {
        var entry = MapToEntry(request);
        await _repo.InsertAsync(entry);
        await PublishToQueue(entry);
        _logger.LogInformation("Ingested log {Id} from {Service} level={Level}", entry.Id, entry.ServiceName, entry.Level);
        return entry;
    }

    public async Task<IEnumerable<LogEntry>> IngestBatchAsync(List<LogIngestRequest> requests)
    {
        var entries = requests.Select(MapToEntry).ToList();
        await _repo.InsertManyAsync(entries);
        foreach (var entry in entries)
            await PublishToQueue(entry);
        return entries;
    }

    public Task<LogEntry?> GetByIdAsync(string id) => _repo.FindByIdAsync(id);

    public async Task<IEnumerable<LogEntry>> QueryLogsAsync(
        string? serviceName, string? level, DateTime? from, DateTime? to, bool? anomaliesOnly, int page, int pageSize)
    {
        var filters = new List<FilterDefinition<LogEntry>>();
        var builder = Builders<LogEntry>.Filter;

        if (!string.IsNullOrEmpty(serviceName)) filters.Add(builder.Eq(x => x.ServiceName, serviceName));
        if (!string.IsNullOrEmpty(level)) filters.Add(builder.Eq(x => x.Level, level));
        if (from.HasValue) filters.Add(builder.Gte(x => x.Timestamp, from.Value));
        if (to.HasValue) filters.Add(builder.Lte(x => x.Timestamp, to.Value));
        if (anomaliesOnly == true) filters.Add(builder.Eq(x => x.IsAnomaly, true));

        var filter = filters.Count > 0 ? builder.And(filters) : builder.Empty;
        return await _repo.QueryAsync(filter, page, pageSize);
    }

    public async Task<LogStats> GetStatsAsync(string? serviceName, int hours)
    {
        var since = DateTime.UtcNow.AddHours(-hours);
        var builder = Builders<LogEntry>.Filter;
        var baseFilter = builder.Gte(x => x.Timestamp, since);
        if (!string.IsNullOrEmpty(serviceName))
            baseFilter = builder.And(baseFilter, builder.Eq(x => x.ServiceName, serviceName));

        var allLogs = (await _repo.QueryAsync(baseFilter, 1, int.MaxValue)).ToList();

        return new LogStats
        {
            TotalLogs = allLogs.Count,
            ErrorCount = allLogs.Count(x => x.Level is "ERROR" or "FATAL"),
            WarnCount = allLogs.Count(x => x.Level == "WARN"),
            InfoCount = allLogs.Count(x => x.Level == "INFO"),
            AnomalyCount = allLogs.Count(x => x.IsAnomaly),
            LogsByService = allLogs.GroupBy(x => x.ServiceName)
                .ToDictionary(g => g.Key, g => (long)g.Count()),
            ErrorsByService = allLogs.Where(x => x.Level is "ERROR" or "FATAL")
                .GroupBy(x => x.ServiceName)
                .ToDictionary(g => g.Key, g => (long)g.Count()),
            RecentErrors = allLogs.Where(x => x.Level is "ERROR" or "FATAL")
                .OrderByDescending(x => x.Timestamp).Take(10).ToList()
        };
    }

    private static LogEntry MapToEntry(LogIngestRequest r) => new()
    {
        ServiceName = r.ServiceName,
        Level = r.Level.ToUpperInvariant(),
        Message = r.Message,
        StackTrace = r.StackTrace,
        Metadata = r.Metadata ?? new Dictionary<string, string>(),
        CorrelationId = r.CorrelationId,
        HttpStatusCode = r.HttpStatusCode,
        RequestPath = r.RequestPath,
        Timestamp = DateTime.UtcNow
    };

    private async Task PublishToQueue(LogEntry entry)
    {
        try
        {
            await _bus.Publish(entry);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to publish log {Id} to message bus", entry.Id);
        }
    }
}
