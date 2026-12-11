# Лабораторная работа №4. Реализация микросервисов «Ипподром»

Реализация микросервисной системы, спроектированной в лабораторной работе №3.
Система принимает ставки на заезды, ведёт пул тотализатора, рассчитывает коэффициенты,
проводит выплаты через внешний платёжный шлюз и отправляет уведомления.

Основной акцент лабораторной — **корректная реализация синхронных и асинхронных
взаимодействий по контрактам OpenAPI**, идемпотентность, единая модель ошибок и
сценарий с компенсацией.

[![CI/CD](https://github.com/WissAuT/Laba4_Microservice/actions/workflows/ci-cd.yml/badge.svg)](https://github.com/WissAuT/Laba4_Microservice/actions/workflows/ci-cd.yml)

CI/CD для лабораторной №5 описан в разделе [13. CI/CD](#13-cicd) и в
[`docs/cicd.md`](docs/cicd.md).

---

## 1. Состав решения

| Компонент | Проект | Порт (локально) | Назначение |
|---|---|---|---|
| API Gateway | `gateway/Gateway` | 8080 | Единственная точка входа для клиентов, YARP + JWT |
| Auth Service | `services/AuthService` | 5100 | Аутентификация, JWT, refresh-токены |
| Race Service | `services/RaceService` | 5101 | Заезды, лошади, фиксация победителя |
| Betting Service | `services/BettingService` | 5102 | Приём/отмена ставок, сага холдирования |
| Totalizator Service | `services/TotalizatorService` | 5103 | Пул, коэффициенты, расчёт ставок |
| Payout Service | `services/PayoutService` | 5104 | Кошельки, холды, выплаты, транзакции |
| Notification Service | `services/NotificationService` | 5105 | Журнал и «доставка» уведомлений |
| Payment Gateway Mock | `mocks/PaymentGatewayMock` | 5106 | Внешний платёжный шлюз (мок) |
| Shared | `services/Shared` | — | События, RabbitMQ, JWT, ошибки, общие DTO |

Инфраструктура в Docker Compose:

| Компонент | Порт | Назначение |
|---|---|---|
| PostgreSQL 16 | 5432 | 6 отдельных баз данных |
| RabbitMQ 3 + Management | 5672 / 15672 | Брокер событий |
| Gateway | 8080 | Публичный вход |

### База данных на каждый сервис

| Сервис | База данных |
|---|---|
| Auth Service | `auth_db` |
| Race Service | `race_db` |
| Betting Service | `betting_db` |
| Totalizator Service | `tot_db` |
| Payout Service | `payout_db` |
| Notification Service | `notif_db` |

Базы создаются скриптом `db/init/01-create-databases.sql` при первом старте контейнера
PostgreSQL. Сервисы используют `EnsureCreated()` и собственные сидеры (миграции в
лабораторной не используются).

---

## 2. Архитектура

Диаграммы из лабораторной №3 лежат в `docs/`:

- `docs/architect.png` — компонентная схема (5 бизнес-БД, auth-service, шлюз, RabbitMQ);
- `docs/diagram_succes.png` — успешный сценарий;
- `docs/diagram_fail.png` — сценарий сбоя и компенсации;
- `docs/*.mmd`, `docs/architect.drawio` — исходники диаграмм.

Клиенты обращаются **только** к API Gateway (`http://localhost:8080`). Gateway
маршрутизирует `/api/v1/*` в нужный сервис и проверяет JWT. Внутренние эндпоинты
`/internal/v1/*` наружу не публикуются и защищены заголовком `X-Internal-Api-Key`.

---

## 3. Взаимодействия между сервисами

### 3.1. Синхронные вызовы (3 внутренних + 1 внешний)

| № | Откуда | Куда | Метод и путь | Зачем |
|---|---|---|---|---|
| 1 | Betting Service | Race Service | `GET /internal/v1/races/{id}` | Проверить статус заезда, наличие лошади |
| 2 | Betting Service | Payout Service | `POST /internal/v1/wallets/hold`, `POST /internal/v1/wallets/release` | Холдирование суммы ставки и компенсация |
| 3 | Totalizator Service | Race Service | `GET /internal/v1/races/{id}` | Получить участников и имена лошадей при расчёте |
| 4 | Payout Service | Payment Gateway | `POST /payments` | Внешний платёжный шлюз (мок) |

Вызовы 1–3 защищены общим внутренним ключом `X-Internal-Api-Key`
(значение по умолчанию `dev-internal-key-change-me`).

### 3.2. Асинхронные события (RabbitMQ, topic exchanges)

| Событие | Exchange / routing key | Публикует | Потребляет | Смысл |
|---|---|---|---|---|
| `bet.placed` | `bet.events` / `bet.placed` | Betting | Totalizator, Notification | Ставка принята: пересчёт пула и уведомление |
| `bet.cancelled` | `bet.events` / `bet.cancelled` | Betting | Totalizator, Payout | Отмена ставки: убрать из пула и снять холд |
| `race.created` | `race.events` / `race.created` | Race | — (каталог событий) | Заезд создан |
| `race.finished` | `race.events` / `race.finished` | Race | Totalizator | Заезд завершён: запуск расчёта |
| `pool.recalculated` | `bet.events` / `pool.recalculated` | Totalizator | — (каталог событий) | Пул и коэффициенты пересчитаны |
| `bet.calculated` | `bet.events` / `bet.calculated` | Totalizator | Betting, Payout | Итог ставки: статус WON/LOST и выплата/списание |
| `payout.processed` | `payout.events` / `payout.processed` | Payout | Notification | Выигрыш зачислен |

Конверт события (`Shared.Events.EventEnvelope<T>`) содержит `eventId`, `eventType`,
`schemaVersion`, `occurredAt`, `correlationId` и `payload`. Очереди durable,
сообщения persistent, публикация с publisher confirms. Потребители идемпотентны:
обработанные `eventId` (или идемпотентные ключи операций) сохраняются в БД сервиса.

---

## 4. Что реально, а что замокано

| Взаимодействие | Статус | Комментарий |
|---|---|---|
| HTTP между сервисами | **Реально** | Обычные HTTP-вызовы по внутренним эндпоинтам |
| RabbitMQ | **Реально** | `RabbitMQ.Client`, topic exchanges, durable queues |
| PostgreSQL | **Реально** | 6 отдельных БД, EF Core + Npgsql |
| JWT-аутентификация | **Реально** | Подпись/валидация, роли PLAYER/JUDGE |
| API Gateway | **Реально** | YARP, маршруты и авторизация |
| Внешний платёжный шлюз | **Мок** | `mocks/PaymentGatewayMock`, отдельный сервис |
| Доставка push/email/SMS | **Мок** | Notification Service только меняет статус `QUEUED → SENT` |
| Публикация событий | Упрощена | Без transactional outbox: при сбое публикации событие теряется, ошибка логируется |

Платёжный мок отклоняет операцию, если сумма оканчивается на `.99`
(например, `100.99`) **или** передан заголовок `X-Simulate-Payment-Failure: true`.
Во втором случае заголовок нужно передавать напрямую в мок, Payout Service его не пробрасывает.

---

## 5. Контракты OpenAPI

Валидированные спецификации из лабораторной №3 находятся в `api/`:

- `api/auth-service.yaml`
- `api/race-service.yaml`
- `api/betting-service.yaml`
- `api/totalizator-service.yaml`
- `api/payout-service.yaml`
- `api/notification-service.yaml`

Реализация следует этим контрактам: те же пути, коды ответов, поля и модель ошибок.
Внутренние эндпоинты (`/internal/v1/*`) в публичные спецификации не входят.

---

## 6. Единая обработка ошибок (Problem Details)

Все сервисы возвращают ошибки в формате RFC 7807 (`application/problem+json`)
с расширениями `code` и `traceId`:

```json
{
  "type": "https://api.hipodrom.local/problems/insufficient-funds",
  "title": "Недостаточно средств",
  "status": 402,
  "detail": "Доступно 50.00, требуется 100.00.",
  "instance": "/internal/v1/wallets/hold",
  "code": "INSUFFICIENT_FUNDS",
  "traceId": "00-..."
}
```

Реализация: `Shared.Errors.ExceptionHandlingMiddleware` + `Shared.Errors.DomainException`.
Бизнес-ошибки бросаются как `DomainException(status, code, message)`.

---

## 7. Идемпотентность

Заголовок `Idempotency-Key` обязателен для операций, которые могут быть повторены:

| Сервис | Эндпоинт | Хранение ключа |
|---|---|---|
| Betting | `POST /api/v1/bets` | `bets.idempotency_key` (уникальный индекс) |
| Betting | `POST /api/v1/bets/{id}/cancel` | проверяется наличие заголовка |
| Race | `POST /api/v1/races` | `races.idempotency_key` |
| Payout | `POST /api/v1/wallets/topup` | `idempotency_records` |
| Payout | `POST /internal/v1/wallets/hold` / `release` / `payout` | `idempotency_records` |
| Totalizator | `POST /internal/v1/results` | проверяется наличие заголовка |
| Notification | `POST /internal/v1/notifications/send` | `notifications.idempotency_key` |

Повторный запрос с тем же ключом возвращает ранее сохранённый результат и не
создаёт повторную финансовую операцию.

---

## 8. Запуск

### 8.1. Docker Compose (рекомендуется)

Требования: Docker 24+ с плагином Compose.

```bash
docker compose up --build
```

После старта:

- API Gateway: <http://localhost:8080>
- RabbitMQ Management: <http://localhost:15672> (`laba4` / `laba4`)
- PostgreSQL: `localhost:5432` (`laba4` / `laba4`)

Проверка:

```bash
curl http://localhost:8080/health
curl http://localhost:8080/api/v1/auth/login \
  -H "Content-Type: application/json" \
  -d '{"username":"player01","password":"Password123!"}'
```

Остановка и очистка данных:

```bash
docker compose down
docker compose down -v   # вместе с томом PostgreSQL
```

### 8.2. Локальный запуск без Docker

Нужны локальные PostgreSQL (порт 5432) и RabbitMQ (порт 5672, пользователь `guest`/`guest`).
Создайте роль `laba4` с паролем `laba4` (или измените строки подключения в
`appsettings.json`) и базы из `db/init/01-create-databases.sql`.

Каждый сервис запускается отдельным терминалом:

```powershell
dotnet run --project services/AuthService          # http://localhost:5100
dotnet run --project services/RaceService          # http://localhost:5101
dotnet run --project services/BettingService       # http://localhost:5102
dotnet run --project services/TotalizatorService   # http://localhost:5103
dotnet run --project services/PayoutService        # http://localhost:5104
dotnet run --project services/NotificationService  # http://localhost:5105
dotnet run --project mocks/PaymentGatewayMock      # http://localhost:5106
dotnet run --project gateway/Gateway               # http://localhost:8080
```

Порты зафиксированы в `Properties/launchSettings.json`. Строки подключения по умолчанию
указывают на `localhost:5432`, RabbitMQ — на `localhost:5672`, адреса сервисов —
на порты выше.

---

## 9. Тестовые данные

Сидеры создают при первом запуске:

| Пользователь | Пароль | Роль | UserId |
|---|---|---|---|
| `player01` | `Password123!` | PLAYER | `11111111-1111-1111-1111-111111111111` |
| `judge01` | `Password123!` | JUDGE | `22222222-2222-2222-2222-222222222222` |

Обоим создаётся кошелёк с балансом **10 000 ₽**.

Заезды:

| Id | Название | Статус | Лошади |
|---|---|---|---|
| 101 | Приз Большого Всесоюзного дерби | `BETTING_OPEN` | 7 «Молния», 12 «Ветер», 15 «Буря» |
| 102 | Кубок ипподрома | `SCHEDULED` | 21 «Комета», 22 «Орёл» |

---

## 10. Демонстрационные сценарии

Подробные шаги с командами и ожидаемыми ответами: [`docs/demo-scenarios.md`](docs/demo-scenarios.md).

Кратко:

1. **Happy path** — вход, ставки двух пользователей, завершение заезда судьёй,
   расчёт пула, выплата победителю, уведомления.
2. **Компенсация** — ставка с `X-Simulate-Failure: after-hold`: холд создаётся и
   снимается компенсирующим вызовом, ставка не сохраняется, клиент получает `500 SIMULATED_FAILURE`.
3. **Отказ платёжного шлюза** — пополнение на сумму `100.99` → `402 PAYMENT_DECLINED`,
   баланс не меняется.
4. **Идемпотентность** — повтор ставки с тем же `Idempotency-Key` возвращает ту же ставку
   без повторного холдирования.

Готовая коллекция Postman: [`postman/Laba4.postman_collection.json`](postman/Laba4.postman_collection.json).

---

## 11. Тесты

```bash
dotnet test
```

| Проект | Что проверяет |
|---|---|
| `tests/BettingService.Tests` | Юнит-тесты `BetService`: успешная ставка, `402` при нехватке средств, компенсация при ошибке сохранения, имитация сбоя после холда, идемпотентность |
| `tests/RaceService.Tests` | Интеграционные тесты API: внутренний ключ, `401` без токена, список заездов, идемпотентное создание, `403` для PLAYER |
| `tests/AuthService.Tests` | Юнит-тесты `PasswordHasher`: проверка пароля, отказ при неверном пароле, случайная соль |

Итого 14 тестов, все проходят.

---

## 12. Структура репозитория

```
Laba4_Microservice/
├── .github/workflows/        # CI/CD pipeline (GitHub Actions)
├── api/                      # OpenAPI-контракты (из ЛР3)
├── db/init/                  # SQL-создание баз данных
├── docs/                     # диаграммы, demo-scenarios.md, cicd.md
├── gateway/Gateway/          # YARP API Gateway
├── mocks/PaymentGatewayMock/ # мок внешнего платёжного шлюза
├── postman/                  # коллекция запросов
├── services/
│   ├── Shared/               # события, RabbitMQ, JWT, ошибки
│   ├── AuthService/
│   ├── RaceService/
│   ├── BettingService/
│   ├── TotalizatorService/
│   ├── PayoutService/
│   └── NotificationService/
├── tests/
│   ├── AuthService.Tests/
│   ├── BettingService.Tests/
│   └── RaceService.Tests/
├── docker-compose.yml
└── Laba4.sln
```

---

## 13. CI/CD

Пайплайн: [`.github/workflows/ci-cd.yml`](.github/workflows/ci-cd.yml).
Рабочий workflow: <https://github.com/WissAuT/Laba4_Microservice/actions/workflows/ci-cd.yml>.
Подробное описание, схема, скриншоты и порядок демонстрации:
[`docs/cicd.md`](docs/cicd.md).

- Успешный прогон: <https://github.com/WissAuT/Laba4_Microservice/actions/runs/48796489303>
- Повторный успешный прогон: <https://github.com/WissAuT/Laba4_Microservice/actions/runs/48803106335>
- Неуспешный PR-прогон: <https://github.com/WissAuT/Laba4_Microservice/actions/runs/48802048013>
- PR с намеренно сломанным тестом (закрыт): <https://github.com/WissAuT/Laba4_Microservice/pull/1>

Pipeline запускается на `pull_request` в `main`, на `push` в `main`, на теги `v*`
и вручную через `workflow_dispatch`.

| Этап | Что делает |
|---|---|
| `build-test` | `dotnet restore` → `dotnet build` → 14 тестов → TRX/coverage в artifacts |
| `docker` | matrix из 8 сервисов: Auth, Race, Betting, Totalizator, Payout, Notification, Gateway, Payment Mock |
| `publish` | на `main`/тегах пушит образы в GHCR с тегами `sha-*`, `latest` и версией |

Образы публикуются в GitHub Container Registry:

```text
ghcr.io/<owner>/laba4-auth
ghcr.io/<owner>/laba4-race
ghcr.io/<owner>/laba4-betting
ghcr.io/<owner>/laba4-totalizator
ghcr.io/<owner>/laba4-payout
ghcr.io/<owner>/laba4-notification
ghcr.io/<owner>/laba4-gateway
ghcr.io/<owner>/laba4-payment-mock
```

Секреты реестра в репозитории не хранятся: используется `GITHUB_TOKEN` с правами
`packages: write`. На pull request образы собираются, но не публикуются.

Проверка работы:

1. Открыть вкладку **Actions → CI/CD**.
2. Убедиться, что `Build and test` и все 8 job `Docker / <service>` зелёные.
3. Открыть **Packages** и проверить опубликованные образы.
4. Скачать артефакт `test-results`.

Локальный эквивалент проверки:

```bash
dotnet restore Laba4.sln
dotnet build Laba4.sln -c Release --no-restore
dotnet test Laba4.sln -c Release --no-build
docker build -f services/AuthService/Dockerfile -t laba4-auth:local .
```

Для демонстрации неуспешного прогона создаётся отдельная ветка с намеренно
сломанным тестом и PR в `main`: pipeline должен остановиться на `build-test` и не
запускать публикацию образов.

---

## 14. Ограничения реализации

- `EnsureCreated()` вместо миграций EF Core — упрощение для лабораторной.
- Нет transactional outbox: публикация события выполняется после сохранения в БД;
  при падении брокера событие теряется (ошибка логируется).
- Потребители используют at-most-once семантику RabbitMQ с ручным `ack/nack`;
  повторная доставка возможна, идемпотентность обеспечивается таблицами обработанных событий.
- Внешний платёжный шлюз и каналы уведомлений — моки.
- Секреты (`Jwt:Key`, `InternalApi:Key`, пароли БД) заданы в конфигурации для локального
  запуска и не предназначены для production.
