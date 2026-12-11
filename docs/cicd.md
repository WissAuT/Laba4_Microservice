# CI/CD для микросервисной системы «Ипподром»

Документ описывает пайплайн лабораторной работы №5. Пайплайн продолжает
репозиторий лабораторной №4 и не меняет бизнес-логику сервисов.

## 1. Выбор платформы

Выбраны **GitHub Actions** и **GitHub Container Registry (GHCR)**.

Причины:

- код лабораторной уже ведётся в GitHub;
- GitHub Actions не требует отдельного сервера, агента и установки Jenkins/TeamCity;
- GHCR встроен в GitHub: для публикации образов достаточно `GITHUB_TOKEN`,
  отдельный Docker Hub-аккаунт и PAT не нужны;
- pull request автоматически становится проверкой: сборка, тесты и Docker-образы
  запускаются до merge;
- matrix позволяет собрать 8 образов без копирования одного и того же workflow;
- встроенный кэш NuGet и Docker BuildKit (GitHub Actions cache) ускоряет повторные
  запуски.

## 2. Что собирается

| Сервис | Dockerfile | Образ в GHCR |
|---|---|---|
| Auth Service | `services/AuthService/Dockerfile` | `laba4-auth` |
| Race Service | `services/RaceService/Dockerfile` | `laba4-race` |
| Betting Service | `services/BettingService/Dockerfile` | `laba4-betting` |
| Totalizator Service | `services/TotalizatorService/Dockerfile` | `laba4-totalizator` |
| Payout Service | `services/PayoutService/Dockerfile` | `laba4-payout` |
| Notification Service | `services/NotificationService/Dockerfile` | `laba4-notification` |
| API Gateway | `gateway/Gateway/Dockerfile` | `laba4-gateway` |
| Payment Gateway Mock | `mocks/PaymentGatewayMock/Dockerfile` | `laba4-payment-mock` |

Итого пайплайн покрывает 8 сервисов — больше минимальных трёх по заданию.

## 3. Схема пайплайна

```mermaid
flowchart LR
    A[push / pull request] --> B[build-test]
    B --> C{Docker matrix<br/>8 сервисов}
    C --> D[PR: только сборка]
    C --> E[main / tag:<br/>push в GHCR]
    E --> F[sha-тег]
    E --> G[latest на main]
    E --> H[опционально:<br/>deploy staging]
```

Пайплайн состоит из двух обязательных job:

1. **`build-test`** — restore, build, 11 тестов, выгрузка TRX и coverage.
2. **`docker`** — matrix из 8 независимых сборок Docker-образов.

На `pull_request` образы собираются, но **не публикуются**. Публикация выполняется
только для `main` и тегов `v*`.

## 4. Триггеры

| Событие | Что происходит |
|---|---|
| `pull_request` в `main` | Полная проверка: build + tests + Docker build без push |
| `push` в `main` | Проверка + публикация 8 образов в GHCR |
| `push` тега `v*` | Проверка + публикация версионированных образов |
| `workflow_dispatch` | Ручной запуск из вкладки Actions |

Ветку в триггере нужно держать в соответствии с default branch репозитория.
Если основная ветка называется `master`, замените `main` в `ci-cd.yml`.

## 5. Что делает `build-test`

```text
actions/checkout
  → actions/setup-dotnet 9.0.x
  → кэш ~/.nuget/packages
  → dotnet restore Laba4.sln
  → dotnet build Laba4.sln -c Release --no-restore
  → dotnet test Laba4.sln -c Release --no-build
  → upload-artifact: **/TestResults/**
```

Тесты не требуют PostgreSQL и RabbitMQ: в тестовых проектах используются
in-memory база и in-memory event bus. Поэтому job не зависит от инфраструктуры
Docker Compose.

Артефакт `test-results` содержит TRX-файлы и coverage. Его можно скачать со
страницы запуска workflow.

## 6. Что делает `docker`

Для каждого сервиса из matrix:

```text
actions/checkout
  → docker/setup-buildx-action
  → docker/login-action (только main / tag)
  → docker/metadata-action
  → docker/build-push-action
```

Особенности:

- `fail-fast: false` — падение одного образа не скрывает результаты остальных;
- `cache-from/cache-to: type=gha` — кэш слоёв Docker в GitHub Actions;
- имя owner приводится к lower-case, потому что GHCR не принимает верхний регистр;
- на PR `push: false`, поэтому fork PR не может опубликовать образ.

## 7. Теги образов

Для каждого сервиса публикуются:

