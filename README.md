# IntraNova

Корпоративная платформа техподдержки: сотрудники создают обращения, операторы назначают исполнителей и решают заявки в установленные сроки. Требования — в [паспорте проекта](passport.md).

## Состав

| Компонент | Назначение |
| --- | --- |
| `src/IdentityService` | Регистрация, вход (JWT), роли `Employee` и `Operator`, справочник операторов |
| `src/SupportService` | Заявки: приоритеты и сроки, назначение, статусы, история, комментарии, outbox и контроль просрочки |
| `src/NotificationService` | Обработка событий из RabbitMQ и уведомления пользователей |
| `src/ChatService`, `src/KnowledgeService` | Заготовки для следующих релизов |
| `src/Shared` | Общие настройки: JSON-логи, OpenTelemetry, Prometheus, обработка ошибок, health checks |
| `src/Auth`, `src/Messaging` | JWT-аутентификация и контракты событий / MassTransit |
| `front` | React + MUI; в Kubernetes — nginx, который также служит API-шлюзом |
| `k8s` | Манифесты приложения (`base`, `overlays`) и мониторинга (`monitoring`) |

Стек: .NET 8, ASP.NET Core, PostgreSQL, RabbitMQ + MassTransit, Serilog, Prometheus, OpenTelemetry + Jaeger, ELK, Docker, Kubernetes (minikube), GitHub Actions.

## Документация

- [Спринт 3: функциональность, API, события, тесты](docs/sprint-3.md)
- [Развёртывание в minikube](docs/kubernetes.md)
- [Мониторинг](docs/monitoring.md)
- [RabbitMQ и интеграционные тесты](docs/rabbitmq.md)
- [Локальный запуск и демонстрация спринта 2](docs/sprint-2.md)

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

Приложение откроется на [http://localhost:8080](http://localhost:8080). Как создать первого оператора, описано в [инструкции по minikube](docs/kubernetes.md#доступ-к-api-с-компьютера).
