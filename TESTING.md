# Перевірка лабораторних робіт RoboStand

Для запуску потрібні .NET SDK 10, Docker Desktop і PowerShell. Для ЛР № 4–5 також потрібен Python 3.14, для ЛР № 5 — Node.js.

Завантажте репозиторій, запустіть Docker Desktop та відкрийте PowerShell у папці з кодом відповідної лабораторної роботи. Для першого запуску потрібен Інтернет.

## ЛР № 2 — серверна частина та база даних

Налаштуйте тестову базу даних за [інструкцією](Lab2/pzpi-24-7-ryshkovets-artem-lab2/README.md#тестування) та виконайте:

```powershell
dotnet test RoboStand.sln -c Release
```

Для перевірки HTTP API запустіть його з тестовою БД:

```powershell
dotnet run --project RoboStand.Api -c Release --no-launch-profile --urls http://127.0.0.1:5083
```

В іншому вікні PowerShell у тому самому каталозі виконайте:

```powershell
powershell -ExecutionPolicy Bypass -File .\scripts\smoke-test.ps1
```

[Результати тестування](Lab2/pzpi-24-7-ryshkovets-artem-lab2/test_results.txt).

## ЛР № 3 — бізнес-логіка та адміністрування

```powershell
powershell -ExecutionPolicy Bypass -File .\scripts\verify-lab3.ps1
```

[Результати тестування](Lab3/pzpi-24-7-ryshkovets-artem-lab3/test_results.txt).

## ЛР № 4 — IoT-клієнт

```powershell
powershell -ExecutionPolicy Bypass -File .\scripts\verify-lab4.ps1
```

[Результати тестування](Lab4/pzpi-24-7-ryshkovets-artem-lab4/test_results.txt).

## ЛР № 5 — розгортання системи

```powershell
powershell -ExecutionPolicy Bypass -File .\scripts\verify-lab5.ps1
```

[Результати тестування](Lab5/pzpi-24-7-ryshkovets-artem-lab5/test_results.txt).

Тести запускаються в локальному середовищі. Робототехнічний стенд перевіряється в режимі симуляції. Детальні інструкції наведено в README кожної роботи.
