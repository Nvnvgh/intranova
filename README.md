# IntraNova

Корпоративная платформа техподдержки: сотрудники создают обращения, операторы назначают исполнителей и решают заявки в установленные сроки, уведомления приходят в реальном времени. Требования — в [паспорте проекта](passport.md), соответствие требованиям курса — в [отчёте](docs/report.md).

## Сервисы

| Сервис | Роль | Назначение |
| --- | --- | --- |
| `IdentityService` | WebAPI | регистрация, вход (JWT), роли `Employee` и `Operator`, справочник операторов |
| `SupportService` | WebAPI | заявки: приоритеты и сроки, назначение, статусы, история, комментарии; публикация событий через transactional outbox |
| `WorkerService` | Worker | обработка событий из RabbitMQ (идемпотентно), периодические задачи с lease-блокировками, метрики очередей задач |
| `NotificationService` | SignalR | хаб `/hubs/notifications` для уведомлений в реальном времени и REST-лента уведомлений |
| `ChatService`, `KnowledgeService` | — | заготовки для следующих релизов (health, metrics) |
| `front` | шлюз | React + MUI; в Kubernetes — nginx, который отдаёт интерфейс и проксирует `/api` и `/hubs` |

Общие библиотеки: `src/Shared` (логи, трассировки, метрики, correlationId, feature flags, rate limiting, обработка ошибок), `src/Auth` (JWT), `src/Messaging` (контракты событий, MassTransit), `src/Notifications` (хранилище уведомлений).

Стек: .NET 8, ASP.NET Core, PostgreSQL, RabbitMQ + MassTransit, SignalR, Serilog, Prometheus, OpenTelemetry + Jaeger, ELK, Docker, Kubernetes (minikube), GitHub Actions.

## Очереди RabbitMQ

MassTransit создаёт для каждого типа сообщения fanout-exchange `IntraNova.Messaging:<Тип>`. Очереди consumer'ов привязаны к нему через одноимённый exchange.

| Сообщение | Кто публикует | Exchange | Очередь (consumer) |
| --- | --- | --- | --- |
| `TicketCreated` | SupportService (outbox) | `IntraNova.Messaging:TicketCreated` | `notification-ticket-created` (WorkerService) |
| `TicketStatusChanged` | SupportService (outbox) | `IntraNova.Messaging:TicketStatusChanged` | `notification-ticket-status-changed` (WorkerService) |
| `TicketOverdue` | WorkerService (задача `sla-monitor`) | `IntraNova.Messaging:TicketOverdue` | `notification-ticket-overdue` (WorkerService) |
| `NotificationCreated` | WorkerService (после сохранения уведомления) | `IntraNova.Messaging:NotificationCreated` | `realtime-notifications-<под>` — временная очередь у каждой реплики NotificationService, чтобы каждая получала все уведомления для своих SignalR-подключений |

```text
SupportService ─outbox─► [TicketCreated / TicketStatusChanged] ─► notification-ticket-* ─► WorkerService
WorkerService (sla-monitor) ─► [TicketOverdue] ─► notification-ticket-overdue ─► WorkerService
WorkerService ─► [NotificationCreated] ─► realtime-notifications-<реплика> ─► NotificationService ─SignalR─► браузер
```

**Обработка ошибок:**
- **Retry:** 5 попыток с экспоненциальной задержкой 0,2–10 с (`UseMessageRetry`).
- **DLQ:** после неудачных повторов сообщение переносится в `<очередь>_error`; сообщения без consumer'а — в `<очередь>_skipped`.
- **Poison messages:** сообщение, которое не удаётся десериализовать, сразу уходит в `_error`. Событие outbox, не отправленное за 10 попыток, получает статус `Dead`.
- **Идемпотентность:** `EventId` события сохраняется в `processed_events`, и повторная доставка не создаёт дублей.
- **Мониторинг ошибок:** длины очередей, включая `_error`, собирает Prometheus; алерты `QueueBacklog`, `DeadLetters`, `OutboxDeadMessages`.

Подробности — в [гайде RabbitMQ](docs/rabbitmq.md).

## Документация

- [Отчёт: требования, БД и индексы, очереди, телеметрия, CI/CD](docs/report.md)
- [Инструкция по деплою](docs/deploy.md)
- [Развёртывание в minikube: подробности](docs/kubernetes.md)
- [Мониторинг](docs/monitoring.md)
- [RabbitMQ и интеграционные тесты](docs/rabbitmq.md)
- [Спринт 3: функциональность и API техподдержки](docs/sprint-3.md)

## Быстрый старт в Kubernetes

```powershell
.\scripts\Start-Minikube.ps1 -MemoryMb 6656 -Cpus 6
.\scripts\New-LocalSecrets.ps1
.\scripts\Set-KubernetesSecrets.ps1
.\scripts\Build-LocalImages.ps1
.\scripts\Deploy-Kubernetes.ps1 -WithMonitoring
.\scripts\Test-Kubernetes.ps1
kubectl --context intranova -n intranova port-forward service/frontend 8080:80
```

Приложение откроется на [http://localhost:8080](http://localhost:8080). Как создать первого оператора, описано в [инструкции по деплою](docs/deploy.md#3-секреты).

## Локальный запуск без Kubernetes

```powershell
docker compose --env-file ..\.intranova-secrets\local.env up -d --wait postgres rabbitmq
.\scripts\Start-LocalService.ps1 -Service Identity -BootstrapOperator   # порт 8081
.\scripts\Start-LocalService.ps1 -Service Support                       # 8082
.\scripts\Start-LocalService.ps1 -Service Notification                  # 8083
.\scripts\Start-LocalService.ps1 -Service Worker                        # 8084
cd front; npm ci; npm run dev                                           # http://127.0.0.1:5173
```

Каждый сервис запускайте в отдельном терминале.
