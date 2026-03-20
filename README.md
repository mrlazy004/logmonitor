# ⬡ LogMonitor — Cloud-Native AI Log Monitoring System

A production-ready, cloud-native log monitoring platform built with **.NET 8**, **ASP.NET Core microservices**, **RabbitMQ**, **MongoDB**, and a **Blazor WebAssembly dashboard** — designed for real-time anomaly detection and alerting.

---

## 🏗 Architecture

```
┌─────────────────────────────────────────────────────────────────┐
│                        Blazor Dashboard                         │
│              (Real-time logs, stats, anomaly view)              │
└────────────────────────┬────────────────────────────────────────┘
                         │ HTTP REST
┌────────────────────────▼────────────────────────────────────────┐
│                   Log Ingestion Service                          │
│  • REST API (POST /api/logs, batch, simulate)                   │
│  • Rate limiting (AspNetCoreRateLimit)                           │
│  • Swagger/OpenAPI docs                                          │
│  • Stores raw logs → MongoDB                                     │
│  • Publishes LogEntry → RabbitMQ                                 │
└────────────────────────┬────────────────────────────────────────┘
                         │ RabbitMQ (log-processing-queue)
┌────────────────────────▼────────────────────────────────────────┐
│                    Processing Service                            │
│  • Consumes LogEntry from RabbitMQ                              │
│  • Rule-based + sliding-window anomaly detection                │
│  • Detects: HTTP 5xx, exceptions, error spikes, keywords        │
│  • Updates MongoDB with anomaly scores                           │
│  • Publishes AlertEvent → RabbitMQ                              │
│  • Circuit breaker (MassTransit)                                │
└────────────────────────┬────────────────────────────────────────┘
                         │ RabbitMQ (notification-queue)
┌────────────────────────▼────────────────────────────────────────┐
│                   Notification Service                           │
│  • Consumes AlertEvent from RabbitMQ                            │
│  • Deduplication (in-memory, 5-min TTL)                         │
│  • Email via SMTP (MailKit)                                      │
│  • Webhook (Slack/Teams/custom) with Polly retry+circuit breaker│
└─────────────────────────────────────────────────────────────────┘

Infrastructure: MongoDB · RabbitMQ · Docker · Kubernetes · GitHub Actions
```

---

## 🚀 Quick Start (Docker Compose)

```bash
# 1. Clone
git clone https://github.com/yourorg/logmonitor.git
cd logmonitor

# 2. Start everything
docker compose up --build -d

# 3. Access
#   Dashboard:        http://localhost:8080
#   Ingestion API:    http://localhost:5001/swagger
#   Processing API:   http://localhost:5002/swagger
#   Notification API: http://localhost:5003/swagger
#   RabbitMQ UI:      http://localhost:15672  (guest/guest)

# 4. Inject test logs
curl -X POST http://localhost:5001/api/logs/simulate?count=50
```

---

## 📦 Services

| Service | Port | Description |
|---|---|---|
| `log-ingestion` | 5001 | REST API — receives and stores logs |
| `processing` | 5002 | Consumes queue — anomaly detection |
| `notification` | 5003 | Consumes queue — email/webhook alerts |
| `dashboard` | 8080 | Blazor WASM — real-time monitoring UI |
| `mongo` | 27017 | Primary data store |
| `rabbitmq` | 5672/15672 | Message broker + management UI |

---

## 🧠 Anomaly Detection

The `ProcessingService` uses a multi-factor rule-based scoring engine:

| Signal | Score Contribution |
|---|---|
| HTTP 5xx response | +0.6 |
| Stack trace present | +0.4 |
| ERROR level | +0.5 |
| FATAL level | +0.95 |
| Error spike >10 in 5 min | +0.8 |
| Critical keywords (OOM, deadlock…) | +0.5 |
| Pattern matches (NullRef, timeout…) | +0.2–0.9 |

Entries with a **combined score ≥ 0.5** are flagged as anomalies. Alerts are only dispatched at **score ≥ 0.7** (HIGH) or **≥ 0.9** (CRITICAL).

---

## 🔔 Alert Channels

### Email (SMTP)
Set in `NotificationService/appsettings.json` or environment variables:
```bash
Email__SmtpHost=smtp.gmail.com
Email__Port=587
Email__Username=you@gmail.com
Email__Password=your-app-password
Email__To=ops@yourcompany.com
Notifications__EmailEnabled=true
```

### Webhook (Slack / Teams / Custom)
```bash
Webhook__Url=https://hooks.slack.com/services/XXX/YYY/ZZZ
Notifications__WebhookEnabled=true
```

---

## 🔁 Polly Resilience

