# RabbitMQ в IntraNova

## Публикация: transactional outbox с lease

`SupportService` не публикует события прямо из HTTP-запроса. Изменение заявки и событие записываются одной транзакцией PostgreSQL: событие попадает в таблицу `intranova_support.outbox_messages` со статусом `Pending`, вместе с `correlation_id` и `trace_parent` запроса.

Фоновый `OutboxPublisher` работает так:
1. **Захват.** Короткой транзакцией (`FOR UPDATE SKIP LOCKED`) переводит пачку сообщений в `Processing` и записывает себя в `locked_by` с lease `locked_until` на 30 секунд.
2. **Публикация.** Публикует сообщения вне транзакции, продолжая трассу и correlationId исходного запроса.
3. **Завершение.** Отмечает сообщение `Published` — только если lease ещё принадлежит ему.

При ошибке сообщение возвращается в `Pending` с задержкой 2, 4, 8 … секунд (не более 5 минут), а причина пишется в `last_error`. После 10 неудачных попыток сообщение считается poison-сообщением и получает статус `Dead`. Если реплика упала, её lease истекает, и сообщения забирает другая реплика.

Идентификатор строки outbox становится `MessageId` и `EventId` события.

## Обработка: WorkerService

| Событие | Публикует | Exchange | Очередь | Consumer |
| --- | --- | --- | --- | --- |
| `TicketCreated` | SupportService (outbox) | `IntraNova.Messaging:TicketCreated` | `notification-ticket-created` | WorkerService |
| `TicketStatusChanged` | SupportService (outbox) | `IntraNova.Messaging:TicketStatusChanged` | `notification-ticket-status-changed` | WorkerService |
| `TicketOverdue` | WorkerService, задача `sla-monitor` | `IntraNova.Messaging:TicketOverdue` | `notification-ticket-overdue` | WorkerService |
| `NotificationCreated` | WorkerService | `IntraNova.Messaging:NotificationCreated` | временная `realtime-notifications-<под>` у каждой реплики | NotificationService (SignalR) |

WorkerService записывает `EventId` в `intranova_notification.processed_events` в той же транзакции, что и уведомления, поэтому повторная доставка не создаёт дублей. Затем он публикует `NotificationCreated` для каждого уведомления. NotificationService получает их через временную очередь своей реплики — каждая реплика получает все уведомления — и отправляет в SignalR-группу пользователя или роли.

`TicketOverdue` получает детерминированный `EventId`, вычисленный из заявки и её срока. Если задача опубликовала событие, но не успела зафиксировать транзакцию, повторный запуск отправит событие с тем же id, и consumer его отбросит.

## Ошибки, DLQ и poison-сообщения

- **Retry.** Временные ошибки обработки повторяются политикой `UseMessageRetry`: 5 попыток, экспоненциальная задержка 0,2–10 с.
- **DLQ.** Сообщение, не обработанное после повторов, MassTransit переносит в `<очередь>_error` — например, `notification-ticket-created_error`. Это очередь недоставленных сообщений: их можно посмотреть в панели RabbitMQ и переотправить вручную.
- **Poison-сообщение.** Сообщение, которое не десериализуется, сразу попадает в `_error`.
- **Неизвестный тип.** Сообщение без consumer'а для своего типа уходит в `<очередь>_skipped`.
- **Наблюдение.** Длины всех очередей, включая `_error`, отдаёт плагин `rabbitmq_prometheus` (порт 15692). Алерты `DeadLetters` и `QueueBacklog`, для outbox — `OutboxDeadMessages`.

## CorrelationId и трассировка

- Фильтры MassTransit (`CorrelationFilters.cs`) переносят correlationId текущей операции в заголовок `CorrelationId` каждого публикуемого сообщения и восстанавливают его при обработке. Поэтому один и тот же `CorrelationId` виден в логах всех сервисов.
- Контекст трассировки MassTransit передаёт в заголовках сообщений.
- Фильтр consumer'ов пишет длительность обработки каждого сообщения в `intranova_message_processing_duration_seconds`.

MassTransit создаёт очереди и привязки при запуске WorkerService. Сообщения, опубликованные до первого запуска Worker, в его очереди не попадут.

## Локальная проверка

В PowerShell из корня репозитория запустите отдельные тестовые PostgreSQL и RabbitMQ. Порты `5433` и `5673` позволяют выполнить проверку рядом с экземплярами для разработки.

```powershell
$env:RabbitMq__Host = '127.0.0.1'
$env:RabbitMq__Port = '5673'
$env:RabbitMq__VirtualHost = 'intranova-test'
$env:RabbitMq__Username = 'intranova-test'
$env:RabbitMq__Password = [guid]::NewGuid().ToString('N')
$testDbPassword = [guid]::NewGuid().ToString('N')
$env:ConnectionStrings__Postgres = "Host=127.0.0.1;Port=5433;Database=intranova_test;Username=intranova_test;Password=$testDbPassword"

docker run --rm -d --name intranova-postgres-test `
  --publish 127.0.0.1:5433:5432 `
  --env POSTGRES_DB=intranova_test --env POSTGRES_USER=intranova_test `
  --env "POSTGRES_PASSWORD=$testDbPassword" postgres:17

docker run --rm -d --name intranova-rabbitmq-test `
  --publish "127.0.0.1:$($env:RabbitMq__Port):5672" `
  --env "RABBITMQ_DEFAULT_VHOST=$env:RabbitMq__VirtualHost" `
  --env "RABBITMQ_DEFAULT_USER=$env:RabbitMq__Username" `
  --env "RABBITMQ_DEFAULT_PASS=$env:RabbitMq__Password" `
  rabbitmq:4-management
```

Дождитесь готовности обеих зависимостей:

```powershell
docker exec intranova-postgres-test pg_isready -h 127.0.0.1 -U intranova_test -d intranova_test
docker exec --user rabbitmq intranova-rabbitmq-test rabbitmq-diagnostics -q check_running
```

Затем запустите тесты в том же окне:

```powershell
dotnet test IntraNova.sln
docker stop intranova-rabbitmq-test intranova-postgres-test
Remove-Item Env:RabbitMq__Host, Env:RabbitMq__Port, Env:RabbitMq__VirtualHost, Env:RabbitMq__Username, Env:RabbitMq__Password, Env:ConnectionStrings__Postgres
Remove-Variable testDbPassword
```

GitHub Actions поднимает отдельный RabbitMQ на время тестов. Для него используются тестовые учётные данные, заданные в CI.
