# IntraNova

IntraNova — корпоративная система техподдержки. Сотрудники создают заявки, обсуждают их с операторами и подтверждают решение или возвращают заявку в работу. Операторы видят общую очередь, назначают исполнителей, меняют приоритеты и сроки. Уведомления об изменениях приходят в реальном времени.

Сервисы работают на ASP.NET Core (.NET 8), хранят данные в PostgreSQL и обмениваются событиями через RabbitMQ. Веб-интерфейс написан на React.

[API](#api) · [RabbitMQ](#rabbitmq-и-уведомления) · [Метрики](#метрики-prometheus) · [Алерты](#алерты) · [Логи и трассировка](#логи-и-трассировка) · [Запуск в Minikube](#локальный-запуск-через-minikube)

## API

После запуска в Minikube интерфейс и API доступны по адресу `http://localhost:8080`. Nginx направляет запросы `/api` и `/hubs` в соответствующие сервисы.

| Сервис | Основные маршруты | Назначение |
| --- | --- | --- |
| Identity | `POST /api/auth/register`, `POST /api/auth/login`, `GET /api/users/me` | Регистрация сотрудника, вход и получение профиля |
| Identity | `GET /api/users?role=Operator`, `POST /api/users/operators` | Просмотр списка и добавление операторов. Доступно только операторам |
| Support | `POST /api/tickets`, `GET /api/tickets`, `GET /api/tickets/{id}` | Создание заявки, список и карточка заявки |
| Support | `GET /api/tickets/{id}/history`, `GET /api/tickets/{id}/comments`, `POST /api/tickets/{id}/comments` | История изменений, просмотр и добавление комментариев |
| Support | `POST /api/tickets/{id}/take` | Оператор берёт новую заявку в работу |
| Support | `POST /api/tickets/{id}/assign`, `PATCH /api/tickets/{id}/status`, `PATCH /api/tickets/{id}/deadline` | Назначение исполнителя, изменение статуса, приоритета и срока |
| Notification | `GET /api/notifications`, `POST /api/notifications/{id}/read`, `POST /api/notifications/read-all` | Лента уведомлений и отметка о прочтении одного или всех уведомлений |
| Worker | `GET /api/jobs` | Состояние фоновых задач для операторов |

Для регистрации и входа передайте в JSON поля `username` и `password`. Для защищённых запросов возьмите `accessToken` из ответа на вход и передайте его в заголовке `Authorization: Bearer <accessToken>`. Уведомления в реальном времени доступны через SignalR по пути `/hubs/notifications`.

Сотрудник видит свои заявки, оператор — всю очередь. Основной путь заявки — `New → InProgress → Resolved → Closed`. Если сотрудник возвращает решённую заявку в работу, она снова получает статус `InProgress`. Для безопасного повтора `POST /api/tickets` передайте тот же заголовок `Idempotency-Key`.

Срок решения зависит от приоритета. Для `Critical` он составляет 4 часа, для `High` — сутки, для `Normal` — 3 суток, для `Low` — 5 суток. Оператор может изменить срок. Фильтр `GET /api/tickets?overdue=true` выбирает открытые просроченные заявки.

## Архитектура и хранение данных

В Kubernetes приложение работает в пространстве имён `intranova`. Nginx отдаёт React-интерфейс, направляет HTTP-запросы в сервисы и поддерживает WebSocket для SignalR. При назначении заявки другому оператору Support запрашивает его учётную запись в Identity. Уведомления обрабатываются асинхронно.

Сервисы используют одну базу PostgreSQL с отдельными схемами. PostgreSQL и RabbitMQ хранят данные на постоянных томах объёмом 5 и 2 ГиБ соответственно.

| Сервис | Схема PostgreSQL | Ответственность |
| --- | --- | --- |
| IdentityService | `intranova_identity` | Пользователи, роли `Employee` и `Operator`, хеши паролей, выдача JWT |
| SupportService | `intranova_support` | Заявки, история, комментарии и события, ожидающие публикации |
| WorkerService | `intranova_worker` | Расписание фоновых задач, блокировки, результаты запусков. Worker также читает заявки и записывает уведомления |
| NotificationService | `intranova_notification` | Общие с Worker данные об обработанных событиях, уведомлениях и отметках о прочтении |

ChatService и KnowledgeService пока предоставляют только служебные маршруты для состояния сервиса и метрик.

## RabbitMQ и уведомления

Когда сотрудник создаёт заявку, Support сохраняет её вместе с событием в PostgreSQL. После фиксации транзакции API возвращает карточку заявки. Фоновый процесс отправляет событие в RabbitMQ, Worker определяет получателей и сохраняет уведомления. Notification передаёт их подключённым клиентам через SignalR.

```mermaid
flowchart LR
    S[Support] -->|Заявка и событие| O[(PostgreSQL · outbox)]
    O --> P[OutboxPublisher]
    P -->|TicketCreated, TicketStatusChanged| Q[RabbitMQ]
    W[Worker] -->|TicketOverdue| Q
    Q -->|События заявок| W
    W -->|Уведомления| D[(PostgreSQL · лента)]
    W -->|NotificationCreated| Q
    Q -->|NotificationCreated| N[Notification]
    D --> N
    N -->|SignalR и REST| B[Браузер]
```

### Обменники и очереди

[MassTransit](src/Messaging/RabbitMqMessagingExtensions.cs) подключается к RabbitMQ по AMQP на порту `5672` в виртуальном хосте `/`. Для каждого [типа события](src/Messaging) создаётся обменник типа `fanout` с именем `IntraNova.Messaging:<тип события>`. Он направляет копию сообщения в каждую привязанную очередь через обменник с именем этой очереди. Внутри кластера порт `15672` обслуживает RabbitMQ Management, а `15692` отдаёт метрики Prometheus.

| Событие | Издатель | Очередь | Кто получает уведомление |
| --- | --- | --- | --- |
| `TicketCreated` | Support через outbox | `notification-ticket-created` | Все операторы |
| `TicketStatusChanged` | Support через outbox | `notification-ticket-status-changed` | Автор или исполнитель в зависимости от действия |
| `TicketOverdue` | Задача `sla-monitor` в Worker | `notification-ticket-overdue` | Исполнитель, а если он ещё не назначен — все операторы |
| `NotificationCreated` | Worker после сохранения уведомления | `realtime-notifications-<имя пода>` | Подключения конкретного пользователя или группы операторов |

Реплики Worker делят между собой первые три очереди. При взятии заявки в работу и решении [обработчик](src/WorkerService/NotificationRouter.cs) уведомляет автора, при назначении — автора и нового исполнителя, при повторном открытии и закрытии — исполнителя. Инициатор изменения не получает уведомление о собственном действии.

У каждой реплики Notification своя временная очередь. Все реплики получают событие и отправляют сообщение `notification` своим подключениям в группе `user:<id>` или `role:Operator`. Браузер обновляет ленту через `GET /api/notifications` при получении сообщения, восстановлении соединения и раз в минуту. Поэтому сохранённые уведомления доступны и после разрыва соединения.

### Повторная доставка и ошибки

- **Публикация.** Изменение заявки и запись в `intranova_support.outbox_messages` входят в одну транзакцию. [OutboxPublisher](src/SupportService/Outbox/OutboxPublisher.cs) выбирает до 20 записей через `FOR UPDATE SKIP LOCKED`, резервирует их на 30 секунд и публикует вне транзакции. При успехе запись проходит состояния `Pending → Processing → Published`. После истечения блокировки незавершённую запись может забрать другая реплика.
- **Ошибки публикации.** При сбое запись возвращается в `Pending`. Задержка между попытками растёт с 2 секунд до 5 минут. После 10 неудачных попыток запись получает статус `Dead`, причина сохраняется в `last_error`.
- **Защита от дублей.** Идентификатор записи outbox становится `MessageId` и `EventId`. Worker записывает `EventId` в `intranova_notification.processed_events` в одной транзакции с уведомлениями. Повторная доставка события не создаёт вторую запись в ленте.
- **Ошибки обработки.** MassTransit выполняет до пяти повторов с задержкой от 0,2 до 10 секунд. После исчерпания повторов или при ошибке десериализации сообщение попадает в `<очередь>_error`. Для сообщений без подходящего обработчика предусмотрена очередь `<очередь>_skipped`.

Статус `Published` означает, что Support отправил событие брокеру. Обработка в Worker и отправка в SignalR происходят позднее. Привязки очередей создаются при запуске потребителей. События, опубликованные до создания привязки, в новую очередь не попадут.

### Фоновые задачи и сроки

Задача [sla-monitor](src/WorkerService/Jobs/SlaMonitorJob.cs) каждые 30 секунд выбирает до 100 заявок в статусах `New` и `InProgress` с истёкшим сроком. Реплики Worker согласуют запуск через двухминутную блокировку в `intranova_worker.jobs`. Для `TicketOverdue` идентификатор события вычисляется из идентификатора заявки и срока решения. Повторная публикация для того же срока даёт тот же `EventId`.

Каждая реплика Worker отдельно обновляет показатели очереди задач из PostgreSQL каждые 15 секунд. В [ConfigMap](k8s/base/configmap.yaml) заданы интервал `Worker__SlaCheckIntervalSeconds` и переключатели `Features__SlaMonitor`, `Features__RealtimeNotifications`, `Features__RateLimiting`. По умолчанию все три функции включены.

## Метрики Prometheus

Все шесть сервисов .NET публикуют метрики на `/metrics` через prometheus-net. Маршрут `/health/live` отражает состояние процесса, а `/health/ready` — готовность обслуживать запросы с учётом зарегистрированных зависимостей. Эти маршруты доступны внутри кластера. У nginx есть отдельный маршрут `/healthz`.

[Prometheus](k8s/monitoring/prometheus.yaml) в пространстве имён `intranova-monitoring` каждые 15 секунд собирает показатели сервисов и метрики RabbitMQ с `/metrics/per-object`. Для сервисов используется метка `service`, для очередей брокера — `queue`. Срок хранения составляет до трёх дней. Данные Prometheus находятся в томе `emptyDir` и теряются при удалении пода.

Счётчик накапливает события с момента запуска процесса. Текущее значение (gauge) может расти и уменьшаться. Гистограмма показывает распределение длительности в секундах. Метрики с метками разбиваются на отдельные ряды для каждого сочетания значений.

### Запросы, заявки и фоновые задачи

| Метрика | Тип | Что измеряет |
| --- | --- | --- |
| `http_requests_received_total` | Счётчик | HTTP-запросы по методу, маршруту и коду ответа |
| `http_request_duration_seconds` | Гистограмма | Длительность HTTP-запросов |
| `intranova_tickets_created_total` | Счётчик | Созданные заявки по приоритету `priority` |
| `intranova_ticket_transitions_total` | Счётчик | Изменения заявки по действию `action` — Take, Assign, Resolve, Reopen, Close |
| `intranova_tickets_open` | Текущее значение | Число заявок в каждом из состояний `New`, `InProgress`, `Resolved` по метке `status` |
| `intranova_tickets_overdue_total` | Счётчик | Просрочки, обнаруженные задачей `sla-monitor` |
| `intranova_tasks_pending_total` | Текущее значение | Объём ожидающей работы по категории `queue` |
| `intranova_job_runs_total` | Счётчик | Запуски по имени задачи `task` и результату `result` — `success` или `error` |
| `intranova_job_duration_seconds` | Гистограмма | Время выполнения задачи по `task` и `result` |
| `intranova_job_lease_skipped_total` | Счётчик | Пропуски запуска по `task`, пока задачу выполняет другая реплика или ещё не наступил срок запуска |

У `intranova_tasks_pending_total` метка `queue` обозначает выборку из PostgreSQL. Значение `outbox` объединяет записи `Pending` и `Processing`, `tickets_unassigned` показывает новые заявки, `tickets_overdue` — открытые заявки с истёкшим сроком. Показатель уменьшается по мере выполнения работы.

### Публикация, очереди и доставка

| Метрика | Тип | Что измеряет |
| --- | --- | --- |
| `intranova_outbox_published_total` | Счётчик | Успешные публикации по типу события `type` |
| `intranova_outbox_failures_total` | Счётчик | Неудачные попытки публикации по `type`, включая повторные |
| `intranova_outbox_dead_total` | Счётчик | Переходы в статус `Dead` по `type` |
| `intranova_outbox_dead_messages` | Текущее значение | Записи, которые сейчас находятся в статусе `Dead` в PostgreSQL |
| `intranova_outbox_batch_duration_seconds` | Гистограмма | Время получения и публикации пачки событий |
| `rabbitmq_queue_messages_ready` | Текущее значение | Сообщения, ожидающие выдачи потребителю, по очереди `queue` |
| `rabbitmq_queue_messages` | Текущее значение | Все сообщения очереди, включая выданные без подтверждения |
| `rabbitmq_queue_consumers` | Текущее значение | Подключённые потребители каждой очереди |
| `intranova_message_processing_duration_seconds` | Гистограмма | Время обработки сообщения по `message_type` и `result` |
| `intranova_notification_events_processed_total` | Счётчик | Обработанные Worker события заявок по `type` |
| `intranova_notification_events_duplicate_total` | Счётчик | Повторные события, которые Worker пропустил по `EventId` |
| `intranova_signalr_connections` | Текущее значение | Открытые соединения с хабом уведомлений |
| `intranova_signalr_notifications_pushed_total` | Счётчик | Отправки в группы SignalR по виду уведомления `kind`. Одна отправка может охватывать несколько подключений |

## Алерты

Prometheus вычисляет [правила](k8s/monitoring/prometheus.yaml) каждые 15 секунд. Алерт переходит в состояние `Firing`, когда условие непрерывно выполняется в течение указанного времени. `ServiceDown` имеет уровень `critical`, остальные правила — `warning`.

| Алерт | Условие | Длительность |
| --- | --- | --- |
| `ServiceDown` | Prometheus не может получить метрики сервиса | 2 мин |
| `OutboxDeliveryFailing` | За последние 5 минут была хотя бы одна ошибка публикации для данного типа события | 5 мин |
| `OutboxDeadMessages` | В PostgreSQL есть хотя бы одна запись outbox со статусом `Dead` | 1 мин |
| `QueueBacklog` | Более 100 сообщений в одной очереди ожидают выдачи | 5 мин |
| `DeadLetters` | В одной из очередей `*_error` есть сообщения | 1 мин |
| `JobFailing` | Более двух неудачных запусков одной задачи за последние 10 минут | 1 мин |
| `HighErrorRate` | За последние 5 минут сервис в среднем возвращал более 0,1 ответа HTTP 5xx в секунду | 5 мин |

## Логи и трассировка

**Логи.** Serilog пишет в стандартный вывод по одной JSON-строке на событие. [Filebeat](k8s/monitoring/filebeat.yaml) читает контейнерные логи пространства `intranova`, кроме текстовых логов фронтенда, и помещает поля приложения в объект `app`. Elasticsearch хранит события в ежедневных индексах `intranova-logs-YYYY.MM.DD`. В Kibana у записи доступны имя сервиса `app.service`, окружение `app.environment`, сообщение `app.@m`, уровень `app.@l` и исключение `app.@x`.

**Связь событий.** Сервис принимает непустой GUID в заголовке `X-Correlation-Id` или создаёт новый и возвращает его в ответе. Идентификатор сохраняется в outbox, передаётся через MassTransit и попадает в уведомление SignalR. Поле `app.CorrelationId` связывает записи одной операции в разных сервисах. Ответы об ошибках в формате Problem Details содержат `correlationId` и `traceId`.

**Распределённая трассировка.** [OpenTelemetry](src/Shared/Observability/ObservabilityExtensions.cs) отправляет данные в Jaeger по OTLP на порт `4317`. Трасса показывает входящий запрос ASP.NET Core, вызовы других сервисов, операции PostgreSQL через Npgsql и обработку сообщений MassTransit. Поле `trace_parent` в outbox позволяет продолжить трассу после завершения HTTP-запроса. Отдельные операции `outbox publish`, `job sla-monitor` и `SignalR push` показывают время фоновой работы. Идентификаторы трассы и её отдельных операций в логах — `app.@tr` и `app.@sp`.

## Локальный запуск через Minikube

Установите PowerShell 7.1 или новее, Docker Desktop, Minikube и kubectl. Запустите Docker Desktop в режиме Linux-контейнеров. Для приложения достаточно 2 ядер и 4 ГБ памяти. Для запуска с мониторингом при создании профиля на шаге 1 укажите `-MemoryMb 6656 -Cpus 6`. Выделите Docker Desktop больше памяти, чем кластеру. Для первой сборки нужен доступ в интернет.

Выполняйте команды в PowerShell из корня репозитория, где находится `IntraNova.sln`.

### 1. Запустите кластер и настройте секреты

```powershell
.\scripts\Start-Minikube.ps1 -MemoryMb 4096 -Cpus 2
.\scripts\New-LocalSecrets.ps1
.\scripts\Set-KubernetesSecrets.ps1
```

Скрипты запускают профиль `intranova`, создают файл `..\.intranova-secrets\local.env` и загружают пароли PostgreSQL, RabbitMQ и ключ JWT в пространство имён `intranova`. Сохраните этот файл для повторных запусков.

Для другого профиля укажите его имя в параметре `-Profile` при запуске кластера и сборке образов, в `-Context` при настройке секретов и развёртывании. Также замените имя профиля в `Apply-SecretObject`, `--context` и `minikube stop -p`. Имена пространств `intranova` и `intranova-monitoring` остаются прежними.

### 2. Задайте пароль первого оператора

При первом развёртывании выполните блок целиком. Введите пароль длиной от 12 до 128 символов. При запуске Identity создаст учётную запись `operator`.

```powershell
& {
    . .\scripts\Common.ps1
    $password = Read-Host 'Пароль оператора' -MaskInput
    if ([string]::IsNullOrWhiteSpace($password) -or $password.Length -notin 12..128) {
        throw 'Введите пароль длиной от 12 до 128 символов'
    }
    $secret = New-SecretObject 'intranova-bootstrap-operator' @{
        BootstrapOperator__Username = 'operator'
        BootstrapOperator__Password = $password
    }
    Apply-SecretObject $secret 'intranova'
}
```

### 3. Соберите образы и разверните приложение

Скрипт собирает шесть сервисов .NET и фронтенд. Для запуска с мониторингом добавьте `-WithMonitoring` к команде `Deploy-Kubernetes.ps1`.

```powershell
.\scripts\Build-LocalImages.ps1
.\scripts\Deploy-Kubernetes.ps1
```

Дождитесь завершения развёртывания. При первом запуске Minikube загружает образы PostgreSQL и RabbitMQ.

### 4. Откройте приложение

```powershell
kubectl --context intranova -n intranova port-forward service/frontend 8080:80
```

Оставьте терминал открытым и перейдите на [http://localhost:8080](http://localhost:8080). Зарегистрируйтесь как сотрудник и создайте заявку. Чтобы взять её в работу, войдите как `operator` с паролем из шага 2.

### Остановка и повторный запуск

Нажмите `Ctrl+C`, чтобы завершить перенаправление порта, затем остановите кластер с сохранением данных.

```powershell
minikube stop -p intranova
```

Для повторного запуска выполните `.\scripts\Start-Minikube.ps1` и снова откройте порт по инструкции из шага 4. Если изменили код, перед открытием порта повторите шаг 3.
