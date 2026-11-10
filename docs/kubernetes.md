# Локальный запуск IntraNova в minikube

## Перед запуском

На компьютере должны быть установлены Docker Desktop, minikube и kubectl.

Запустите Docker Desktop в режиме Linux containers и дождитесь готовности движка. Откройте PowerShell 5.1 или 7 в корне репозитория — папке с файлом `IntraNova.sln`.

Команды ниже используют профиль и контекст `intranova`.

## Первый запуск

Выполняйте команды по очереди. Переходите к следующей после успешного завершения предыдущей.

Запустите кластер:

```powershell
.\scripts\Start-Minikube.ps1
```

Создайте локальный файл секретов и загрузите их в Kubernetes:

```powershell
.\scripts\New-LocalSecrets.ps1
.\scripts\Set-KubernetesSecrets.ps1
```

Файл создаётся в `../.intranova-secrets/local.env` вне репозитория. Если он уже существует, сохраняются прежние значения. Для существующего окружения используется исходный файл секретов.

Соберите образы пяти приложений и загрузите их в minikube:

```powershell
.\scripts\Build-LocalImages.ps1
```

Разверните приложения, PostgreSQL и RabbitMQ:

```powershell
.\scripts\Deploy-Kubernetes.ps1
```

Проверьте результат:

```powershell
.\scripts\Test-Kubernetes.ps1
```

Успешное завершение проверки обозначается сообщением:

```text
Kubernetes infrastructure smoke checks passed.
```

## Повторный запуск

Если приложения уже были развёрнуты, а кластер затем только остановлен, снова запустите Docker Desktop, затем выполните:

```powershell
.\scripts\Start-Minikube.ps1
kubectl --context intranova -n intranova get pods
```

Дождитесь, чтобы у всех семи Pod появились `READY 1/1` и `STATUS Running`.

Ранее развёрнутые приложения запускаются в существующем кластере. При обычном повторном запуске секреты и образы используются повторно; сборка и деплой нужны после изменений приложения.

После удаления профиля minikube применяется раздел «Первый запуск».

## Проверка по необходимости

Для быстрого просмотра состояния:

```powershell
kubectl --context intranova -n intranova get pods
```

Для дополнительной проверки инфраструктуры:

```powershell
.\scripts\Test-Kubernetes.ps1
```

Скрипт проверяет готовность семи Pod, два постоянных хранилища, health endpoints пяти приложений, подключение к PostgreSQL с паролем и состояние RabbitMQ. Он рассчитан на текущую конфигурацию с одной репликой каждого компонента и проверяет инфраструктуру, а не бизнес-сценарии.

Временные перенаправления портов для проверки скрипт создаёт и закрывает самостоятельно.

Если порты 18081–18085 заняты, можно выбрать другой начальный порт:

```powershell
.\scripts\Test-Kubernetes.ps1 -BasePort 19081
```

## Доступ к API с компьютера

Этот шаг нужен для обращения к API из браузера или HTTP-клиента.

В отдельном терминале выполните:

```powershell
kubectl --context intranova -n intranova port-forward service/identity-service 8081:80
```

Оставьте терминал открытым. Доступны адреса:

- [Проверка работы приложения](http://localhost:8081/health/live).
- `POST /api/auth/register`, `POST /api/auth/login` и `GET /api/users/me`. Для запроса `GET /api/users/me` передайте JWT в заголовке `Authorization: Bearer <token>`.

Для доступа к другому приложению замените имя Service и локальный порт:

| Service | Локальный порт | Порт в кластере |
| --- | --- | --- |
| `identity-service` | 8081 | 80 |
| `support-service` | 8082 | 80 |
| `notification-service` | 8083 | 80 |
| `chat-service` | 8084 | 80 |
| `knowledge-service` | 8085 | 80 |

Для каждого нужного приложения используется отдельный процесс `port-forward`. Нажатие `Ctrl+C` завершает перенаправление; сервисы в кластере продолжают работать.

Чтобы создать первого оператора в minikube, сохраните файл `operator.env` рядом с `local.env` вне репозитория. Укажите в нём `BootstrapOperator__Username` и `BootstrapOperator__Password` в формате `ключ=значение`. Затем примените секрет и перезапустите IdentityService:

```powershell
kubectl --context intranova -n intranova create secret generic intranova-bootstrap-operator `
  --from-env-file=..\.intranova-secrets\operator.env --dry-run=client -o yaml |
  kubectl --context intranova -n intranova apply --server-side -f -
kubectl --context intranova -n intranova rollout restart deployment/identity-service
kubectl --context intranova -n intranova rollout status deployment/identity-service
```

После создания оператор хранится в PostgreSQL. Swagger доступен при [локальном запуске в режиме Development](sprint-2.md), а через `port-forward` к кластеру используйте HTTP-клиент.

Для панели RabbitMQ:

```powershell
kubectl --context intranova -n intranova port-forward service/rabbitmq 15672:15672
```

Панель доступна по адресу [http://localhost:15672](http://localhost:15672). Логин и пароль находятся в исходном локальном файле секретов.

## Обновление после изменения кода

При работающем кластере выполните:

```powershell
.\scripts\Build-LocalImages.ps1
.\scripts\Deploy-Kubernetes.ps1
.\scripts\Test-Kubernetes.ps1
```

## Остановка

```powershell
minikube stop -p intranova
```

Команда останавливает существующий кластер с сохранением данных. Для следующего запуска используется раздел «Повторный запуск».
