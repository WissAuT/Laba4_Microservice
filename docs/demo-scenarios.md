# Демонстрационные сценарии

Все примеры ниже используют API Gateway `http://localhost:8080`.
Команды приведены для PowerShell (Windows), но те же запросы можно выполнить в Postman
или `curl`. Коллекция Postman: `postman/Laba4.postman_collection.json`.

## Подготовка

Запустите стек и дождитесь готовности:

```powershell
docker compose up --build -d
docker compose ps
```

Проверка gateway:

```powershell
Invoke-RestMethod http://localhost:8080/health
```

Вход и получение токенов:

```powershell
$BASE = "http://localhost:8080"

$playerLogin = Invoke-RestMethod -Method Post -Uri "$BASE/api/v1/auth/login" `
  -ContentType "application/json" `
  -Body '{"username":"player01","password":"Password123!"}'
$playerToken = $playerLogin.accessToken

$judgeLogin = Invoke-RestMethod -Method Post -Uri "$BASE/api/v1/auth/login" `
  -ContentType "application/json" `
  -Body '{"username":"judge01","password":"Password123!"}'
$judgeToken = $judgeLogin.accessToken

$playerHeaders = @{ Authorization = "Bearer $playerToken" }
$judgeHeaders  = @{ Authorization = "Bearer $judgeToken" }
```

> Для чистого прогона сценариев сбросьте данные:
> `docker compose down -v; docker compose up --build -d`.
> Заезд `101` создаётся в статусе `BETTING_OPEN`; после завершения заезда ставки
> на него больше не принимаются, поэтому сценарии со ставками выполняйте до финала.

---

## Сценарий 1. Happy path: ставки → финал → расчёт → выплата → уведомления

Участники: `player01` (PLAYER), `judge01` (JUDGE).
Начальный баланс каждого — 10 000 ₽.

### 1.1. Проверить заезды и пул

```powershell
Invoke-RestMethod -Uri "$BASE/api/v1/races" -Headers $playerHeaders |
  ConvertTo-Json -Depth 5

Invoke-RestMethod -Uri "$BASE/api/v1/pools/101" -Headers $playerHeaders |
  ConvertTo-Json -Depth 5
```

Ожидается заезд `101` со статусом `BETTING_OPEN` и тремя лошадьми:
`7 «Молния»`, `12 «Ветер»`, `15 «Буря»`. Пул пуст: `totalPool = 0`, `status = OPEN`.

### 1.2. Игрок ставит 200 ₽ на лошадь 7

```powershell
$betBody = @{ raceId = 101; horseId = 7; amount = 200 } | ConvertTo-Json

$playerBet = Invoke-RestMethod -Method Post -Uri "$BASE/api/v1/bets" `
  -Headers @{ Authorization = "Bearer $playerToken"; "Idempotency-Key" = "demo-player-1" } `
  -ContentType "application/json" -Body $betBody

$playerBet | ConvertTo-Json -Depth 5
```

Ожидается `201 Created`, `status = ACCEPTED`, сумма `200`.

Кошелёк после холдирования (баланс не списан, но сумма зарезервирована):

```powershell
Invoke-RestMethod -Uri "$BASE/api/v1/wallets/me" -Headers $playerHeaders |
  ConvertTo-Json -Depth 5
```

Ожидается: `balance = 10000`, `heldAmount = 200`, `availableBalance = 9800`.

### 1.3. Судья ставит 100 ₽ на лошадь 12

```powershell
$judgeBody = @{ raceId = 101; horseId = 12; amount = 100 } | ConvertTo-Json

$judgeBet = Invoke-RestMethod -Method Post -Uri "$BASE/api/v1/bets" `
  -Headers @{ Authorization = "Bearer $judgeToken"; "Idempotency-Key" = "demo-judge-1" } `
  -ContentType "application/json" -Body $judgeBody

$judgeBet | ConvertTo-Json -Depth 5
```

### 1.4. Проверить пересчёт пула и коэффициентов

```powershell
Invoke-RestMethod -Uri "$BASE/api/v1/pools/101" -Headers $playerHeaders |
  ConvertTo-Json -Depth 5
```

Ожидается:

- `totalPool = 300`;
- лошадь 7: `stakeAmount = 200`, `odds = 1.50`;
- лошадь 12: `stakeAmount = 100`, `odds = 3.00`.

Коэффициент считается как `round(totalPool / stakeAmount, 2)`.

### 1.5. Судья завершает заезд, победитель — лошадь 7

```powershell
Invoke-RestMethod -Method Post -Uri "$BASE/api/v1/races/101/finish" `
  -Headers $judgeHeaders -ContentType "application/json" `
  -Body '{"winnerHorseId":7}' | ConvertTo-Json -Depth 5
```

Ожидается `status = FINISHED`, `winnerHorseId = 7`.

