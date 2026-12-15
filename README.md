# IntraNova

IntraNova — корпоративная система техподдержки. Сотрудники создают заявки, обсуждают их с операторами и подтверждают решение или возвращают заявку в работу. Операторы видят общую очередь, назначают исполнителей, меняют приоритеты и сроки. Уведомления об изменениях приходят в реальном времени.

Сервисы работают на ASP.NET Core (.NET 8), хранят данные в PostgreSQL и обмениваются событиями через RabbitMQ. Веб-интерфейс написан на React.

## API

При локальном запуске Vite проксирует запросы с `http://127.0.0.1:5173` в нужный сервис. Чтобы отправить запрос напрямую, откройте Swagger по ссылке в названии сервиса.

| Сервис | Основные маршруты | Назначение |
| --- | --- | --- |
| [Identity](http://127.0.0.1:8081/swagger) | `POST /api/auth/register`, `POST /api/auth/login`, `GET /api/users/me` | Регистрация сотрудника, вход и получение профиля |
| [Support](http://127.0.0.1:8082/swagger) | `POST /api/tickets`, `GET /api/tickets`, `GET /api/tickets/{id}` | Создание заявки, список и карточка заявки |
| [Support](http://127.0.0.1:8082/swagger) | `POST /api/tickets/{id}/assign`, `PATCH /api/tickets/{id}/status`, `PATCH /api/tickets/{id}/deadline` | Назначение исполнителя, изменение статуса, приоритета и срока |
| [Notification](http://127.0.0.1:8083/swagger) | `GET /api/notifications`, `POST /api/notifications/{id}/read` | Лента уведомлений и отметка о прочтении |
| [Worker](http://127.0.0.1:8084/swagger) | `GET /api/jobs` | Состояние фоновых задач для операторов |

Для регистрации и входа передайте в JSON поля `username` и `password`. Для защищённых запросов возьмите `accessToken` из ответа на вход и передайте его в заголовке `Authorization: Bearer <accessToken>`. Уведомления в реальном времени доступны через SignalR по пути `/hubs/notifications`.

## Локальный запуск

Понадобятся PowerShell 7, Docker Desktop в режиме Linux-контейнеров, .NET 8 SDK и Node.js 24 с npm. Запустите Docker Desktop и выполняйте команды из корня репозитория.

1. Создайте файл с локальными паролями и ключом JWT, затем запустите PostgreSQL и RabbitMQ. Скрипт сохраняет существующий `local.env` без изменений.

   ```powershell
   .\scripts\New-LocalSecrets.ps1
   docker compose --env-file ..\.intranova-secrets\local.env up -d --wait postgres rabbitmq
   ```

2. Запустите каждый сервис в отдельном окне PowerShell. При первом запуске Identity задайте логин оператора (3–50 латинских букв, цифр, точек, дефисов или подчёркиваний) и пароль длиной 12–128 символов. При следующих запусках уберите флаг `-BootstrapOperator`.

   ```powershell
   .\scripts\Start-LocalService.ps1 -Service Identity -BootstrapOperator
   .\scripts\Start-LocalService.ps1 -Service Support
   .\scripts\Start-LocalService.ps1 -Service Notification
   .\scripts\Start-LocalService.ps1 -Service Worker
   ```

3. В ещё одном окне запустите веб-интерфейс.

   ```powershell
   Set-Location front
   npm ci
   npm run dev
   ```

4. Откройте [IntraNova](http://127.0.0.1:5173). Зарегистрируйтесь как сотрудник, чтобы создать заявку, или войдите под учётной записью оператора, чтобы взять её в работу.

Для запуска в Kubernetes воспользуйтесь [инструкцией по развёртыванию в minikube](docs/deploy.md#локальный-деплой).
