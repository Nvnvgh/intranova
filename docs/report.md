# Отчёт: соответствие требованиям к проекту

Документ сопоставляет требования курса с реализацией IntraNova и описывает схему базы данных, индексы, топологию очередей, телеметрию и CI/CD. Функциональный объём — техподдержка (заявки, назначение исполнителей, статусы, сроки); чаты, база знаний и планирование не входят в релиз.

## Архитектура

```text
 Браузер ──HTTP/WebSocket──► frontend (nginx, API-шлюз)
                                │ /api/auth,/api/users   │ /api/tickets       │ /api/notifications, /hubs
                                ▼                        ▼                    ▼
                        IdentityService           SupportService        NotificationService
                        (JWT, роли)               (WebAPI: CRUD,        (SignalR-хаб + REST
                                                  outbox-публикация)    ленты уведомлений)
                                                        │ outbox                ▲ NotificationCreated
                                                        ▼                       │
                                                    RabbitMQ ─────────────► WorkerService
                                                        ▲  TicketCreated,      (очередь, периодические
                                                        │  TicketStatusChanged  задачи, lease, idempotency)
                                                        └── TicketOverdue ◄─────┘
                              PostgreSQL: схемы identity, support, worker, notification
```

| Роль из требований | Сервис | Что делает |
| --- | --- | --- |
| WebAPI (REST) | `SupportService`, `IdentityService` | CRUD заявок, комментарии, история; регистрация и вход (JWT); публикация событий в RabbitMQ через transactional outbox |
| Worker | `WorkerService` | обработка событий из очередей (идемпотентно), периодические задачи с lease-блокировками, метрики очередей задач |
| SignalR | `NotificationService` | хаб `/hubs/notifications`: push уведомлений клиентам в реальном времени; REST-лента уведомлений |
| Заготовки | `ChatService`, `KnowledgeService` | только health/metrics; функциональность вне объёма релиза |

## Стек и инфраструктура

| Требование | Реализация |
| --- | --- |
| C#, ASP.NET Core | .NET 8, ASP.NET Core Web API / minimal API |
| ≥ 3 микросервиса, Docker + Kubernetes | 6 сервисов + фронтенд; [Dockerfile](../Dockerfile), [front/Dockerfile](../front/Dockerfile), манифесты [k8s/base](../k8s/base) |
| Деплой | minikube: [инструкция](deploy.md), скрипты `scripts/*.ps1` |
| RabbitMQ + MassTransit | MassTransit 8.5 ([src/Messaging](../src/Messaging)) |
| Конфигурация из env, секреты вне репозитория | ConfigMap `intranova-config` + Secret `intranova-app`; локальные секреты в `..\.intranova-secrets` |
| Логи | Serilog → stdout JSON → Filebeat → Elasticsearch → Kibana |
| Метрики | prometheus-net, `/metrics` у каждого сервиса; RabbitMQ — плагин `rabbitmq_prometheus` |
| Трассировки | OpenTelemetry → OTLP → Jaeger |
| CI/CD | GitHub Actions: [ci.yml](../.github/workflows/ci.yml), [deploy-minikube.yml](../.github/workflows/deploy-minikube.yml) |

## Общие требования к сервисам

| Требование | Где |
| --- | --- |
| Dockerfile + манифесты | `Dockerfile` (параметр `SERVICE_NAME`), `k8s/base/*-service.yaml` |
| HTTP на `0.0.0.0:80` | `ASPNETCORE_URLS=http://0.0.0.0:80` в Dockerfile и ConfigMap |
| health / readiness | `/health/live` (процесс), `/health/ready` (PostgreSQL, MassTransit); startup/liveness/readiness-пробы в манифестах |
| Конфигурация из env | `ConnectionStrings__Postgres`, `RabbitMq__*`, `OTEL_EXPORTER_OTLP_ENDPOINT`, `Jwt__SigningKey`, `Features__*`, `RateLimiting__*`, `Worker__*` |
| Feature flags | `Features__RateLimiting`, `Features__RealtimeNotifications`, `Features__SlaMonitor` ([FeatureFlags.cs](../src/Shared/Application/FeatureFlags.cs)); значения пишутся в лог при старте |
| Логи с correlationId и traceId | поля `CorrelationId`, `@tr` (trace id), `@sp` (span id) в каждой записи |
| Unit- и интеграционные тесты | `tests/IntraNova.UnitTests`, `tests/IntraNova.Messaging.IntegrationTests` |

## База данных (PostgreSQL)

Каждый сервис работает в своей схеме. Схемы создаются идемпотентными миграциями при старте под `pg_advisory_xact_lock`, поэтому реплики не конфликтуют.