Далее асинхронная цепочка:

1. race-service публикует `race.finished`;
2. totalizator-service считает ставки и публикует `bet.calculated` для каждой;
3. payout-service выплачивает выигрыш / списывает проигрыш и публикует `payout.processed`;
4. notification-service создаёт уведомления.

Подождите 2–5 секунд и проверьте результаты.

### 1.6. Итоги ставок

```powershell
Invoke-RestMethod -Uri "$BASE/api/v1/bets/my" -Headers $playerHeaders |
  ConvertTo-Json -Depth 5

Invoke-RestMethod -Uri "$BASE/api/v1/bets/my" -Headers $judgeHeaders |
  ConvertTo-Json -Depth 5
```

Ожидается:

| Пользователь | Статус | Сумма | Выплата |
|---|---|---|---|
| `player01` | `WON` | 200 | 300 (200 × 1.50) |
| `judge01` | `LOST` | 100 | 0 |

### 1.7. Кошельки после расчёта

```powershell
Invoke-RestMethod -Uri "$BASE/api/v1/wallets/me" -Headers $playerHeaders |
  ConvertTo-Json -Depth 5

Invoke-RestMethod -Uri "$BASE/api/v1/wallets/me" -Headers $judgeHeaders |
  ConvertTo-Json -Depth 5
```

Ожидается:

| Пользователь | Было | Ставка | Выплата | Стало |
|---|---|---|---|---|
| `player01` | 10 000 | −200 | +300 | **10 100** |
| `judge01` | 10 000 | −100 | 0 | **9 900** |

У обоих `heldAmount = 0`, `availableBalance` равен балансу.

### 1.8. Пул закрыт

```powershell
Invoke-RestMethod -Uri "$BASE/api/v1/pools/101" -Headers $playerHeaders |
  ConvertTo-Json -Depth 5
```

Ожидается `status = SETTLED`.

### 1.9. Уведомления

```powershell
Invoke-RestMethod -Uri "$BASE/api/v1/notifications/my" -Headers $playerHeaders |
  ConvertTo-Json -Depth 5
```

У `player01` ожидаются два уведомления:

- «Ставка принята» — по событию `bet.placed`;
- «Выигрыш зачислен» — по событию `payout.processed`.

У `judge01` — только «Ставка принята».

---

## Сценарий 2. Компенсация: сбой после холдирования

Выполняйте **до** завершения заезда `101`.

### 2.1. Зафиксировать кошелёк до операции

```powershell
Invoke-RestMethod -Uri "$BASE/api/v1/wallets/me" -Headers $playerHeaders |
  ConvertTo-Json -Depth 5
```

### 2.2. Отправить ставку с имитацией сбоя

```powershell
$failFile = Join-Path $env:TEMP "laba4-bet-fail.json"
'{"raceId":101,"horseId":7,"amount":50}' | Set-Content $failFile -Encoding UTF8 -NoNewline

curl.exe -s -i -X POST "$BASE/api/v1/bets" `
  -H "Authorization: Bearer $playerToken" `
  -H "Idempotency-Key: demo-fail-1" `
  -H "X-Simulate-Failure: after-hold" `
  -H "Content-Type: application/json" `
  --data-binary "@$failFile"
```

Ожидается `500 Internal Server Error` в формате Problem Details:

```json
{
  "type": "https://api.hipodrom.local/problems/simulated_failure",
  "title": "Ошибка",
  "status": 500,
  "detail": "Имитация сбоя после холдирования: холд снят компенсирующей операцией.",
  "code": "SIMULATED_FAILURE"
}
```

Что произошло:

1. betting-service проверил заезд через race-service;
2. создал холд в payout-service на 50 ₽;
3. по флагу `X-Simulate-Failure` вызвал компенсирующий `POST /internal/v1/wallets/release`;
4. не сохранил ставку и вернул ошибку.

### 2.3. Убедиться, что деньги не списаны и ставка не создана

```powershell
Invoke-RestMethod -Uri "$BASE/api/v1/wallets/me" -Headers $playerHeaders |
  ConvertTo-Json -Depth 5

Invoke-RestMethod -Uri "$BASE/api/v1/bets/my" -Headers $playerHeaders |
  ConvertTo-Json -Depth 5
```

Ожидается: `heldAmount = 0`, баланс не изменился, среди ставок нет ставки на 50 ₽.

---

## Сценарий 3. Отказ внешнего платёжного шлюза

Платёжный мок отклоняет платёж, если сумма оканчивается на `.99`.

```powershell
$topupFile = Join-Path $env:TEMP "laba4-topup-fail.json"
'{"amount":100.99,"currency":"RUB","paymentMethod":"CARD"}' | Set-Content $topupFile -Encoding UTF8 -NoNewline

