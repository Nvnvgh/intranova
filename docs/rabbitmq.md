# RabbitMQ в IntraNova

`SupportService` не публикует события напрямую из HTTP-запроса. Изменение заявки и событие записываются в одной транзакции PostgreSQL в таблицу `intranova_support.outbox_messages`. Фоновый `OutboxPublisher` забирает пачки сообщений через `FOR UPDATE SKIP LOCKED` (несколько реплик не мешают друг другу), публикует их через MassTransit и помечает доставленными. При ошибке сообщение повторяется с задержкой 2, 4, 8 … секунд, не более 5 минут; причина сохраняется в `last_error`, а счётчик — в метрике `intranova_outbox_failures_total`.

Идентификатор строки outbox становится `MessageId` и `EventId` события. `NotificationService` записывает `EventId` в `intranova_notification.processed_events` в той же транзакции, что и уведомления, поэтому повторная доставка не создаёт дублей. Временные ошибки обработки повторяются политикой `UseMessageRetry` (5 попыток, экспоненциальная задержка 0,2–10 с), после чего сообщение уходит в очередь `<endpoint>_error`.

| Событие | Exchange | Очередь NotificationService |
| --- | --- | --- |
| `TicketCreated` | `IntraNova.Messaging:TicketCreated` | `notification-ticket-created` |
| `TicketStatusChanged` | `IntraNova.Messaging:TicketStatusChanged` | `notification-ticket-status-changed` |
| `TicketOverdue` | `IntraNova.Messaging:TicketOverdue` | `notification-ticket-overdue` |

MassTransit создаёт очереди и привязки при запуске `NotificationService`. Сообщения, опубликованные до первого запуска NotificationService, в его очереди не попадут.

В minikube оба сервиса берут `RabbitMq__Host`, `RabbitMq__Port` и `RabbitMq__VirtualHost` из ConfigMap, а `RabbitMq__Username` и `RabbitMq__Password` — из Kubernetes Secret. `/health/ready` учитывает состояние MassTransit. `/health/live` отвечает за состояние процесса.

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
