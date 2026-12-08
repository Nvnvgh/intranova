# Мониторинг IntraNova

Каждый сервис подключает наблюдаемость через общий проект `src/Shared` (`AddIntraNovaObservability`).

## Логи: Serilog → Filebeat → Elasticsearch → Kibana

Сервисы пишут в stdout одну JSON-строку на событие (`RenderedCompactJsonFormatter`). Поля: `@t` — время, `@m` — сообщение, `@l` — уровень (для Information не пишется), `@x` — исключение, `@tr`/`@sp` — trace и span id из OpenTelemetry, `CorrelationId` — сквозной идентификатор операции, `service`, `environment`.

**CorrelationId.** Берётся из заголовка `X-Correlation-Id` (если клиент его не прислал, сервис создаёт новый) и возвращается в ответе и в ProblemDetails ошибок. Дальше он сохраняется в outbox, передаётся в заголовке `CorrelationId` сообщений RabbitMQ и в уведомлении SignalR. Поэтому фильтр `app.CorrelationId : "<id>"` в Kibana показывает все записи одной операции во всех сервисах: HTTP-запрос, публикацию события, обработку в Worker и push в SignalR. Запросы к `/health` и `/metrics` логируются на уровне Verbose и не попадают в вывод.

**Конфигурация ELK** ([k8s/monitoring](../k8s/monitoring)):

| Компонент | Настройка |
| --- | --- |
| Filebeat (DaemonSet) | читает `/var/log/pods/intranova_*/*/*.log` (контейнеры приложения, кроме текстовых логов nginx), парсер `container` снимает обёртку containerd, парсер `ndjson` раскладывает JSON Serilog в поле `app`, вывод — `intranova-logs-%{+yyyy.MM.dd}` |
| Elasticsearch | один узел, heap 512 МБ, том 2 ГБ; без аутентификации, доступен только внутри кластера |
| Kibana | `ELASTICSEARCH_HOSTS=http://elasticsearch:9200` |

Индексы называются `intranova-logs-YYYY.MM.DD`. В Kibana создайте Data View с шаблоном `intranova-logs-*` и полем времени `@timestamp`. Полезные фильтры: `app.service : "SupportService"`, `app.@l : "Error"`, `app.@tr : "<trace id из Jaeger>"`.

## Метрики: Prometheus

`/metrics` каждого сервиса (prometheus-net) отдаёт HTTP-метрики (`http_requests_received_total`, `http_request_duration_seconds`), метрики .NET и бизнес-метрики:

| Метрика | Смысл |
| --- | --- |
| `intranova_tickets_created_total{priority}` | созданные заявки |
| `intranova_ticket_transitions_total{action}` | take, assign, resolve, reopen, close |
| `intranova_tickets_overdue_total` | заявки, у которых истёк срок |
| `intranova_outbox_published_total{type}` / `intranova_outbox_failures_total{type}` | доставка событий в RabbitMQ |
| `intranova_outbox_dead_total{type}`, `intranova_outbox_dead_messages` | poison-события outbox (статус Dead) |
| `intranova_outbox_batch_duration_seconds` | время захвата и отправки пачки outbox |
| `intranova_notification_events_processed_total{type}` / `…_duplicate_total{type}` | обработанные и отброшенные повторные события (WorkerService) |
| `intranova_tasks_pending_total{queue}` | очередь задач: `outbox` — неотправленные события, `tickets_unassigned` — новые заявки без исполнителя, `tickets_overdue` — открытые просроченные |
| `intranova_tickets_open{status}` | заявки по статусам |
| `intranova_job_duration_seconds{task,result}`, `intranova_job_runs_total{task,result}`, `intranova_job_lease_skipped_total{task}` | периодические задачи Worker и работа lease |
| `intranova_message_processing_duration_seconds{message_type,result}` | время обработки сообщения RabbitMQ |
| `intranova_signalr_connections`, `intranova_signalr_notifications_pushed_total{kind}` | SignalR: открытые соединения и отправленные уведомления |
| `rabbitmq_queue_messages_ready{queue}`, `rabbitmq_queue_messages{queue}`, `rabbitmq_queue_consumers{queue}` | длины очередей и число consumer'ов (плагин `rabbitmq_prometheus`, путь `/metrics/per-object`) |

Правила алертов (`k8s/monitoring/prometheus.yaml`): `ServiceDown`, `OutboxDeliveryFailing`, `OutboxDeadMessages`, `QueueBacklog`, `DeadLetters` (сообщения в очередях `_error`), `JobFailing`, `HighErrorRate`. Их состояние видно на странице **Alerts** Prometheus.

Примеры запросов: `sum by (priority) (increase(intranova_tickets_created_total[1h]))`, `histogram_quantile(0.95, sum by (le, service) (rate(http_request_duration_seconds_bucket[5m])))`.

## Трассировки: OpenTelemetry → Jaeger

Трассируются входящие HTTP-запросы, исходящие HTTP-вызовы (SupportService → IdentityService при назначении), запросы Npgsql, публикация и обработка сообщений MassTransit, а также собственные спаны: `outbox publish`, `job sla-monitor` и `SignalR push`.

Outbox сохраняет `trace_parent` HTTP-запроса и продолжает от него трассу при публикации. Поэтому одна трасса проходит WebAPI → RabbitMQ → Worker → PostgreSQL → RabbitMQ → SignalR (пример — в [отчёте](report.md#пример-сквозной-трассы-webapi--worker--db--signalr)). SQL-запросы фоновых опросов без родительского спана (захват outbox, проверка lease, health-пробы) не записываются, чтобы не засорять Jaeger. Экспорт включается переменной `OTEL_EXPORTER_OTLP_ENDPOINT`; в Kubernetes она задана в ConfigMap и указывает на Jaeger в `intranova-monitoring`.

## Локально без Kubernetes

```powershell
docker compose --env-file ..\.intranova-secrets\local.env --profile monitoring up -d jaeger prometheus
$env:OTEL_EXPORTER_OTLP_ENDPOINT = 'http://127.0.0.1:4317'
.\scripts\Start-LocalService.ps1 -Service Support
```

Jaeger: [http://127.0.0.1:16686](http://127.0.0.1:16686), Prometheus: [http://127.0.0.1:9090](http://127.0.0.1:9090). Prometheus опрашивает сервисы на портах 8081–8083 хоста.
