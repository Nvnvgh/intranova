# IntraNova

IntraNova — корпоративная система техподдержки. Сотрудники создают заявки, обсуждают их с операторами и подтверждают решение или возвращают заявку в работу. Операторы видят общую очередь, назначают исполнителей, меняют приоритеты и сроки. Уведомления об изменениях приходят в реальном времени.

Сервисы работают на ASP.NET Core (.NET 8), хранят данные в PostgreSQL и обмениваются событиями через RabbitMQ. Веб-интерфейс написан на React.

## API

После запуска в Minikube интерфейс и API доступны по адресу `http://localhost:8080`. Nginx направляет запросы `/api` и `/hubs` в соответствующие сервисы.

| Сервис | Основные маршруты | Назначение |
| --- | --- | --- |
| Identity | `POST /api/auth/register`, `POST /api/auth/login`, `GET /api/users/me` | Регистрация сотрудника, вход и получение профиля |
| Support | `POST /api/tickets`, `GET /api/tickets`, `GET /api/tickets/{id}` | Создание заявки, список и карточка заявки |
| Support | `POST /api/tickets/{id}/assign`, `PATCH /api/tickets/{id}/status`, `PATCH /api/tickets/{id}/deadline` | Назначение исполнителя, изменение статуса, приоритета и срока |
| Notification | `GET /api/notifications`, `POST /api/notifications/{id}/read` | Лента уведомлений и отметка о прочтении |
| Worker | `GET /api/jobs` | Состояние фоновых задач для операторов |

Для регистрации и входа передайте в JSON поля `username` и `password`. Для защищённых запросов возьмите `accessToken` из ответа на вход и передайте его в заголовке `Authorization: Bearer <accessToken>`. Уведомления в реальном времени доступны через SignalR по пути `/hubs/notifications`.

## Локальный запуск через Minikube

Установите PowerShell 7.1 или новее, Docker Desktop, Minikube и kubectl. Запустите Docker Desktop в режиме Linux-контейнеров. Для кластера понадобятся 2 ядра и 4 ГБ памяти. Сервисы и веб-интерфейс собираются в Docker.

Выполняйте команды в PowerShell из корня репозитория, где находится `IntraNova.sln`.

### 1. Запустите кластер и настройте секреты

```powershell
.\scripts\Start-Minikube.ps1 -MemoryMb 4096 -Cpus 2
.\scripts\New-LocalSecrets.ps1
.\scripts\Set-KubernetesSecrets.ps1
```

Скрипты запускают профиль `intranova`, создают файл `..\.intranova-secrets\local.env` и загружают пароли PostgreSQL, RabbitMQ и ключ JWT в пространство имён `intranova`. Сохраните этот файл для повторных запусков.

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

```powershell
.\scripts\Build-LocalImages.ps1
.\scripts\Deploy-Kubernetes.ps1
.\scripts\Test-Kubernetes.ps1
```

Дождитесь сообщения `Kubernetes infrastructure smoke checks passed.` Оно означает, что сервисы готовы, а PostgreSQL и RabbitMQ прошли проверку.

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