curl.exe -s -i -X POST "$BASE/api/v1/wallets/topup" `
  -H "Authorization: Bearer $playerToken" `
  -H "Idempotency-Key: demo-topup-fail-1" `
  -H "Content-Type: application/json" `
  --data-binary "@$topupFile"
```

Ожидается `402 Payment Required`, код `PAYMENT_DECLINED`. Баланс кошелька не меняется.

Успешное пополнение для сравнения:

```powershell
$okBody = @{ amount = 500; currency = "RUB"; paymentMethod = "CARD" } | ConvertTo-Json

Invoke-RestMethod -Method Post -Uri "$BASE/api/v1/wallets/topup" `
  -Headers @{ Authorization = "Bearer $playerToken"; "Idempotency-Key" = "demo-topup-ok-1" } `
  -ContentType "application/json" -Body $okBody | ConvertTo-Json -Depth 5
```

Ожидается `201 Created`, `status = SUCCEEDED`, баланс увеличивается на 500.

---

## Сценарий 4. Идемпотентность ставки

Выполняйте **до** завершения заезда `101`.

```powershell
$idemBody = @{ raceId = 101; horseId = 15; amount = 100 } | ConvertTo-Json
$idemHeaders = @{
  Authorization = "Bearer $playerToken"
  "Idempotency-Key" = "demo-idem-1"
}

$first = Invoke-RestMethod -Method Post -Uri "$BASE/api/v1/bets" `
  -Headers $idemHeaders -ContentType "application/json" -Body $idemBody

$second = Invoke-RestMethod -Method Post -Uri "$BASE/api/v1/bets" `
  -Headers $idemHeaders -ContentType "application/json" -Body $idemBody

"first  = $($first.id)"
"second = $($second.id)"
```

Ожидается: идентификаторы совпадают, повторного холдирования нет.
Проверка кошелька: `heldAmount` увеличился ровно на 100, а не на 200.

---

## Сценарий 5. Отмена ставки (дополнительно)

Выполняйте **до** завершения заезда `101`.

### 5.1. Создать ставку

```powershell
$cancelBody = @{ raceId = 101; horseId = 15; amount = 50 } | ConvertTo-Json

$cancelBet = Invoke-RestMethod -Method Post -Uri "$BASE/api/v1/bets" `
  -Headers @{ Authorization = "Bearer $playerToken"; "Idempotency-Key" = "demo-cancel-1" } `
  -ContentType "application/json" -Body $cancelBody

$cancelBet.id
```

### 5.2. Отменить ставку

```powershell
Invoke-RestMethod -Method Post -Uri "$BASE/api/v1/bets/$($cancelBet.id)/cancel" `
  -Headers @{ Authorization = "Bearer $playerToken"; "Idempotency-Key" = "demo-cancel-1-cancel" } |
  ConvertTo-Json -Depth 5
```

Ожидается `status = CANCELLED`.

Асинхронно:

- payout-service по `bet.cancelled` снимает холд (`heldAmount` уменьшается);
- totalizator-service по `bet.cancelled` убирает запись из пула и пересчитывает коэффициенты.

Проверка:

```powershell
Invoke-RestMethod -Uri "$BASE/api/v1/wallets/me" -Headers $playerHeaders |
  ConvertTo-Json -Depth 5

Invoke-RestMethod -Uri "$BASE/api/v1/pools/101" -Headers $playerHeaders |
  ConvertTo-Json -Depth 5
```

---

## Как наблюдать асинхронные взаимодействия

Логи сервисов:

```powershell
docker compose logs -f race-service totalizator-service payout-service notification-service
```

RabbitMQ Management: <http://localhost:15672> (`laba4` / `laba4`).

В разделе **Queues** должны быть очереди:

- `totalizator.bet-placed`
- `totalizator.bet-cancelled`
- `totalizator.race-finished`
- `betting.bet-calculated`
- `payout.bet-calculated`
- `payout.bet-cancelled`
- `notification.bet-placed`
- `notification.payout-processed`

В **Exchanges** — topic-exchange `bet.events`, `race.events`, `payout.events`.

---

## Быстрая проверка через curl (Linux/macOS/WSL)

```bash
BASE=http://localhost:8080

TOKEN=$(curl -s -X POST "$BASE/api/v1/auth/login" \
  -H "Content-Type: application/json" \
  -d '{"username":"player01","password":"Password123!"}' | jq -r .accessToken)

curl -s "$BASE/api/v1/races" -H "Authorization: Bearer $TOKEN" | jq

curl -s -X POST "$BASE/api/v1/bets" \
  -H "Authorization: Bearer $TOKEN" \
  -H "Idempotency-Key: demo-curl-1" \
  -H "Content-Type: application/json" \
  -d '{"raceId":101,"horseId":7,"amount":100}' | jq
```
