# Инструкция по деплою IntraNova

Есть два способа развернуть приложение в Kubernetes (minikube):

| | Локальный деплой | Деплой через GitHub Actions |
| --- | --- | --- |
| Откуда образы | собираются из рабочей копии на вашем компьютере | из GitHub Container Registry, собраны CI после пуша в `main` |
| Что нужно | Docker Desktop, minikube, kubectl, PowerShell | self-hosted runner с minikube и секреты репозитория |
| Когда использовать | разработка, демонстрация, проверка незакоммиченных изменений | выкатка проверенной версии из `main` |

В обоих случаях приложение работает в minikube на одном компьютере и доступно с него через `kubectl port-forward`.

## Что разворачивается

| Пространство имён | Компоненты |
| --- | --- |
| `intranova` | `identity-service`, `support-service`, `worker-service`, `notification-service` (SignalR), `chat-service`, `knowledge-service`, `frontend` (nginx + API-шлюз), `postgres`, `rabbitmq` |
| `intranova-monitoring` (по флагу `-WithMonitoring`) | `prometheus`, `jaeger`, `elasticsearch`, `kibana`, `filebeat` |

## Локальный деплой

### 1. Подготовка

Установите [Docker Desktop](https://www.docker.com/products/docker-desktop/), [minikube](https://minikube.sigs.k8s.io/docs/start/) и kubectl. Запустите Docker Desktop в режиме Linux containers. Все команды выполняются в PowerShell из корня репозитория — папки с `IntraNova.sln`.

Ресурсы: приложению с мониторингом нужно около 6,5 ГБ памяти и 4–6 CPU. Docker Desktop должен выделять больше памяти, чем minikube (Settings → Resources или `.wslconfig`). Без мониторинга хватает 4 ГБ и 2 CPU.

### 2. Кластер

```powershell
.\scripts\Start-Minikube.ps1 -MemoryMb 6656 -Cpus 6
```

Размер существующего профиля не меняется. Чтобы дать кластеру больше ресурсов, удалите его (`minikube delete -p intranova`; данные кластера при этом удаляются) и выполните команду снова.

### 3. Секреты

Секреты хранятся вне репозитория, в `..\.intranova-secrets` (для этого компьютера — `C:\Users\Redmi\Documents\Codex\.intranova-secrets`).

```powershell
.\scripts\New-LocalSecrets.ps1
.\scripts\Set-KubernetesSecrets.ps1
```

`New-LocalSecrets.ps1` создаёт `local.env` со случайными паролями PostgreSQL, RabbitMQ и ключом JWT. Если файл уже есть, он не перезаписывается.

Первый оператор создаётся из отдельного секрета. Создайте `..\.intranova-secrets\operator.env` (пароль — не короче 12 символов; команда спросит его и не покажет на экране):

```powershell
$p = [Net.NetworkCredential]::new('', (Read-Host 'Пароль оператора (12+ символов)' -AsSecureString)).Password; Set-Content -Path '..\.intranova-secrets\operator.env' -Encoding ascii -Value @('BootstrapOperator__Username=operator', "BootstrapOperator__Password=$p"); Remove-Variable p
```

Загрузите его в кластер:

```powershell
kubectl --context intranova -n intranova create secret generic intranova-bootstrap-operator --from-env-file=..\.intranova-secrets\operator.env --dry-run=client -o yaml | kubectl --context intranova -n intranova apply --server-side -f -
```

### 4. Образы

```powershell
.\scripts\Build-LocalImages.ps1
```

Скрипт собирает образы шести сервисов и фронтенда и загружает их в minikube. Первая сборка занимает 10–15 минут.

### 5. Деплой

```powershell
.\scripts\Deploy-Kubernetes.ps1 -WithMonitoring
```

Без `-WithMonitoring` разворачивается только приложение. Скрипт ждёт готовности каждого компонента.

### 6. Проверка

```powershell
.\scripts\Test-Kubernetes.ps1
```

Скрипт проверяет, что все девять подов приложения готовы, тома подключены, у сервисов отвечают `/health/live` и `/health/ready`, фронтенд направляет `/api/tickets` в SupportService, а PostgreSQL и RabbitMQ работают. В конце должно быть:

```text
Kubernetes infrastructure smoke checks passed.
```

### 7. Открыть приложение

```powershell
kubectl --context intranova -n intranova port-forward service/frontend 8080:80
```

Откройте [http://localhost:8080](http://localhost:8080) и войдите как `operator` с паролем из `operator.env`. Команда держит перенаправление, пока открыт терминал.

### 8. Учётные записи

- **Сотрудник** регистрируется сам кнопкой «Регистрация» на странице входа.
- **Другие операторы** создаются первым оператором через API (пока работает `port-forward` из шага 7):

```powershell
$login = Invoke-RestMethod -Method Post -Uri http://localhost:8080/api/auth/login -ContentType 'application/json' -Body (@{ username = 'operator'; password = (Read-Host 'Пароль оператора') } | ConvertTo-Json)
Invoke-RestMethod -Method Post -Uri http://localhost:8080/api/users/operators -Headers @{ Authorization = "Bearer $($login.accessToken)" } -ContentType 'application/json' -Body (@{ username = 'engineer'; password = (Read-Host 'Пароль нового оператора') } | ConvertTo-Json)
```

Сессия хранится в каждой вкладке браузера отдельно, поэтому сотрудника и оператора можно держать открытыми одновременно в разных вкладках.

### 9. Мониторинг

Каждую команду запускайте в отдельном терминале:

```powershell
kubectl --context intranova -n intranova-monitoring port-forward service/prometheus 9090:9090
```

```powershell
kubectl --context intranova -n intranova-monitoring port-forward service/jaeger 16686:16686
```

```powershell
kubectl --context intranova -n intranova-monitoring port-forward service/kibana 5601:5601
```

- Prometheus — [http://localhost:9090](http://localhost:9090): метрики, на странице **Alerts** — алерты.
- Jaeger — [http://localhost:16686](http://localhost:16686): выберите сервис `SupportService` и нажмите **Find Traces**.
- Kibana — [http://localhost:5601](http://localhost:5601): первый запуск занимает около минуты. В **Discover** создайте Data View с шаблоном `intranova-logs-*` и полем времени `@timestamp`, затем отфильтруйте `app.service : *`.

Что означают метрики и поля логов, описано в [мониторинге](monitoring.md).

## Обновление после изменения кода

```powershell
.\scripts\Build-LocalImages.ps1
.\scripts\Deploy-Kubernetes.ps1 -WithMonitoring
.\scripts\Test-Kubernetes.ps1
```

Деплой перезапускает все приложения, поэтому новые образы с тем же тегом `dev` подхватываются. Данные PostgreSQL сохраняются.

## Остановка и повторный запуск

```powershell
minikube stop -p intranova
```

Данные сохраняются. Для повторного запуска снова включите Docker Desktop и выполните:

```powershell
.\scripts\Start-Minikube.ps1 -MemoryMb 6656 -Cpus 6
kubectl --context intranova -n intranova get pods
```

Дождитесь у всех подов `READY 1/1`, затем откройте приложение (шаг 7).

Полное удаление кластера вместе с данными:

```powershell
minikube delete -p intranova
```

## Деплой через GitHub Actions

Workflow [deploy-minikube.yml](../.github/workflows/deploy-minikube.yml) выкатывает версию из `main` на компьютер с minikube.

### Однократная настройка

1. На компьютере с minikube установите [self-hosted runner](https://docs.github.com/actions/hosting-your-own-runners) с метками `self-hosted`, `Windows`, `X64`, `intranova-minikube`, а также PowerShell 7, kubectl и minikube. Профиль `intranova` должен быть запущен (шаг 2).
2. В **Settings → Secrets and variables → Actions** репозитория добавьте секреты:

| Секрет | Значение |
| --- | --- |
| `POSTGRES_DB`, `POSTGRES_USER`, `POSTGRES_PASSWORD` | параметры базы данных |
| `RABBITMQ_USERNAME`, `RABBITMQ_PASSWORD` | учётная запись RabbitMQ |
| `JWT_SIGNING_KEY` | случайная строка не короче 32 символов |
| `GHCR_READ_USER`, `GHCR_READ_TOKEN` | пользователь GitHub и токен с правом `read:packages` для скачивания образов |

Учётные данные PostgreSQL и RabbitMQ задаются один раз при создании томов. Если в кластере уже есть данные, секреты должны совпадать с прежними значениями, иначе `Set-KubernetesSecrets.ps1` остановит деплой.

### Выкатка

1. Сделайте пуш или смержите PR в `main`. CI проверит код, прогонит тесты, соберёт образы и опубликует их в GHCR с тегом — полным SHA коммита.
2. Дождитесь успешного CI, скопируйте полный SHA коммита (40 символов).
3. Откройте **Actions → Deploy to local minikube → Run workflow**, вставьте SHA в поле `image_tag` и запустите.

Workflow проверит, что для этого коммита в `main` есть успешный CI, затем на runner'е применит секреты, выкатит образы из GHCR и запустит `Test-Kubernetes.ps1`. Мониторинг этим workflow не разворачивается: при необходимости выполните на runner'е `kubectl --context intranova apply -k k8s/monitoring`.

## Если что-то пошло не так

| Симптом | Причина и решение |
| --- | --- |
| `Start Docker Desktop with Linux containers, then retry.` | Docker Desktop не запущен или работает в режиме Windows containers |
| RabbitMQ или PostgreSQL перезапускаются, SupportService и NotificationService не готовы | не хватает CPU или памяти; пересоздайте кластер с большими ресурсами (шаг 2) |
| `Secret ... already has different credentials` | в `local.env` другие пароли, чем при создании томов; верните прежний файл или удалите кластер |
| `Required secret ... is missing` | не выполнен шаг 3 |
| `ErrImageNeverPull` или `ImagePullBackOff` у локального деплоя | не выполнен шаг 4 |
| Port-forward сообщает, что порт занят | выберите другой локальный порт, например `8081:80`, или закройте процесс, занимающий порт |
| В Kibana нет логов | подождите минуту после деплоя и проверьте Data View `intranova-logs-*`; Filebeat читает только пространство имён `intranova` |
| Нет оператора для входа | секрет `intranova-bootstrap-operator` не был создан до деплоя; создайте его (шаг 3) и выполните `kubectl --context intranova -n intranova rollout restart deployment/identity-service` |

Состояние подов и логи конкретного сервиса:

```powershell
kubectl --context intranova -n intranova get pods
kubectl --context intranova -n intranova logs deployment/support-service --tail=50
```
