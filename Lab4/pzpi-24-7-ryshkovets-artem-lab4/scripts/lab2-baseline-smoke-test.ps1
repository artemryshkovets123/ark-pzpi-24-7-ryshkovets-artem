param([string]$BaseUrl = 'http://127.0.0.1:5083')

$ErrorActionPreference = 'Stop'
$uri = [Uri]$BaseUrl
if ($uri.Host -notin @('127.0.0.1', 'localhost')) {
    throw 'The smoke test only accepts a localhost API.'
}

function Send-Request {
    param([string]$Method, [string]$Path, [object]$Body = $null, [string]$Token = '')

    $parameters = @{
        Uri = "$BaseUrl$Path"
        Method = $Method
        UseBasicParsing = $true
        Headers = @{}
    }
    if ($Token) { $parameters.Headers.Authorization = "Bearer $Token" }
    if ($null -ne $Body) {
        $parameters.ContentType = 'application/json'
        $parameters.Body = ConvertTo-Json $Body -Compress
    }

    try {
        $response = Invoke-WebRequest @parameters
        return @{ Status = [int]$response.StatusCode; Content = $response.Content }
    }
    catch [System.Net.WebException] {
        if ($null -eq $_.Exception.Response) { throw }
        return @{ Status = [int]$_.Exception.Response.StatusCode; Content = '' }
    }
}

function Assert-Status {
    param([string]$Name, [hashtable]$Response, [int]$Expected)
    if ($Response.Status -ne $Expected) {
        throw "$Name expected HTTP $Expected, got $($Response.Status)"
    }
    Write-Output "$Name HTTP $($Response.Status) PASS"
}

Assert-Status 'server' (Send-Request GET '/health') 200
Assert-Status 'database' (Send-Request GET '/health/db') 200
$stands = Send-Request GET '/api/stands'
Assert-Status 'stands' $stands 200
$standId = @(($stands.Content | ConvertFrom-Json))[0].id

$email = "smoke-$([Guid]::NewGuid().ToString('N'))@example.test"
$password = "A1!$([Guid]::NewGuid().ToString('N'))"
Assert-Status 'registration' (Send-Request POST '/api/auth/register' @{
    email = $email; password = $password
}) 201
Assert-Status 'wrong password' (Send-Request POST '/api/auth/login' @{
    email = $email; password = 'wrong-password'
}) 401
$login = Send-Request POST '/api/auth/login' @{ email = $email; password = $password }
Assert-Status 'login' $login 200
$token = ($login.Content | ConvertFrom-Json).token
Assert-Status 'profile' (Send-Request GET '/api/users/me' $null $token) 200
Assert-Status 'developer denied admin' (Send-Request GET '/api/admin/audit' $null $token) 403

$start = [DateTime]::UtcNow.Date.AddDays((Get-Random -Minimum 30 -Maximum 12000)).AddHours(12)
$booking = @{ standId = $standId; startUtc = $start.ToString('o');
    endUtc = $start.AddMinutes(30).ToString('o') }
$created = Send-Request POST '/api/reservations' $booking $token
Assert-Status 'booking' $created 201
$reservationId = ($created.Content | ConvertFrom-Json).id
Assert-Status 'conflict' (Send-Request POST '/api/reservations' $booking $token) 409
Assert-Status 'cancel' (Send-Request DELETE "/api/reservations/$reservationId" $null $token) 204
Assert-Status 'rebook after cancellation' (Send-Request POST '/api/reservations' $booking $token) 201