| Требуемая сущность | Таблицы |
| --- | --- |
| Users | `intranova_identity.users` |
| Tasks / Jobs | `intranova_support.tickets` (заявки), `intranova_worker.jobs` (периодические задачи Worker) |
| Events / Logs | `intranova_support.outbox_messages` (исходящие события), `intranova_support.ticket_history` (журнал действий), `intranova_notification.processed_events` (обработанные события) |
| Прочее | `ticket_comments`, `notifications`, `notification_reads` |

### Состояние и lease

| Таблица | status | attempts | lastUpdated | lease |
| --- | --- | --- | --- | --- |
| `outbox_messages` | `Pending → Processing → Published` / `Dead` | `attempts`, `next_attempt_at`, `last_error` | `updated_at` | `locked_by`, `locked_until` (30 с) |
| `worker.jobs` | `Idle` / `Running` / `Failed` | `attempts` (подряд неудачных запусков) | `updated_at`, `last_started_at`, `last_finished_at`, `last_duration_ms` | `locked_by`, `locked_until` (2 мин), `next_run_at` |
| `tickets` | `New → InProgress → Resolved → Closed` | — | `updated_at` | `SELECT … FOR UPDATE` в транзакции |

Lease работает так: экземпляр атомарно (`UPDATE … WHERE locked_until < now()`) записывает себя в `locked_by` и срок `locked_until`. Завершить работу может только владелец (`WHERE locked_by = @owner`). Если экземпляр упал, срок lease истекает, и работу забирает другой. Состояние задач Worker отдаёт `GET /api/jobs` (только операторам).

### Индексы

| Индекс | Запрос, который он ускоряет |
| --- | --- |
| `users.normalized_username` UNIQUE | вход и проверка уникальности имени |
| `tickets_author_created_idx (author_id, created_at DESC, id)` | «Мои заявки» сотрудника |
| `tickets_created_idx (created_at DESC, id)` | общая очередь оператора |
| `tickets_open_due_idx (due_at) WHERE status IN ('New','InProgress')` | поиск просроченных заявок (SLA-задача, фильтр `overdue=true`) |
| `tickets_idempotency_idx UNIQUE (author_id, idempotency_key) WHERE idempotency_key IS NOT NULL` | защита от дублей при повторной отправке (`Idempotency-Key`) |
| `ticket_history_ticket_idx (ticket_id, id)` | история заявки |
| `ticket_comments_ticket_idx (ticket_id, created_at, id)` | комментарии заявки |
| `outbox_dispatch_idx (status, next_attempt_at, occurred_at) WHERE status IN ('Pending','Processing')` | захват пачки неотправленных событий |
| `processed_events PRIMARY KEY (event_id)` | идемпотентность consumer'ов |
| `notifications_recipient_idx (recipient_id, created_at DESC)`, `notifications_role_idx (recipient_role, created_at DESC)` | лента уведомлений пользователя и роли |
| `notification_reads PRIMARY KEY (notification_id, user_id)` | отметки «прочитано», счётчик непрочитанных |

Атомарность: изменение заявки, запись в историю и событие в outbox — одна транзакция; уведомления и отметка `processed_events` — одна транзакция.

## Очереди (RabbitMQ + MassTransit)

