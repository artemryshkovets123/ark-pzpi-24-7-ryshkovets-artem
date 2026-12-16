$ErrorActionPreference = 'Stop'
Set-Location (Split-Path -Parent $PSScriptRoot)
$root = (Get-Location).Path
$log = Join-Path $root 'test_results.txt'
Set-Content -LiteralPath $log -Encoding UTF8 -Value ("Lab5 verification: " + (Get-Date -Format o))
function Run-Step([string]$name, [scriptblock]$command) {
    Write-Host "=== $name ==="
    Add-Content -LiteralPath $log -Encoding UTF8 -Value "`n=== $name ==="
    $ErrorActionPreference = 'Continue'
    & $command 2>&1 | ForEach-Object {
        $line = $_.ToString()
        Write-Host $line
        Add-Content -LiteralPath $log -Encoding UTF8 -Value $line
    }
    $code = $LASTEXITCODE
    if ($code -ne 0) { throw "$name failed, exit code $code" }
}
function New-Secret {
    $bytes = New-Object byte[] 32
    $rng = [System.Security.Cryptography.RandomNumberGenerator]::Create()
    try { $rng.GetBytes($bytes) } finally { $rng.Dispose() }
    return ([BitConverter]::ToString($bytes)).Replace('-', '').ToLowerInvariant()
}
try {
    if (-not (Test-Path -LiteralPath '.env')) {
        $password = New-Secret
        $key = New-Secret
        @("POSTGRES_USER=robostand", "POSTGRES_PASSWORD=$password", "POSTGRES_DB=robostand", "ROBOSTAND_DB_PORT=54341", "ConnectionStrings__RoboStand=Host=localhost;Port=54341;Database=robostand;Username=robostand;Password=$password", "Jwt__Key=$key", "Jwt__Issuer=RoboStand.Lab5", "Jwt__Audience=RoboStand.Lab5") | Set-Content -LiteralPath '.env' -Encoding ASCII
    }
    Get-Content -LiteralPath '.env' | ForEach-Object {
        if ($_ -match '^([^#=]+)=(.*)$') { [Environment]::SetEnvironmentVariable($Matches[1], $Matches[2], 'Process') }
    }
    if ($env:ROBOSTAND_DB_PORT -ne '54341' -or $env:POSTGRES_DB -ne 'robostand' -or $env:POSTGRES_USER -ne 'robostand') { throw 'Unexpected Lab5 configuration.' }
    Run-Step 'Python unit tests' { python -B -m unittest discover -s IoT -v }
    Run-Step 'SDK' { dotnet --list-sdks }
    Run-Step 'Docker compose' { docker compose --env-file .env up -d --wait postgres }
    $container = 'robostand-lab5-postgres-1'
    $exists = docker exec $container psql -U robostand -d postgres -At -c "SELECT 1 FROM pg_database WHERE datname='robostand_test'"
    if ($LASTEXITCODE -ne 0) { throw 'PostgreSQL check failed.' }
    if (($exists | Out-String).Trim() -ne '1') {
        Run-Step 'Create isolated test database' { docker exec $container psql -U robostand -d postgres -c 'CREATE DATABASE robostand_test' }
    }
    $env:ROBOSTAND_TEST_CONNECTION = $env:ConnectionStrings__RoboStand.Replace('Database=robostand;', 'Database=robostand_test;')
    Run-Step 'Restore' { dotnet restore RoboStand.sln }
    Run-Step 'Format' { dotnet format RoboStand.sln --no-restore }
    Run-Step 'Release build' { dotnet build RoboStand.sln -c Release --no-restore }
    Run-Step 'Tests' { dotnet test RoboStand.sln -c Release --no-build --logger 'console;verbosity=normal' }
    Run-Step 'Verify formatting' { dotnet format RoboStand.sln --verify-no-changes --no-restore }
    Run-Step 'JavaScript syntax' { node --check RoboStand.Api/wwwroot/app.js }
    Run-Step 'Build and deploy API container' { docker compose --env-file .env up -d --build api }
    $ready = $false
    for ($i=0; $i -lt 60; $i++) {
        try { $health = Invoke-RestMethod -Uri 'http://127.0.0.1:5086/health/db' -TimeoutSec 2; if ($health.status -eq 'ok') { $ready=$true; break } } catch { }
        Start-Sleep -Seconds 1
    }
    if (-not $ready) { throw 'API health check timed out.' }
    Invoke-WebRequest -UseBasicParsing -Uri 'http://127.0.0.1:5086/swagger/v1/swagger.json' -OutFile 'openapi.json'
    $spec = Get-Content 'openapi.json' -Raw | ConvertFrom-Json
    if (-not $spec.paths.PSObject.Properties['/api/iot/tasks']) { throw 'Wrong API specification.' }
    Add-Content -LiteralPath $log -Encoding UTF8 -Value "`nHTTP /health/db: OK; current OpenAPI saved."
    Run-Step 'Live Python IoT integration' { python -B IoT/integration_test.py }
    Run-Step 'Deployment, backup restore and load checks' { python -B scripts/deployment_checks.py }
    Run-Step 'Compose services' { docker compose --env-file .env ps }
    Add-Content -LiteralPath $log -Encoding UTF8 -Value 'VERIFICATION SUCCESS'
} catch {
    Add-Content -LiteralPath $log -Encoding UTF8 -Value ("VERIFICATION FAILED: " + $_.Exception.Message)
    Write-Host "Verification failed. Send $log" -ForegroundColor Red
    exit 1
}
$desktop = [Environment]::GetFolderPath('Desktop')
$zip = Join-Path $desktop 'Lab5_verified.zip'
if (Test-Path -LiteralPath $zip) { $zip = Join-Path $desktop ('Lab5_verified_' + (Get-Date -Format 'yyyyMMdd_HHmmss') + '.zip') }
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem
$archive = [IO.Compression.ZipFile]::Open($zip, [IO.Compression.ZipArchiveMode]::Create)
try {
    Get-ChildItem -LiteralPath $root -File -Recurse -Force | ForEach-Object {
        $relative = $_.FullName.Substring($root.Length + 1).Replace('\','/')
        if ($relative -notmatch '(^|/)(bin|obj|\.git|\.vs|TestResults|__pycache__|backups|\.idea)(/|$)' -and $relative -notmatch '(^|/)\.env($|\.(?!example$))' -and $relative -notmatch '\.(pfx|pem|key|log|user|zip|dll|exe|pyc|flag|dump)$') {
            [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $_.FullName, $relative) | Out-Null
        }
    }
} finally { $archive.Dispose() }
Write-Host "Verified archive: $zip" -ForegroundColor Green
Write-Host "Web console: http://127.0.0.1:5086/" -ForegroundColor Green
