using SharedModels;
using System.Collections.Concurrent;
using System.Text.RegularExpressions;

namespace ProcessingService.Services;

public interface IAnomalyDetector
{
    AnomalyResult Analyze(LogEntry entry);
}

public interface IPatternMatcher
{
    List<PatternMatch> Match(LogEntry entry);
}

public record AnomalyResult(bool IsAnomaly, double Score, string? Reason);
public record PatternMatch(string PatternName, string Severity, string Description);

// ─── Rule-Based Anomaly Detector ──────────────────────────────────────────────
// Combines rule-based pattern matching with a simple sliding-window
// error rate heuristic (a lightweight ML-like approach).

public class RuleBasedAnomalyDetector : IAnomalyDetector
{
    private readonly IPatternMatcher _patternMatcher;
    private readonly ILogger<RuleBasedAnomalyDetector> _logger;

    // Sliding window: track error counts per service in the last 5 minutes
    private readonly ConcurrentDictionary<string, Queue<DateTime>> _errorWindows = new();
    private const int ErrorSpikeThreshold = 10; // errors per 5-min window

    public RuleBasedAnomalyDetector(IPatternMatcher patternMatcher, ILogger<RuleBasedAnomalyDetector> logger)
    {
        _patternMatcher = patternMatcher;
        _logger = logger;
    }

    public AnomalyResult Analyze(LogEntry entry)
    {
        var score = 0.0;
        var reasons = new List<string>();

        // 1. Pattern-based scoring
        var matches = _patternMatcher.Match(entry);
        foreach (var match in matches)
        {
            score += match.Severity switch
            {
                "CRITICAL" => 0.9,
                "HIGH"     => 0.7,
                "MEDIUM"   => 0.4,
                "LOW"      => 0.2,
                _          => 0.1
            };
            reasons.Add(match.Description);
        }

        // 2. HTTP 5xx detection
        if (entry.HttpStatusCode >= 500)
        {
            score += 0.6;
            reasons.Add($"HTTP {entry.HttpStatusCode} error detected");
        }

        // 3. Level-based scoring
        score += entry.Level switch
        {
            "FATAL" => 0.95,
            "ERROR" => 0.5,
            "WARN"  => 0.2,
            _       => 0.0
        };

        // 4. Stack trace presence (unhandled exception)
        if (!string.IsNullOrEmpty(entry.StackTrace))
        {
            score += 0.4;
            reasons.Add("Stack trace indicates unhandled exception");
        }

        // 5. Error rate spike detection (sliding window)
        if (entry.Level is "ERROR" or "FATAL")
        {
            var isSpike = TrackAndCheckSpike(entry.ServiceName);
            if (isSpike)
            {
                score += 0.8;
                reasons.Add($"Error spike detected: >{ErrorSpikeThreshold} errors in 5 minutes for {entry.ServiceName}");
            }
        }

        // 6. Keyword scoring
        var criticalKeywords = new[] { "OutOfMemoryException", "StackOverflowException", "critical", "data loss", "corruption" };
        foreach (var kw in criticalKeywords)
        {
            if (entry.Message.Contains(kw, StringComparison.OrdinalIgnoreCase))
            {
                score += 0.5;
                reasons.Add($"Critical keyword: {kw}");
            }
        }

        score = Math.Min(score, 1.0); // cap at 1.0
        var isAnomaly = score >= 0.5;

        if (isAnomaly)
            _logger.LogWarning("Anomaly detected in {Service}: score={Score}, reasons={Reasons}",
                entry.ServiceName, score, string.Join("; ", reasons));

        return new AnomalyResult(isAnomaly, score, reasons.Count > 0 ? string.Join("; ", reasons) : null);
    }

    private bool TrackAndCheckSpike(string serviceName)
    {
        var window = _errorWindows.GetOrAdd(serviceName, _ => new Queue<DateTime>());
        var cutoff = DateTime.UtcNow.AddMinutes(-5);

        lock (window)
        {
            window.Enqueue(DateTime.UtcNow);
            while (window.Count > 0 && window.Peek() < cutoff)
                window.Dequeue();
            return window.Count >= ErrorSpikeThreshold;
        }
    }
}

// ─── Pattern Matcher ──────────────────────────────────────────────────────────

public class LogPatternMatcher : IPatternMatcher
{
    private readonly List<LogPattern> _patterns;

    public LogPatternMatcher()
    {
        _patterns = new List<LogPattern>
        {
            // Exception patterns
            new("NullReferenceException", @"NullReferenceException", "HIGH", "Null reference exception detected"),
            new("UnhandledException", @"Unhandled exception|unhandled exception", "HIGH", "Unhandled exception in application"),
            new("StackOverflow", @"StackOverflowException", "CRITICAL", "Stack overflow detected"),
            new("OutOfMemory", @"OutOfMemoryException", "CRITICAL", "Out of memory exception"),
            new("DbException", @"SqlException|MongoException|DbException", "HIGH", "Database exception detected"),
            new("TimeoutException", @"TimeoutException|timed out|timeout", "MEDIUM", "Timeout exception detected"),
            new("ConnectionFailed", @"Connection refused|ECONNREFUSED|connection failed", "HIGH", "Connection failure detected"),
            new("AuthFailure", @"Authentication failed|Unauthorized|401|403", "MEDIUM", "Authentication/authorization failure"),
            new("CircuitBreaker", @"Circuit breaker|CircuitBreaker", "MEDIUM", "Circuit breaker triggered"),
            new("RetryExhausted", @"retry|Retry.*exhausted|max retries", "MEDIUM", "Retry attempts exhausted"),
            new("OutOfDisk", @"disk space|No space left|out of disk", "CRITICAL", "Disk space issue detected"),
            new("DeadlockDetected", @"deadlock|Deadlock", "CRITICAL", "Database deadlock detected"),
            new("RateLimited", @"rate limit|Too Many Requests|429", "LOW", "Rate limit hit"),
        };
    }

    public List<PatternMatch> Match(LogEntry entry)
    {
        var matches = new List<PatternMatch>();
        var searchText = $"{entry.Message} {entry.StackTrace}";

        foreach (var pattern in _patterns)
        {
            if (Regex.IsMatch(searchText, pattern.Pattern, RegexOptions.IgnoreCase))
                matches.Add(new PatternMatch(pattern.Name, pattern.Severity, pattern.Description));
        }

        return matches;
    }

    private record LogPattern(string Name, string Pattern, string Severity, string Description);
}
