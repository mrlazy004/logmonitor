using SharedModels;
using System.Net.Http.Json;

namespace BlazorDashboard.Services;

// ─── API Service ─────────────────────────────────────────────────────────────

public interface ILogApiService
{
    Task<IEnumerable<LogEntry>> GetLogsAsync(string? service = null, string? level = null, bool? anomaliesOnly = null, int page = 1, int pageSize = 100);
    Task<LogStats> GetStatsAsync(string? service = null, int hours = 24);
    Task SimulateLogsAsync(int count = 20);
    Task<LogEntry> IngestAsync(LogIngestRequest request);
}

public class LogApiService : ILogApiService
{
    private readonly HttpClient _http;

    public LogApiService(HttpClient http) => _http = http;

    public async Task<IEnumerable<LogEntry>> GetLogsAsync(
        string? service = null, string? level = null, bool? anomaliesOnly = null, int page = 1, int pageSize = 100)
    {
        var url = $"api/logs?page={page}&pageSize={pageSize}";
        if (!string.IsNullOrEmpty(service)) url += $"&serviceName={Uri.EscapeDataString(service)}";
        if (!string.IsNullOrEmpty(level)) url += $"&level={level}";
        if (anomaliesOnly == true) url += "&anomaliesOnly=true";

        try
        {
            return await _http.GetFromJsonAsync<IEnumerable<LogEntry>>(url) ?? [];
        }
        catch { return []; }
    }

    public async Task<LogStats> GetStatsAsync(string? service = null, int hours = 24)
    {
        var url = $"api/logs/stats?hours={hours}";
        if (!string.IsNullOrEmpty(service)) url += $"&serviceName={Uri.EscapeDataString(service)}";
        try
        {
            return await _http.GetFromJsonAsync<LogStats>(url) ?? new LogStats();
        }
        catch { return new LogStats(); }
    }

    public async Task SimulateLogsAsync(int count = 20)
    {
        try { await _http.PostAsync($"api/logs/simulate?count={count}", null); }
        catch { /* ignore */ }
    }

    public async Task<LogEntry> IngestAsync(LogIngestRequest request)
    {
        var resp = await _http.PostAsJsonAsync("api/logs", request);
        resp.EnsureSuccessStatusCode();
        return (await resp.Content.ReadFromJsonAsync<LogEntry>())!;
    }
}

// ─── Dashboard State Service ─────────────────────────────────────────────────

public interface IDashboardStateService
{
    bool SidebarCollapsed { get; }
    bool LiveMode { get; }
    bool IsConnected { get; }
    bool IsRefreshing { get; }
    int TimeWindowHours { get; }
    int AnomalyCount { get; }
    string PageTitle { get; set; }
    LogStats? CurrentStats { get; }
    List<LogEntry> RecentLogs { get; }
    event Action OnChange;
    void ToggleSidebar();
    void ToggleLiveMode();
    void SetTimeWindow(int hours);
    Task RefreshAsync();
    Task StartPollingAsync(ILogApiService api);
    void StopPolling();
}

public class DashboardStateService : IDashboardStateService, IDisposable
{
    private readonly System.Timers.Timer _timer;
    private ILogApiService? _api;

    public bool SidebarCollapsed { get; private set; } = false;
    public bool LiveMode { get; private set; } = true;
    public bool IsConnected { get; private set; } = true;
    public bool IsRefreshing { get; private set; } = false;
    public int TimeWindowHours { get; private set; } = 24;
    public int AnomalyCount { get; private set; } = 0;
    public string PageTitle { get; set; } = "Overview";
    public LogStats? CurrentStats { get; private set; }
    public List<LogEntry> RecentLogs { get; private set; } = new();

    public event Action? OnChange;

    public DashboardStateService()
    {
        _timer = new System.Timers.Timer(10_000); // 10s polling
        _timer.Elapsed += async (_, _) => await TickAsync();
    }

    public void ToggleSidebar() { SidebarCollapsed = !SidebarCollapsed; NotifyChanged(); }
    public void ToggleLiveMode() { LiveMode = !LiveMode; if (LiveMode) _timer.Start(); else _timer.Stop(); NotifyChanged(); }
    public void SetTimeWindow(int hours) { TimeWindowHours = hours; _ = RefreshAsync(); }

    public async Task RefreshAsync()
    {
        if (_api == null) return;
        IsRefreshing = true;
        NotifyChanged();
        try
        {
            CurrentStats = await _api.GetStatsAsync(hours: TimeWindowHours);
            RecentLogs = (await _api.GetLogsAsync(pageSize: 200)).ToList();
            AnomalyCount = RecentLogs.Count(x => x.IsAnomaly);
            IsConnected = true;
        }
        catch
        {
            IsConnected = false;
        }
        finally
        {
            IsRefreshing = false;
            NotifyChanged();
        }
    }

    public Task StartPollingAsync(ILogApiService api)
    {
        _api = api;
        _timer.Start();
        return RefreshAsync();
    }

    public void StopPolling() => _timer.Stop();

    private async Task TickAsync()
    {
        if (LiveMode) await RefreshAsync();
    }

    private void NotifyChanged() => OnChange?.Invoke();

    public void Dispose() => _timer.Dispose();
}