| Pattern | Where | Config |
|---|---|---|
| Retry (incremental) | Ingestion → RabbitMQ publish | 3 retries, 1s/2s/4s |
| Retry (exponential) | Processing consumer | 5 retries, max 30s |
| Circuit Breaker | Processing consumer | 15% trip, 5-min reset |
| Retry (exponential) | Notification webhook | 3 retries, 2^n seconds |
| Circuit Breaker | Notification webhook | 5 failures, 30s open |

---

## ☁️ Deploy to Render

Render is the recommended cloud for this project (no Kubernetes needed).

### Prerequisites
1. Push the repo to GitHub
2. Sign up at [render.com](https://render.com)
3. Create a new **Blueprint** and point it at your repo
4. Render will auto-discover `render.yaml`

### Manual deploy via API
After your first deploy, get your Service IDs from the Render dashboard and store them as GitHub secrets:

```
RENDER_API_KEY
RENDER_INGESTION_SERVICE_ID
RENDER_PROCESSING_SERVICE_ID
RENDER_NOTIFICATION_SERVICE_ID
RENDER_DASHBOARD_SERVICE_ID
```

The GitHub Actions workflow (`.github/workflows/ci-cd.yml`) will then auto-deploy on every push to `main`.

### Environment variables on Render
Set these in the Render dashboard under each service's **Environment** tab:
- `Notifications__EmailEnabled` → `true`
- `Email__SmtpHost`, `Email__Username`, `Email__Password`, `Email__To`
- `Webhook__Url` (optional)

---

## ☸️ Kubernetes (Optional)

```bash
# Apply all manifests
kubectl apply -f infrastructure/k8s/manifests.yaml

# Check rollout
kubectl rollout status deployment/log-ingestion -n logmonitor

# Scale ingestion to 5 replicas
kubectl scale deployment log-ingestion --replicas=5 -n logmonitor

# Port-forward dashboard locally
kubectl port-forward service/dashboard-service 8080:80 -n logmonitor
```

---

## 📡 API Reference

### POST `/api/logs` — Ingest a log
```json
{
  "serviceName": "payment-service",
  "level": "ERROR",
  "message": "NullReferenceException in PaymentController",
  "stackTrace": "at PaymentController.Process()...",
  "httpStatusCode": 500,
  "requestPath": "/api/payment",
  "correlationId": "abc-123",
  "metadata": { "env": "production" }
}
```

### POST `/api/logs/batch` — Batch ingest (up to 1000)
```json
[{ ... }, { ... }]
```

### GET `/api/logs?level=ERROR&serviceName=api-gateway&page=1&pageSize=50`
### GET `/api/logs/stats?hours=24`
### POST `/api/logs/simulate?count=30` — Generate demo data

Full interactive docs at `/swagger`.

---

## 🧪 Local Development

```bash
# Run infrastructure only
docker compose up mongo rabbitmq -d

# Run services individually
cd src/LogIngestionService && dotnet run
cd src/ProcessingService   && dotnet run
cd src/NotificationService && dotnet run
cd src/BlazorDashboard     && dotnet run
```

---

## 📁 Project Structure

```
LogMonitor/
├── src/
│   ├── LogIngestionService/      # REST API + MongoDB storage
│   ├── ProcessingService/        # Anomaly detection + alerting
│   ├── NotificationService/      # Email + webhook delivery
│   └── BlazorDashboard/          # Real-time WASM dashboard
├── shared/
│   └── SharedModels/             # DTOs shared across services
├── infrastructure/
│   ├── k8s/manifests.yaml        # Kubernetes deployment
│   └── github-actions/           # CI/CD reference
├── .github/workflows/ci-cd.yml   # GitHub Actions pipeline
├── docker-compose.yml            # Full local stack
├── render.yaml                   # Render.com blueprint
└── LogMonitor.sln
```

---

## 🔐 Security Notes

- Never commit `appsettings.Production.json` with real credentials
- Use Render's **Secret Files** or **Environment Variables** for secrets
- API keys and SMTP passwords should be injected at deploy time
- The rate limiter caps log ingestion at **100 req/s per IP**

---

## 📈 Extending the System

**Add ML-based anomaly detection:** Replace `RuleBasedAnomalyDetector` with an `ML.NET` `ITransformer` loaded from a pre-trained model.

**Add more alert channels:** Implement `IWebhookNotifier` for PagerDuty, OpsGenie, or Teams.

**Add SignalR for true real-time push:** Add a SignalR hub to the ingestion service and connect the dashboard via `HubConnection`.

**Add time-series charts:** Persist per-minute counts in MongoDB and expose a `/api/logs/timeseries` endpoint for the dashboard.
