# RabbitMQ в IntraNova

`SupportService` использует MassTransit для публикации событий. В интеграционном тесте публикация идёт через `IPublishEndpoint` из контейнера зависимостей сервиса. `NotificationService` обрабатывает `TicketCreated` и пишет идентификаторы события и заявки в лог.

Событие `TicketCreated` публикуется в exchange `IntraNova.Messaging:TicketCreated`. RabbitMQ направляет его через exchange `notification-ticket-created` в одноимённую очередь. MassTransit создаёт очередь и привязки при запуске `NotificationService`. Перед первой публикацией дождитесь готовности этого сервиса.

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