| Тег | Когда | Зачем |
|---|---|---|
| `sha-<short>` | main и tags | Неизменяемая версия для отката и трассировки |
| `main` | main | Удобно для staging |
| `vX.Y.Z` | tag `v*` | Релизная версия |
| `latest` | main | Последняя сборка основной ветки |

Пример:

```text
ghcr.io/<owner>/laba4-auth:sha-abc1234
ghcr.io/<owner>/laba4-auth:latest
```

`latest` не обновляется на PR и на тегах — это защита от случайной публикации
непроверенной версии.

## 8. Секреты и права

В workflow не хранятся пароли и токены. Используется автоматический
`secrets.GITHUB_TOKEN`:

```yaml
permissions:
  contents: read
  packages: write
```

Для GHCR этого достаточно. Если публикация запрещена, нужно проверить:
**Settings → Actions → General → Workflow permissions** и разрешить
`Read and write permissions`.

Если позже появится staging-стенд, его параметры (`STAGING_HOST`, `STAGING_USER`,
`STAGING_SSH_KEY`) нужно хранить в **GitHub Environment → Secrets**, а не в
репозитории.

## 9. Как проверить работу

### 9.1. После push в GitHub

1. Открыть **Actions → CI/CD**.
2. Убедиться, что `Build and test` зелёный.
3. Убедиться, что все 8 job `Docker / <service>` зелёные.
4. Открыть **Packages** репозитория и проверить 8 образов.
5. Скачать артефакт `test-results`.

### 9.2. Локальная проверка без GitHub

Эквивалент job `build-test`:

```bash
dotnet restore Laba4.sln
dotnet build Laba4.sln -c Release --no-restore
dotnet test Laba4.sln -c Release --no-build
```

Проверка одного Docker-образа:

```bash
docker build -f services/AuthService/Dockerfile -t laba4-auth:local .
```

Полный стек:

```bash
docker compose up --build
curl http://localhost:8080/health
```

### 9.3. Проверка неуспешного сценария

Для демонстрации Lab5 нужен красный прогон. Порядок:

1. Создать ветку `demo/ci-failure`.
2. В одном тесте намеренно сломать assert.
3. Сделать commit и открыть PR в `main`.
4. Показать, что `Build and test` падает, а job `docker` не запускается.
5. Не мержить PR; ветку удалить после скриншота.

Это честный пример того, как pipeline блокирует merge при падении теста.

## 10. CD-этап и деплой

Публикация версионированных образов в GHCR — это CD-этап: артефакт готов к
развёртыванию и доступен по неизменяемому `sha`-тегу.

Реальный deploy в staging **не включён по умолчанию**, потому что для него нужен
постоянный стенд. GitHub-hosted runner одноразовый, поэтому поднимать на нём
весь Docker Compose с PostgreSQL и RabbitMQ как «деплой» бессмысленно.

Если появится VM или self-hosted runner, добавляется отдельный job:

```yaml
deploy-staging:
  if: github.ref == 'refs/heads/main' && vars.STAGING_ENABLED == 'true'
  needs: docker
  runs-on: self-hosted
  environment: staging
  steps:
    - run: docker compose -f docker-compose.staging.yml pull
    - run: docker compose -f docker-compose.staging.yml up -d --remove-orphans
    - run: curl -fsS http://localhost:8080/health
```

Для staging нужен override-compose с `image:` вместо `build:` и
`pull_policy: always`. Это отдельная задача, не обязательная для минимальных
требований Lab5.

## 11. Скриншоты для отчёта

После первого запуска в этот раздел нужно добавить:

| Скриншот | Что должно быть видно |
|---|---|
| `docs/images/ci-green.png` | Зелёный workflow: build-test + 8 Docker jobs |
| `docs/images/ci-tests.png` | Результат 11 тестов / артефакт test-results |
| `docs/images/ci-packages.png` | 8 образов в Packages |
| `docs/images/ci-red.png` | Красный PR-прогон с упавшим тестом |

Пока скриншоты не добавлены, в README используется badge и ссылка на Actions.

## 12. Ограничения

- Dockerfile’ы используют `COPY . .` перед `dotnet publish`, поэтому кэш слоёв
  менее эффективен, чем мог бы быть. Это не влияет на корректность пайплайна.
- В репозитории 11 тестов; отдельные тестовые проекты есть у Betting и Race.
  Если требуется тесты для третьего сервиса, нужно добавить, например,
  `tests/PayoutService.Tests`.
- Пароли PostgreSQL/RabbitMQ в `docker-compose.yml` — локальные dev-значения,
  не production-секреты.
- Пайплайн публикует образы, но не выполняет автоматический деплой без
  отдельного стенда.
