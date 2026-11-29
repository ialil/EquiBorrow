# Usage (from the repo root, once per terminal):
#   Set-ExecutionPolicy -Scope Process -ExecutionPolicy Bypass
#   . .\scripts\Use-TestDb.ps1                                   # normal test run
#   . .\scripts\Use-TestDb.ps1 -FaultMode AfterWriteBeforeCommit # failure-injection run
# Applies to THIS terminal only. Open a new terminal to go back to your real database.
param(
    [string]$FixedDate = "2026-11-10",
    [string]$FaultMode = ""
)

$secure = Read-Host "PostgreSQL password" -AsSecureString
$plain = [System.Net.NetworkCredential]::new("", $secure).Password

$env:ConnectionStrings__EquiBorrow = "Host=localhost;Port=5432;Database=equiborrow_test;Username=postgres;Password=$plain"
$env:PGPASSWORD = $plain
$env:Clock__FixedDate = $FixedDate
if ($FaultMode) { $env:Fault__Mode = $FaultMode } else { Remove-Item Env:Fault__Mode -ErrorAction SilentlyContinue }

function Show-Snapshot {
    & "C:\Program Files\PostgreSQL\18\bin\psql.exe" -U postgres -h localhost -d equiborrow_test -f docs\snapshot.sql
}

Write-Host "This terminal now targets equiborrow_test | clock $FixedDate | fault mode '$FaultMode'"
