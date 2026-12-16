param([Parameter(Mandatory=$true)][string]$Email)
$ErrorActionPreference = 'Stop'
# Only for the local, isolated Lab5 database, after account registration.
$emailNormalized = $Email.Trim().ToLowerInvariant()
if ($emailNormalized -notmatch '^[a-z0-9._+%-]+@[a-z0-9.-]+\.[a-z]{2,}$') { throw 'Unsupported email format.' }
if ((Read-Host "Promote $emailNormalized in Lab5 local database only? Type YES") -cne 'YES') { throw 'Cancelled.' }
$query = 'UPDATE "Users" SET "RoleName"=''Administrator'' WHERE "Email"=''{0}'' RETURNING "Id";' -f $emailNormalized
$query | docker exec -i robostand-lab5-postgres-1 psql -X -U robostand -d robostand -v ON_ERROR_STOP=1 -At
if ($LASTEXITCODE -ne 0) { throw 'Role update failed.' }
Write-Host 'Check returned ID / UPDATE 1. Sign in again if updated.'
