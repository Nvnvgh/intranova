# Спринт 3: техподдержка, мониторинг и развёртывание

Функциональный объём ограничен минимальным функционалом паспорта: **техподдержка — создание обращений, назначение исполнителей, контроль статусов и сроков**. Чаты, база знаний и планирование в этот релиз не входят; `ChatService` и `KnowledgeService` остаются заготовками с health-эндпоинтами.

## Что сделано

| Требование | Реализация |
| --- | --- |
| Создание обращений | `POST /api/tickets` с темой, описанием и приоритетом; заголовок `Idempotency-Key` защищает от дублей при повторной отправке |
| Назначение исполнителей | Оператор берёт заявку себе (`/take`) или назначает/переназначает любому оператору (`/assign`); SupportService проверяет исполнителя в IdentityService |
| Контроль статусов | Конечный автомат `New → InProgress → Resolved → Closed` с возвратом `Resolved → InProgress`; история изменений; комментарии |
| Контроль сроков | Срок решения по приоритету (SLA), смена приоритета/срока оператором, признак `isOverdue`, фильтр просроченных, фоновый контроль просрочки |
| RabbitMQ, Worker, повторы, идемпотентность | Transactional outbox + фоновый публикатор с экспоненциальными повторами; consumer'ы с `UseMessageRetry` и таблицей обработанных событий |
| Логи, метрики, трассировки | Serilog JSON → Filebeat → Elasticsearch/Kibana; `/metrics` для Prometheus с бизнес-метриками и алертами; OpenTelemetry → Jaeger |
| Ошибки и валидация | Глобальный `IExceptionHandler` с ProblemDetails и `traceId`; валидация входных данных во всех эндпоинтах |
| Тесты | 73 unit-теста (покрытие бизнес-логики 100 % строк, порог в CI 60 %), 3 интеграционных сценария на реальных PostgreSQL и RabbitMQ |
| Развёртывание | Образ фронтенда с nginx-шлюзом, манифесты k8s приложения и мониторинга, обновлённые скрипты и CI/CD |

## Жизненный цикл заявки

```text
            take / assign                resolve (исполнитель)          close (автор)
   New ───────────────────▶ InProgress ───────────────────────▶ Resolved ─────────────▶ Closed
                              ▲    │ assign (переназначение)        │
                              │    └───────────┘                    │
                              └──────────── reopen (автор) ─────────┘
```

| Действие | Кто | Эндпоинт |
| --- | --- | --- |
| Взять в работу | оператор | `POST /api/tickets/{id}/take` |
| Назначить исполнителя | оператор | `POST /api/tickets/{id}/assign` `{"assigneeId": "…"}` |
| Отметить решённой | назначенный оператор | `PATCH /api/tickets/{id}/status` `{"status":"Resolved"}` |
| Переоткрыть | автор | `PATCH /api/tickets/{id}/status` `{"status":"InProgress"}` |
| Подтвердить и закрыть | автор | `PATCH /api/tickets/{id}/status` `{"status":"Closed"}` |
| Изменить приоритет и срок | оператор | `PATCH /api/tickets/{id}/deadline` `{"priority":"Critical","dueAt":null}` |

Правила вынесены в чистый класс `TicketWorkflow` и покрыты unit-тестами. Конкурентные изменения сериализуются через `SELECT … FOR UPDATE`, поэтому при одновременном взятии назначается ровно один оператор.

## Сроки (SLA)

| Приоритет | Срок решения |
| --- | --- |
| `Critical` | 4 часа |
| `High` | 1 день |
| `Normal` (по умолчанию) | 3 дня |
| `Low` | 5 дней |

Открытая заявка просрочена, если текущее время позже `dueAt`; решённая или закрытая — если она решена позже срока. Оператор может сменить приоритет (срок пересчитывается от времени создания) или задать явный срок в будущем, не дальше года.

Фоновый `SlaMonitor` раз в `Support__SlaCheckIntervalSeconds` секунд (по умолчанию 30) находит просроченные открытые заявки и публикует `TicketOverdue` ровно один раз на каждый срок. После смены срока событие может прийти снова.

## API SupportService

