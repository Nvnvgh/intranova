# Мониторинг IntraNova

Каждый сервис подключает наблюдаемость через общий проект `src/Shared` (`AddIntraNovaObservability`).

## Логи: Serilog → Filebeat → Elasticsearch → Kibana

Сервисы пишут в stdout одну JSON-строку на событие (`RenderedCompactJsonFormatter`). Поля: `@t` — время, `@m` — сообщение, `@l` — уровень, `@x` — исключение, `@tr`/`@sp` — trace и span id из OpenTelemetry, `service`, `environment`. Запросы к `/health` и `/metrics` логируются на уровне Verbose и не попадают в вывод.

В Kubernetes DaemonSet Filebeat читает логи контейнеров пространства имён `intranova`, разбирает JSON в поле `app` и пишет в индексы `intranova-logs-YYYY.MM.DD`. В Kibana создайте Data View с шаблоном `intranova-logs-*` и полем времени `@timestamp`. Полезные фильтры: `app.service : "SupportService"`, `app.@l : "Error"`, `app.@tr : "<trace id из Jaeger>"`.

## Метрики: Prometheus

`/metrics` каждого сервиса (prometheus-net) отдаёт HTTP-метрики (`http_requests_received_total`, `http_request_duration_seconds`), метрики .NET и бизнес-метрики:

| Метрика | Смысл |
| --- | --- |
| `intranova_tickets_created_total{priority}` | созданные заявки |
| `intranova_ticket_transitions_total{action}` | take, assign, resolve, reopen, close |
| `intranova_tickets_overdue_total` | заявки, у которых истёк срок |
| `intranova_outbox_published_total{type}` / `intranova_outbox_failures_total{type}` | доставка событий в RabbitMQ |
| `intranova_notification_events_processed_total{type}` / `…_duplicate_total{type}` | обработанные и отброшенные повторные события |

Правила алертов (`k8s/monitoring/prometheus.yaml`): `ServiceDown`, `OutboxDeliveryFailing`, `HighErrorRate`. Их состояние видно на странице **Alerts** Prometheus.

Примеры запросов: `sum by (priority) (increase(intranova_tickets_created_total[1h]))`, `histogram_quantile(0.95, sum by (le, service) (rate(http_request_duration_seconds_bucket[5m])))`.

## Трассировки: OpenTelemetry → Jaeger

Трассируются входящие HTTP-запросы, исходящие HTTP-вызовы (SupportService → IdentityService при назначении), запросы Npgsql, публикация и обработка сообщений MassTransit и собственные спаны `outbox publish`. Экспорт включается переменной `OTEL_EXPORTER_OTLP_ENDPOINT`; в Kubernetes она задана в ConfigMap и указывает на Jaeger в `intranova-monitoring`.

## Локально без Kubernetes

```powershell
docker compose --env-file ..\.intranova-secrets\local.env --profile monitoring up -d jaeger prometheus
$env:OTEL_EXPORTER_OTLP_ENDPOINT = 'http://127.0.0.1:4317'
.\scripts\Start-LocalService.ps1 -Service Support
```

Jaeger: [http://127.0.0.1:16686](http://127.0.0.1:16686), Prometheus: [http://127.0.0.1:9090](http://127.0.0.1:9090). Prometheus опрашивает сервисы на портах 8081–8083 хоста.
