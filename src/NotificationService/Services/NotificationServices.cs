using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Caching.Memory;
using MimeKit;
using SharedModels;
using System.Text;
using System.Text.Json;

namespace NotificationService.Services;

// ─── Interfaces ───────────────────────────────────────────────────────────────

public interface IEmailNotifier
{
    Task SendAsync(AlertEvent alert);
}

public interface IWebhookNotifier
{
    Task SendAsync(AlertEvent alert);
}

public interface INotificationDispatcher
{
    Task DispatchAsync(AlertEvent alert);
}

// ─── Email Notifier ───────────────────────────────────────────────────────────

public class SmtpEmailNotifier : IEmailNotifier
{
    private readonly IConfiguration _config;
    private readonly ILogger<SmtpEmailNotifier> _logger;

    public SmtpEmailNotifier(IConfiguration config, ILogger<SmtpEmailNotifier> logger)
    {
        _config = config;
        _logger = logger;
    }

    public async Task SendAsync(AlertEvent alert)
    {
        var smtpHost = _config["Email:SmtpHost"];
        if (string.IsNullOrEmpty(smtpHost))
        {
            _logger.LogInformation("Email not configured, skipping email for alert {Id}", alert.Id);
            return;
        }

        try
        {
            var message = new MimeMessage();
            message.From.Add(new MailboxAddress("Log Monitor", _config["Email:From"]));
            message.To.Add(new MailboxAddress("Ops Team", _config["Email:To"]));
            message.Subject = $"[{alert.Severity}] {alert.AlertType} - {alert.ServiceName}";

            var body = new StringBuilder();
            body.AppendLine($"<h2>🚨 Alert: {alert.AlertType}</h2>");
            body.AppendLine($"<p><strong>Service:</strong> {alert.ServiceName}</p>");
            body.AppendLine($"<p><strong>Severity:</strong> {alert.Severity}</p>");
            body.AppendLine($"<p><strong>Message:</strong> {alert.Message}</p>");
            body.AppendLine($"<p><strong>Time:</strong> {alert.Timestamp:u}</p>");
            if (alert.Context.Count > 0)
            {
                body.AppendLine("<h3>Context</h3><ul>");
                foreach (var kv in alert.Context)
                    body.AppendLine($"<li><strong>{kv.Key}:</strong> {kv.Value}</li>");
                body.AppendLine("</ul>");
            }

            message.Body = new TextPart("html") { Text = body.ToString() };

            using var smtp = new SmtpClient();
            await smtp.ConnectAsync(smtpHost, int.Parse(_config["Email:Port"] ?? "587"), SecureSocketOptions.StartTls);
            await smtp.AuthenticateAsync(_config["Email:Username"], _config["Email:Password"]);
            await smtp.SendAsync(message);
            await smtp.DisconnectAsync(true);

            _logger.LogInformation("Email alert sent for {AlertType} from {Service}", alert.AlertType, alert.ServiceName);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to send email for alert {Id}", alert.Id);
            throw;
        }
    }
}

// ─── Webhook Notifier ─────────────────────────────────────────────────────────

public class WebhookNotifier : IWebhookNotifier
{
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly IConfiguration _config;
    private readonly ILogger<WebhookNotifier> _logger;

    public WebhookNotifier(IHttpClientFactory factory, IConfiguration config, ILogger<WebhookNotifier> logger)
    {
        _httpClientFactory = factory;
        _config = config;
        _logger = logger;
    }

    public async Task SendAsync(AlertEvent alert)
    {
        var webhookUrl = _config["Webhook:Url"];
        if (string.IsNullOrEmpty(webhookUrl)) return;

        var payload = new
        {
            text = $"🚨 *{alert.AlertType}* [{alert.Severity}]\nService: `{alert.ServiceName}`\n{alert.Message}",
            alert_id = alert.Id,
            service = alert.ServiceName,
            severity = alert.Severity,
            alert_type = alert.AlertType,
            timestamp = alert.Timestamp,
            context = alert.Context
        };

        var json = JsonSerializer.Serialize(payload);
        var content = new StringContent(json, Encoding.UTF8, "application/json");

        var client = _httpClientFactory.CreateClient("webhook");
        var response = await client.PostAsync(webhookUrl, content);

        if (!response.IsSuccessStatusCode)
            _logger.LogWarning("Webhook returned {Status} for alert {Id}", response.StatusCode, alert.Id);
        else
            _logger.LogInformation("Webhook sent for alert {AlertType} from {Service}", alert.AlertType, alert.ServiceName);
    }
}

// ─── Dispatcher ───────────────────────────────────────────────────────────────

public class NotificationDispatcher : INotificationDispatcher
{
    private readonly IEmailNotifier _email;
    private readonly IWebhookNotifier _webhook;
    private readonly IMemoryCache _cache;
    private readonly IConfiguration _config;
    private readonly ILogger<NotificationDispatcher> _logger;

    public NotificationDispatcher(
        IEmailNotifier email,
        IWebhookNotifier webhook,
        IMemoryCache cache,
        IConfiguration config,
        ILogger<NotificationDispatcher> logger)
    {
        _email = email;
        _webhook = webhook;
        _cache = cache;
        _config = config;
        _logger = logger;
    }

    public async Task DispatchAsync(AlertEvent alert)
    {
        // Deduplication: skip if same alert type+service seen in last 5 min
        var dedupeKey = $"alert:{alert.ServiceName}:{alert.AlertType}";
        if (_cache.TryGetValue(dedupeKey, out _))
        {
            _logger.LogDebug("Suppressing duplicate alert {Key}", dedupeKey);
            return;
        }
        _cache.Set(dedupeKey, true, TimeSpan.FromMinutes(5));

        // Only alert on MEDIUM+ severity
        if (alert.Severity == "LOW") return;

        var tasks = new List<Task>();

        if (_config.GetValue<bool>("Notifications:EmailEnabled"))
            tasks.Add(_email.SendAsync(alert));

        if (_config.GetValue<bool>("Notifications:WebhookEnabled"))
            tasks.Add(_webhook.SendAsync(alert));

        if (tasks.Count == 0)
        {
            _logger.LogInformation("No notification channels configured. Alert {Id} logged only.", alert.Id);
            return;
        }

        await Task.WhenAll(tasks);
    }
}