Топология и обработка ошибок — в [README](../README.md#очереди-rabbitmq) и [гайде RabbitMQ](rabbitmq.md). Кратко:
- **Retry:** consumer'ы — 5 попыток с экспоненциальной задержкой 0,2–10 с; outbox — 10 попыток с задержкой 2 с…5 мин.
- **DLQ:** сообщение, не обработанное после повторов, MassTransit переносит в `<очередь>_error`; сообщения неизвестного типа — в `<очередь>_skipped`. Алерт `DeadLetters`.
- **Poison messages:** сообщение, которое не десериализуется, сразу уходит в `_error`. Событие outbox, не отправленное за 10 попыток, получает статус `Dead`; метрика `intranova_outbox_dead_messages`, алерт `OutboxDeadMessages`.
- **Сценарии:** события создания и изменения заявок (`TicketCreated`, `TicketStatusChanged`), асинхронная задача контроля сроков (`TicketOverdue`), нотификации SignalR (`NotificationCreated`).

## Телеметрия

| Требование | Метрика / реализация |
| --- | --- |
| HTTP duration, success/error | `http_request_duration_seconds`, `http_requests_received_total{code}` |
| Длины очередей | `rabbitmq_queue_messages_ready{queue}`, `rabbitmq_queue_messages{queue}` (включая `_error`) |
| Длительность задач | `intranova_job_duration_seconds{task,result}`, `intranova_message_processing_duration_seconds{message_type,result}`, `intranova_outbox_batch_duration_seconds` |
| `tasks_pending_total` | `intranova_tasks_pending_total{queue="outbox"\|"tickets_unassigned"\|"tickets_overdue"}` |
| Прочие бизнес-метрики | `intranova_tickets_created_total`, `intranova_ticket_transitions_total`, `intranova_tickets_open{status}`, `intranova_signalr_connections`, `intranova_signalr_notifications_pushed_total` |
| Логи: уровни, correlationId, traceId | Serilog JSON: `@l`, `CorrelationId`, `@tr`, `@sp`; конфигурация ELK — в [мониторинге](monitoring.md#логи-serilog--filebeat--elasticsearch--kibana) |
| Трассировки через HTTP, RabbitMQ, SignalR | W3C traceparent по HTTP; MassTransit передаёт контекст в заголовках сообщений; outbox сохраняет `trace_parent` и продолжает трассу; спан `SignalR push` |

### Пример сквозной трассы WebAPI → Worker → DB → SignalR

Запрос `POST /api/tickets/{id}/assign` образует в Jaeger одну трассу:

```text
SupportService       POST api/tickets/{id:guid}/assign
  SupportService       GET → IdentityService GET /api/users/{id:guid} → PostgreSQL (проверка исполнителя)
  SupportService       intranova ×4 (PostgreSQL: блокировка заявки, обновление, история, outbox)
  SupportService       outbox publish                      ← фоновый publisher продолжает трассу по trace_parent
    SupportService       IntraNova.Messaging:TicketStatusChanged send
      WorkerService        notification-ticket-status-changed receive → process
        WorkerService        intranova ×3 (PostgreSQL: processed_events, notifications)
        WorkerService        IntraNova.Messaging:NotificationCreated send
          NotificationService  realtime-notifications-<pod> receive → process
            NotificationService  SignalR push
```

Это реальная трасса из кластера: 24 спана, 4 сервиса, около 1,8 с, из которых до секунды — ожидание следующего опроса outbox.

Тот же `CorrelationId` из заголовка `X-Correlation-Id` есть в логах всех четырёх шагов и в сообщении, которое получает браузер. Это проверяет интеграционный тест `TicketLifecycleTests`.

## CI/CD

| Этап | Где |
| --- | --- |
| Сборка, анализаторы (`TreatWarningsAsErrors`), `dotnet format` | job `checks` |
| Unit-тесты с порогом покрытия 60% | job `checks`, шаг с проверкой отчёта coverlet |
| Интеграционные тесты (PostgreSQL + RabbitMQ как сервисы Actions) | job `checks` |
| Линтер и сборка фронтенда (oxlint, tsc, vite) | job `frontend` |
| Docker-сборка всех образов | job `docker` (на каждый PR) |
| Push в GHCR | job `publish` (только `main`) |
| Deploy | `deploy-minikube.yml`: проверка, что для SHA прошёл CI, затем на self-hosted runner применяются Secrets, образы из GHCR и smoke-тест |
| Секреты | GitHub Actions Secrets → Kubernetes Secrets (`Set-KubernetesSecrets.ps1 -FromEnvironment`) |
| Локальный запуск | `scripts/*.ps1`, [инструкция по деплою](deploy.md) |

CI запускается на каждый PR в `main`. Для автоматического деплоя нужен зарегистрированный self-hosted runner с minikube (описано в [инструкции](deploy.md#деплой-через-github-actions)).

## Тестирование

| Уровень | Что проверяется |
| --- | --- |
| Unit (88 тестов, 100% строк бизнес-логики) | правила статусов и назначения, SLA, маршрутизация уведомлений, retry/Dead-политика outbox, расписание задач, детерминированный id события просрочки, correlationId, разбиение rate limiting, группы SignalR, валидация входных данных |
| Integration (6 тестов) | REST-эндпоинты всех сценариев техподдержки; publisher/consumer RabbitMQ; БД (сохранение после перезапуска, гонка назначения, lease задач с перехватом после истечения, Dead-сообщение outbox); rate limiting и `X-Correlation-Id` |
| E2E | `TicketLifecycleTests`: API → outbox → RabbitMQ → Worker → БД → RabbitMQ → SignalR-клиент получает уведомление с тем же correlationId |

## Безопасность

| Требование | Реализация |
| --- | --- |
| Аутентификация и авторизация | JWT (HS256, проверка issuer/audience/срока), роли `Employee` и `Operator`, атрибуты `[Authorize(Roles=…)]`; SignalR — тот же JWT через `access_token` |
| Валидация входных данных | DataAnnotations и явные проверки (длина, пустые строки, `\0`, перечисления, сроки); ответы `400` в формате ProblemDetails |
| Глобальная обработка исключений | `GlobalExceptionHandler`: ProblemDetails с `traceId` и `correlationId`, без деталей исключения; ошибки БД → `503` |
| Rate limiting | fixed window: 600 запросов/мин на пользователя (или IP), 20 попыток входа и регистрации в минуту на IP; ответ `429` с `Retry-After`; флаг `Features__RateLimiting` |
| Секреты | только в Kubernetes Secrets, GitHub Secrets и локальном файле вне репозитория; пароли хранятся как хеши (PBKDF2) |