| Метод | Путь | Описание |
| --- | --- | --- |
| `GET` | `/api/tickets?status=&assignee=me&overdue=true` | Сотрудник видит свои заявки, оператор — всю очередь |
| `GET` | `/api/tickets/{id}` | Заявка; чужая заявка для сотрудника — `404` |
| `GET` | `/api/tickets/{id}/history` | История действий: кто, когда, из какого статуса в какой |
| `GET`, `POST` | `/api/tickets/{id}/comments` | Комментарии автора и операторов; закрытая заявка не принимает новые |

В IdentityService добавлены эндпоинты для операторов: `GET /api/users?role=Operator` (выбор исполнителя), `GET /api/users/{id}` и `POST /api/users/operators` (оператор добавляет коллегу в команду поддержки).

NotificationService: SignalR-хаб `/hubs/notifications` (сообщение `notification`), `GET /api/notifications`, `POST /api/notifications/{id}/read`, `POST /api/notifications/read-all`.

WorkerService: `GET /api/jobs` — состояние периодических задач (только для операторов).

## События и надёжная доставка

```text
SupportService ──(одна транзакция)──▶ tickets + ticket_history + outbox_messages
      │
      └─ OutboxPublisher (lease 30 с, повторы 2с…5мин, после 10 попыток — Dead)
              │ MessageId = EventId
              ▼
          RabbitMQ ──▶ WorkerService
                         ├─ UseMessageRetry: 5 попыток с экспоненциальной задержкой, затем очередь _error
                         ├─ processed_events: повторная доставка того же EventId игнорируется
                         └─ NotificationCreated ──▶ RabbitMQ ──▶ NotificationService ──SignalR──▶ браузер
```

| Событие | Когда | Кого уведомляет |
| --- | --- | --- |
| `TicketCreated` | создана заявка | всех операторов |
| `TicketStatusChanged` | take / assign / resolve / reopen / close | автора или исполнителя (не того, кто сделал действие) |
| `TicketOverdue` | истёк срок | исполнителя, а если его нет — всех операторов |

Подробности о брокере — в [гайде RabbitMQ](rabbitmq.md).

## Демонстрация

1. Разверните кластер по [инструкции](kubernetes.md) и откройте фронтенд. Для локального запуска без Kubernetes: `Start-LocalService.ps1 -Service Identity -BootstrapOperator`, затем `-Service Support` и `-Service Notification` в отдельных терминалах и `npm run dev` в `front`.
2. Сотрудник регистрируется и создаёт заявку с приоритетом «Высокий»: срок — через сутки.
3. Оператор видит уведомление о новой заявке, открывает её и назначает исполнителем коллегу (коллегу можно создать через `POST /api/users/operators`).
4. Сотрудник получает уведомление о назначении. Исполнитель пишет комментарий и отмечает заявку решённой.
5. Сотрудник переоткрывает заявку или подтверждает решение и закрывает её. В карточке видна полная история.
6. В Jaeger видна трассировка запроса через SupportService, PostgreSQL и RabbitMQ; в Prometheus — `intranova_tickets_created_total`; в Kibana — JSON-логи с `@tr` (trace id).

## Тесты

```powershell
dotnet test tests/IntraNova.UnitTests --settings tests/IntraNova.UnitTests/coverage.runsettings --collect "XPlat Code Coverage"
```

Покрытие считается по классам бизнес-логики: `TicketWorkflow`, `TicketSla`, `TicketPriorities`, `TicketStatuses`, `Ticket`, `OutboxRetryPolicy`, `NotificationRouter`, `IdentityInput`, `IdentityPasswords`. Хранилища, контроллеры и хостинг проверяются интеграционными тестами (`tests/IntraNova.Messaging.IntegrationTests`), в том числе сценарием `TicketLifecycleTests` от регистрации до уведомления о просрочке. Как поднять для них PostgreSQL и RabbitMQ, описано в [гайде RabbitMQ](rabbitmq.md#локальная-проверка).

## Не входит в релиз

- Чаты, база знаний, планирование задач — исключены из объёма решением команды.
- Уведомления приходят через SignalR; если соединение потеряно, интерфейс раз в минуту запрашивает ленту сам.

Соответствие всем требованиям курса — в [отчёте](report.md).
- Elasticsearch в minikube работает без аутентификации и доступен только внутри кластера; для продуктивной среды нужно включить `xpack.security`.
