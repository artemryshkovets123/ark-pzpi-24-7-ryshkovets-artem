# RoboStand — лабораторна робота №2

Студент: Ришковець Артем Андрійович, ПЗПІ-24-7. Серверний прототип за Vision & Scope з ЛБ №1.

## Склад

- `RoboStand.Api` — ASP.NET Core REST API, JWT, DTO, Swagger UI.
- `RoboStand.Core` — сутності, ролі та правила бронювання.
- `RoboStand.Infrastructure` — EF Core, PostgreSQL, міграція і демодані.
- `RoboStand.Tests` — модульні та HTTP інтеграційні тести.
- `docs` — UML, фізична модель та SQL, сформований з міграції.

Потрібні .NET 10 SDK, Docker Desktop із Compose та PowerShell. Сторонній PostgreSQL Server у Windows не використовується.

## Локальна конфігурація

1. Скопіюйте `.env.example` у `.env` у цій директорії. Задайте власні випадкові `POSTGRES_PASSWORD` і `Jwt__Key` (щонайменше 32 байти), а той самий пароль впишіть у `ConnectionStrings__RoboStand`.
2. `.env` і файли збірки ігноруються Git. Не додавайте до репозиторію справжні паролі, JWT чи ключі IoT.
3. PostgreSQL доступний лише на `127.0.0.1:54329`; API у прикладі — лише на `127.0.0.1:5082`. Для мережевого розгортання потрібен HTTPS і окрема конфігурація.

```powershell
docker compose --env-file .env up -d postgres
Get-Content .env | ForEach-Object {
    $pair = $_ -split '=', 2
    [Environment]::SetEnvironmentVariable($pair[0], $pair[1], 'Process')
}
dotnet tool restore
dotnet tool run dotnet-ef database update --project RoboStand.Infrastructure --startup-project RoboStand.Infrastructure
dotnet build RoboStand.sln -c Release
dotnet run --project RoboStand.Api -c Release --no-launch-profile --urls http://127.0.0.1:5082
```

API застосовує наявні міграції при запуску та додає лише демодані: ролі Developer, Operator, Administrator; стенди RoboStand A/B; дозволену вправу «Діагностика датчиків (демо)» версії 1.0. Демокористувачів і ключів IoT немає.

Swagger UI: `http://127.0.0.1:5082/swagger`. Жива специфікація: `/swagger/v1/swagger.json`; її збережений знімок — `openapi.json`.

## API

| Метод | Шлях | Призначення |
| --- | --- | --- |
| GET | `/health`, `/health/db` | Сервер і БД |
| POST | `/api/auth/register`, `/api/auth/login` | Реєстрація Developer, JWT |
| GET | `/api/users/me` | Власний профіль |
| GET | `/api/stands`, `/api/stands/{id}/schedule?from=...&to=...` | Каталог і розклад |
| POST | `/api/reservations` | Бронювання UTC-інтервалу 1–60 хв |
| GET | `/api/reservations`, `/api/reservations/{id}` | Лише власні бронювання |
| DELETE | `/api/reservations/{id}` | Скасування власного майбутнього бронювання |
| GET | `/api/exercises` | Дозволені вправи та версії |
| GET | `/api/runs`, `/api/runs/{id}`, `/api/runs/{id}/telemetry` | Власні запуски, результати, телеметрія |
| GET | `/api/admin/audit` | Останні події аудиту, лише Administrator |
| GET | `/api/iot/stands/{id}/status` | Стан закріпленого стенда, `X-Device-Id` і `X-Device-Key` |

У захищених маршрутах передавайте `Authorization: Bearer <token>` із відповіді login. Під час реєстрації роль завжди Developer, незалежно від додаткових полів запиту. Ключ пристрою в БД зберігається лише як SHA-256 хеш; ендпоінт IoT не видає команд обладнанню. У Lab2 немає маршруту запуску вправи.

Наприклад, бронювання через `POST /api/reservations` приймає JSON:

```json
{"standId":"10000000-0000-0000-0000-000000000001","startUtc":"2030-01-01T12:00:00Z","endUtc":"2030-01-01T12:30:00Z"}
```

Активні інтервали одного стенда не можуть перетинатися: це забезпечує PostgreSQL GiST exclusion constraint у міграції. Інтервали `[12:00,12:30)` і `[12:30,13:00)` суміжні та дозволені. Скасування звільняє інтервал.

## Тестування

Створіть окрему БД один раз після запуску контейнера:

```powershell
docker exec robostand-postgres-1 psql -U robostand -d postgres -c 'CREATE DATABASE robostand_test'
```

Виконайте команди з блоку вище для завантаження `.env`, потім:

```powershell
$env:ROBOSTAND_TEST_CONNECTION = $env:ConnectionStrings__RoboStand.Replace('Database=robostand;', 'Database=robostand_test;')
$env:ConnectionStrings__RoboStand = $env:ROBOSTAND_TEST_CONNECTION
dotnet test RoboStand.sln -c Release
dotnet format RoboStand.sln --verify-no-changes --no-restore
```

Тестова фабрика додатково перевіряє назву БД `robostand_test`; тести не видаляють і не очищують основну БД. `scripts/smoke-test.ps1` — окремий HTTP-клієнт для API, запущеного з тестовою БД на `127.0.0.1:5083`. Це перевірочний клієнт, а не готовий веб-, Android- або фізичний IoT-клієнт.

## Межі цієї роботи

Квоти зберігаються в схемі, але розширене обчислення квот, адміністрування й статистика відкладені до ЛБ №3. Фізичний запуск, локальне підтвердження, приймання телеметрії від пристрою та клієнтські застосунки не реалізовані. Для перевірки доступу до результатів інтеграційний тест додає завершений запуск і телеметрію безпосередньо в тестову БД.
