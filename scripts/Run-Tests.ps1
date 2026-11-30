<#
 Lab 5 acceptance runner: T01-T06 and the API side of T08, against the DISPOSABLE test database.
 It starts/stops the API itself, resets the controlled dataset before each test, compares fresh PostgreSQL
 reads (psql, separate connection) with the HTTP answers, and writes one evidence file per test.

 Usage (repo root, API NOT running):
   Set-ExecutionPolicy -Scope Process -ExecutionPolicy Bypass
   . .\scripts\Use-TestDb.ps1
   .\scripts\Run-Tests.ps1                    # legacy HTTP checks + xUnit suite
   .\scripts\Run-Tests.ps1 -Tests T02,T05     # selected HTTP checks + xUnit suite

 Results are what actually happened: nothing is pre-filled. Output: docs\evidence\T0x.md, summary.md, api-*.log
#>
param([string[]]$Tests = @('T01', 'T02', 'T03', 'T04', 'T05', 'T06', 'T08'))

$ErrorActionPreference = 'Continue'
$Root = (Get-Location).Path
$Base = 'http://localhost:5080'
$EvidenceDir = Join-Path $Root 'docs\evidence'
$ApiDir = Join-Path $Root 'src\EquiBorrow.Api'
$ApiProj = Join-Path $ApiDir 'EquiBorrow.Api.csproj'
$ApiDll = Join-Path $ApiDir 'bin\Debug\net10.0\EquiBorrow.Api.dll'
$Utf8 = New-Object System.Text.UTF8Encoding($false)

# ---------- safety guards ----------
if (-not (Test-Path $ApiProj)) { throw 'Run this from the repository root.' }
if ($env:ConnectionStrings__EquiBorrow -notmatch 'Database=[^;]*test') {
    throw 'Run ". .\scripts\Use-TestDb.ps1" first. This script only runs against a database whose name contains "test".'
}
if (Get-NetTCPConnection -LocalPort 5080 -State Listen -ErrorAction SilentlyContinue) {
    throw 'Port 5080 is already in use. Stop any running API first.'
}
$Psql = (Get-Command psql.exe -ErrorAction SilentlyContinue).Source
if (-not $Psql) {
    $Psql = Get-ChildItem 'C:\Program Files\PostgreSQL' -Recurse -Filter psql.exe -ErrorAction SilentlyContinue |
        Select-Object -First 1 -ExpandProperty FullName
}
if (-not $Psql) { throw 'psql.exe not found.' }
$GoodConnection = $env:ConnectionStrings__EquiBorrow
$DbName = if ($GoodConnection -match 'Database=([^;]+)') { $Matches[1] } else { '?' }

# ---------- HTTP + SQL helpers ----------
function Call([string]$Method, [string]$Path, $Body = $null) {
    $out = Join-Path $env:TEMP 'eb-out.txt'
    $hdr = Join-Path $env:TEMP 'eb-hdr.txt'
    Remove-Item $out, $hdr -ErrorAction SilentlyContinue
    $uri = if ($Path -like 'http*') { $Path } else { "$Base$Path" }
    $curlArgs = @('-s', '-m', '20', '-o', $out, '-D', $hdr, '-w', '%{http_code}', '-X', $Method, $uri)
    $bodyText = ''
    if ($null -ne $Body) {
        $bodyText = ConvertTo-Json -InputObject $Body -Depth 6 -Compress
        $bf = Join-Path $env:TEMP 'eb-body.json'
        [IO.File]::WriteAllText($bf, $bodyText, $Utf8)
        $curlArgs += @('-H', 'Content-Type: application/json', '--data-binary', "@$bf")
    }
    $code = (& curl.exe @curlArgs) | Out-String
    $curlExit = $LASTEXITCODE
    $status = 0
    [void][int]::TryParse($code.Trim(), [ref]$status)
    $raw = if (Test-Path $out) { [IO.File]::ReadAllText($out) } else { '' }
    $location = ''
    if (Test-Path $hdr) {
        $m = Select-String -Path $hdr -Pattern '^Location:\s*(.+)$' | Select-Object -First 1
        if ($m) { $location = $m.Matches[0].Groups[1].Value.Trim() }
    }
    $json = $null
    $t = $raw.Trim()
    if ($t.StartsWith('{') -or $t.StartsWith('[')) { try { $json = $raw | ConvertFrom-Json } catch { $json = $null } }
    [pscustomobject]@{ Method = $Method; Path = $Path; Request = $bodyText; Status = $status; Raw = $raw; Json = $json; Location = $location; CurlExit = $curlExit }
}

function Cnt($r) { if ($r.Status -ne 200) { return -1 }; if ($r.Raw.Trim() -eq '[]') { return 0 }; return @($r.Json).Count }
function Codes($r) { (@($r.Json) | ForEach-Object { $_.equipmentCode }) -join ',' }

function Sql([string]$Query) {
    $f = Join-Path $env:TEMP 'eb-query.sql'
    [IO.File]::WriteAllText($f, $Query, $Utf8)
    $o = & $Psql -U postgres -h localhost -d $DbName -t -A -F '|' -f $f 2>&1
    (($o | Out-String).Trim())
}

function Fingerprint {
    Sql @'
SELECT md5(
 coalesce((SELECT string_agg("Id"||':'||"StudentNumber"||':'||"Name"||':'||coalesce("Contact",'')||':'||"IsActive", ',' ORDER BY "Id") FROM "Students"),'') || '#' ||
 coalesce((SELECT string_agg("Id"||':'||"Identifier"||':'||"Name"||':'||coalesce("Description",'')||':'||"IsAvailable", ',' ORDER BY "Id") FROM "Equipment"),'') || '#' ||
 coalesce((SELECT string_agg("Id"||':'||"StudentId"||':'||"EquipmentId"||':'||"Status"||':'||"BorrowDate"||':'||"ExpectedReturnDate"||':'||coalesce("ReturnDate"::text,''), ',' ORDER BY "Id") FROM "Borrowings"),'')
);
'@
}

function ActiveOf([string]$StudentNumber) {
    Sql ("SELECT count(*) FROM ""Borrowings"" b JOIN ""Students"" s ON s.""Id""=b.""StudentId"" WHERE s.""StudentNumber""='$StudentNumber' AND b.""Status""=0;")
}
function AllOf([string]$StudentNumber) {
    Sql ("SELECT count(*) FROM ""Borrowings"" b JOIN ""Students"" s ON s.""Id""=b.""StudentId"" WHERE s.""StudentNumber""='$StudentNumber';")
}
function Avail([string]$Code) {
    Sql ("SELECT ""IsAvailable"" FROM ""Equipment"" WHERE ""Identifier""='$Code';")
}
function ActiveOfItem([string]$Code) {
    Sql ("SELECT count(*) FROM ""Borrowings"" b JOIN ""Equipment"" e ON e.""Id""=b.""EquipmentId"" WHERE e.""Identifier""='$Code' AND b.""Status""=0;")
}

# ---------- API process control ----------
$script:ApiProc = $null
$script:ApiOut = $null
$script:ApiErr = $null

function Probe { $c = (& curl.exe -s -m 3 -o NUL -w '%{http_code}' "$Base/api/v1/probe") | Out-String; $c.Trim() }

function Start-Api {
    Stop-Api
    $stamp = Get-Date -Format 'HHmmss'
    $script:ApiOut = Join-Path $EvidenceDir "api-$stamp.out.log"
    $script:ApiErr = Join-Path $EvidenceDir "api-$stamp.err.log"
    $script:ApiProc = Start-Process -FilePath 'dotnet' -ArgumentList @("`"$ApiDll`"") -WorkingDirectory $ApiDir `
        -PassThru -WindowStyle Hidden -RedirectStandardOutput $script:ApiOut -RedirectStandardError $script:ApiErr
    for ($i = 0; $i -lt 60; $i++) {
        Start-Sleep -Milliseconds 500
        if ($script:ApiProc.HasExited) { return $false }
        if ((Probe) -ne '000') { return $true }
    }
    return $false
}

function Stop-Api {
    if ($script:ApiProc -and -not $script:ApiProc.HasExited) {
        Stop-Process -Id $script:ApiProc.Id -Force -ErrorAction SilentlyContinue
        [void]$script:ApiProc.WaitForExit(5000)
    }
    $script:ApiProc = $null
}

function Read-Log([string]$Path) {
    if (-not $Path -or -not (Test-Path $Path)) { return '' }
    $fs = [IO.File]::Open($Path, [IO.FileMode]::Open, [IO.FileAccess]::Read, [IO.FileShare]::ReadWrite)
    try { return (New-Object IO.StreamReader($fs)).ReadToEnd() } finally { $fs.Dispose() }
}

# ---------- dataset ----------
$script:S = @{}; $script:E = @{}; $script:B = @{}

function Load-Ids {
    $script:S = @{}; $script:E = @{}; $script:B = @{}
    foreach ($x in @((Call GET '/api/v1/students').Json)) { if ($x) { $script:S[$x.studentNumber] = $x.id } }
    foreach ($x in @((Call GET '/api/v1/equipment').Json)) { if ($x) { $script:E[$x.equipmentCode] = $x.id } }
    foreach ($x in @((Call GET '/api/v1/borrowings').Json)) { if ($x) { $script:B[$x.equipmentCode + '/' + $x.studentNumber] = $x.id } }
}

function Reset-Data {
    $savedFault = $env:Fault__Mode
    Remove-Item Env:Fault__Mode -ErrorAction SilentlyContinue
    $out = & dotnet $ApiDll --reset-test-data 2>&1 | Out-String
    $okReset = ($LASTEXITCODE -eq 0) -and ($out -match 'Test dataset restored')
    if ($savedFault) { $env:Fault__Mode = $savedFault }
    if (-not $okReset) { Write-Host $out -ForegroundColor Red; throw 'Reset of the test dataset failed.' }
    Load-Ids
}

# ---------- evidence recording ----------
$script:Cur = $null
$script:Done = New-Object System.Collections.ArrayList

function Md($s) { if ($null -eq $s) { return '' }; (([string]$s -replace '\|', '\|') -replace '\r?\n', ' ').Trim() }
function Cut($s, [int]$n) { $s = [string]$s; if ($s.Length -gt $n) { $s.Substring(0, $n) + '...' } else { $s } }

function Begin-Test([string]$Id, [string]$Title) {
    $script:Cur = [pscustomobject]@{ Id = $Id; Title = $Title; Steps = (New-Object System.Collections.ArrayList); Notes = (New-Object System.Collections.ArrayList) }
    Write-Host "`n=== $Id  $Title" -ForegroundColor Cyan
}
function Note([string]$Text) { [void]$script:Cur.Notes.Add($Text) }

function Check([string]$Name, $Resp, [string]$Expected, $Pass, [string]$Observed) {
    $req = 'PostgreSQL read (fresh psql connection)'
    $body = ''
    if ($Resp) {
        $req = "$($Resp.Method) $($Resp.Path)"
        if ($Resp.Request) { $req += "  body: $($Resp.Request)" }
        $body = $Resp.Raw
    }
    [void]$script:Cur.Steps.Add([pscustomobject]@{ Name = $Name; Request = $req; Expected = $Expected; Observed = $Observed; Response = $body; Pass = [bool]$Pass })
    $tag = if ($Pass) { 'PASS' } else { 'FAIL' }
    $color = if ($Pass) { 'Green' } else { 'Red' }
    Write-Host ("  [{0}] {1}  ->  {2}" -f $tag, $Name, $Observed) -ForegroundColor $color
}

function End-Test {
    $c = $script:Cur
    if (-not $c) { return }
    $failed = @($c.Steps | Where-Object { -not $_.Pass }).Count
    $resultText = 'PASS'
    if ($failed -gt 0) { $resultText = 'FAIL (' + $failed + ' of ' + $c.Steps.Count + ' steps)' }
    $commit = (& git rev-parse --short HEAD 2>$null | Out-String).Trim()
    $sb = New-Object System.Text.StringBuilder
    [void]$sb.AppendLine("# $($c.Id) - $($c.Title)")
    [void]$sb.AppendLine('')
    [void]$sb.AppendLine("- Run: $(Get-Date -Format 'yyyy-MM-dd HH:mm:ss')   Git commit: $commit")
    [void]$sb.AppendLine("- Environment: disposable database '$DbName', API $Base, server clock fixed to '$($env:Clock__FixedDate)', PowerShell $($PSVersionTable.PSVersion)")
    [void]$sb.AppendLine("- Result: **$resultText**")
    [void]$sb.AppendLine('')
    [void]$sb.AppendLine('| # | Step | Request | Expected | Observed | Result |')
    [void]$sb.AppendLine('|---|------|---------|----------|----------|--------|')
    $n = 0
    foreach ($s in $c.Steps) {
        $n++
        $r = if ($s.Pass) { 'PASS' } else { 'FAIL' }
        [void]$sb.AppendLine("| $n | $(Md $s.Name) | $(Md (Cut $s.Request 160)) | $(Md $s.Expected) | $(Md (Cut $s.Observed 200)) | $r |")
    }
    if ($c.Notes.Count -gt 0) {
        [void]$sb.AppendLine('')
        [void]$sb.AppendLine('## Notes')
        foreach ($t in $c.Notes) { [void]$sb.AppendLine("- $t") }
    }
    [void]$sb.AppendLine('')
    [void]$sb.AppendLine('## Captured responses (truncated)')
    $n = 0
    foreach ($s in $c.Steps) {
        $n++
        if ($s.Response) {
            [void]$sb.AppendLine("### $n. $($s.Name)")
            [void]$sb.AppendLine('```json')
            [void]$sb.AppendLine((Cut $s.Response 600))
            [void]$sb.AppendLine('```')
        }
    }
    [IO.File]::WriteAllText((Join-Path $EvidenceDir "$($c.Id).md"), $sb.ToString(), $Utf8)
    [void]$script:Done.Add([pscustomobject]@{ Id = $c.Id; Title = $c.Title; Steps = $c.Steps.Count; Failed = $failed })
    $script:Cur = $null
}

function Sid([string]$n) { $script:S[$n] }
function Eid([string]$n) { $script:E[$n] }
$Due = '2026-11-12'

# =====================================================================================================
function Run-T01 {
    Begin-Test 'T01' 'Independent API reads, selection, relational lists, empty and missing behaviour'
    Reset-Data
    $fp = Fingerprint

    $r = Call GET '/api/v1/equipment'
    Check 'GET equipment' $r '200, 7 items' ($r.Status -eq 200 -and (Cnt $r) -eq 7) "HTTP $($r.Status), $(Cnt $r) items"
    $r = Call GET '/api/v1/equipment?available=true'
    $c = (@($r.Json) | ForEach-Object { $_.equipmentCode } | Sort-Object) -join ','
    Check 'GET equipment?available=true' $r '200, only EQ-002,EQ-003,EQ-006,EQ-007' ($r.Status -eq 200 -and $c -eq 'EQ-002,EQ-003,EQ-006,EQ-007') "HTTP $($r.Status), [$c]"
    $r = Call GET '/api/v1/students'
    Check 'GET students' $r '200, 4 items' ($r.Status -eq 200 -and (Cnt $r) -eq 4) "HTTP $($r.Status), $(Cnt $r) items"
    $r = Call GET '/api/v1/students?search=ada'
    Check 'GET students?search=ada' $r '200, only ST-100' ($r.Status -eq 200 -and (Cnt $r) -eq 1 -and @($r.Json)[0].studentNumber -eq 'ST-100') "HTTP $($r.Status), $(Cnt $r) items"
    $r = Call GET "/api/v1/students/$(Sid 'ST-100')"
    Check 'GET student S1' $r '200, Ada Cruz, eligible' ($r.Status -eq 200 -and $r.Json.fullName -eq 'Ada Cruz' -and $r.Json.isEligible -eq $true) "HTTP $($r.Status), $($r.Json.fullName), eligible=$($r.Json.isEligible)"
    $r = Call GET "/api/v1/equipment/$(Eid 'EQ-001')"
    Check 'GET equipment E1' $r '200, Camera, unavailable' ($r.Status -eq 200 -and $r.Json.name -eq 'Camera' -and $r.Json.isAvailable -eq $false) "HTTP $($r.Status), $($r.Json.name), available=$($r.Json.isAvailable)"
    $bid = $script:B['EQ-001/ST-100']
    $r = Call GET "/api/v1/borrowings/$bid"
    Check 'GET known borrowing (E1/S1)' $r '200, Active, with student and equipment display info' ($r.Status -eq 200 -and $r.Json.status -eq 'Active' -and $r.Json.studentName -eq 'Ada Cruz' -and $r.Json.equipmentName -eq 'Camera') "HTTP $($r.Status), $($r.Json.status), $($r.Json.studentName)/$($r.Json.equipmentName)"

    $r = Call GET "/api/v1/students/$(Sid 'ST-100')/borrowings"
    $st = (@($r.Json) | ForEach-Object { $_.status } | Sort-Object) -join ','
    $only = @(@($r.Json) | Where-Object { $_.studentNumber -ne 'ST-100' }).Count
    Check 'GET S1 history' $r '200, 2 records (Active + Returned), none from other students' ($r.Status -eq 200 -and (Cnt $r) -eq 2 -and $st -eq 'Active,Returned' -and $only -eq 0) "HTTP $($r.Status), $(Cnt $r) records [$st]"
    $r = Call GET "/api/v1/students/$(Sid 'ST-400')/borrowings"
    Check 'GET S4 history (empty)' $r '200, []' ($r.Status -eq 200 -and $r.Raw.Trim() -eq '[]') "HTTP $($r.Status), body=$($r.Raw.Trim())"
    $r = Call GET "/api/v1/equipment/$(Eid 'EQ-001')/borrowings"
    Check 'GET E1 history' $r '200, 1 Active record' ($r.Status -eq 200 -and (Cnt $r) -eq 1 -and @($r.Json)[0].status -eq 'Active') "HTTP $($r.Status), $(Cnt $r) records"
    $r = Call GET "/api/v1/equipment/$(Eid 'EQ-003')/borrowings"
    Check 'GET E3 history' $r '200, 1 Returned record' ($r.Status -eq 200 -and (Cnt $r) -eq 1 -and @($r.Json)[0].status -eq 'Returned') "HTTP $($r.Status), $(Cnt $r) records"
    $r = Call GET "/api/v1/equipment/$(Eid 'EQ-002')/borrowings"
    Check 'GET E2 history (empty)' $r '200, []' ($r.Status -eq 200 -and $r.Raw.Trim() -eq '[]') "HTTP $($r.Status), body=$($r.Raw.Trim())"
    $r = Call GET '/api/v1/borrowings?status=Active'
    Check 'GET borrowings?status=Active (UC-04)' $r '200, 3 active records' ($r.Status -eq 200 -and (Cnt $r) -eq 3) "HTTP $($r.Status), $(Cnt $r) records"

    foreach ($p in '/api/v1/students/999999', '/api/v1/equipment/999999', '/api/v1/borrowings/999999', '/api/v1/students/999999/borrowings', '/api/v1/equipment/999999/borrowings') {
        $r = Call GET $p
        Check "GET $p (unknown id)" $r '404 with { code, message }' ($r.Status -eq 404 -and $r.Json.code -eq 'not_found') "HTTP $($r.Status), code=$($r.Json.code)"
    }
    $r = Call GET '/api/v1/nothing-here'
    Check 'GET unknown route' $r '404' ($r.Status -eq 404) "HTTP $($r.Status)"
    $r = Call DELETE '/api/v1/students'
    Check 'DELETE /students (wrong method)' $r '405' ($r.Status -eq 405) "HTTP $($r.Status)"
    $r = Call GET '/api/v1/equipment?available=maybe'
    Check 'GET equipment?available=maybe' $r '400 (malformed boolean)' ($r.Status -eq 400) "HTTP $($r.Status)"
    $r = Call GET '/api/v1/students/abc'
    Check 'GET students/abc' $r '400 (invalid id syntax)' ($r.Status -eq 400) "HTTP $($r.Status)"

    $r = Call GET '/openapi/v1.json'
    $doc = $r.Json
    Check 'GET /openapi/v1.json' $r '200, a JSON document with paths' ($r.Status -eq 200 -and $null -ne $doc -and $null -ne $doc.paths) "HTTP $($r.Status), openapi=$($doc.openapi)"
    if ($r.Status -eq 200) { [IO.File]::WriteAllText((Join-Path $Root 'docs\openapi.json'), $r.Raw, $Utf8) }
    $ops = @(
        @('get', '/api/v1/equipment', 'API-01'), @('post', '/api/v1/equipment', 'API-08'), @('get', '/api/v1/equipment/{id}', 'API-07'),
        @('put', '/api/v1/equipment/{id}', 'API-09'), @('get', '/api/v1/equipment/{id}/borrowings', 'API-16'),
        @('get', '/api/v1/students', 'API-02'), @('post', '/api/v1/students', 'API-04'), @('get', '/api/v1/students/{id}', 'API-03'),
        @('put', '/api/v1/students/{id}', 'API-05'), @('patch', '/api/v1/students/{id}/eligibility', 'API-06'),
        @('get', '/api/v1/students/{id}/borrowings', 'API-15'),
        @('get', '/api/v1/borrowings', 'API-14'), @('post', '/api/v1/borrowings', 'API-10'), @('get', '/api/v1/borrowings/{id}', 'API-13'),
        @('post', '/api/v1/borrowings/{id}/return', 'API-12'), @('post', '/api/v1/checkout-requests', 'API-11'))
    foreach ($o in $ops) {
        $pathProp = if ($doc -and $doc.paths) { $doc.paths.PSObject.Properties[$o[1]] } else { $null }
        $opProp = if ($pathProp) { $pathProp.Value.PSObject.Properties[$o[0]] } else { $null }
        $codes = if ($opProp) { ($opProp.Value.responses.PSObject.Properties.Name | Sort-Object) -join ',' } else { '' }
        Check "OpenAPI documents $($o[2]) $($o[0].ToUpper()) $($o[1])" $null 'operation present with response codes' ($null -ne $opProp -and $codes.Length -gt 0) "present=$($null -ne $opProp), response codes [$codes]"
    }
    Check 'No writes during T01' $null 'database fingerprint unchanged' ($fp -eq (Fingerprint)) "before=$fp after=$(Fingerprint)"
    End-Test
}

# =====================================================================================================
function Run-T02 {
    Begin-Test 'T02' 'Student create / edit / eligibility, uniqueness and history'
    Reset-Data
    $s1 = Sid 'ST-100'; $e1b = $script:B['EQ-001/ST-100']

    $r = Call POST '/api/v1/students' @{ studentNumber = 'ST-500'; fullName = 'Eve Tan'; contact = $null }
    $newId = $r.Json.id
    Check 'POST ST-500 with null contact' $r '201 + Location, eligible by default' ($r.Status -eq 201 -and $r.Location -match '/api/v1/students/\d+' -and $r.Json.isEligible -eq $true -and $null -eq $r.Json.contact) "HTTP $($r.Status), Location=$($r.Location), eligible=$($r.Json.isEligible)"
    $g = Call GET $r.Location
    Check 'GET the Location' $g '200, same student' ($g.Status -eq 200 -and $g.Json.studentNumber -eq 'ST-500') "HTTP $($g.Status), $($g.Json.studentNumber)"
    $r = Call PUT "/api/v1/students/$newId" @{ studentNumber = 'ST-500'; fullName = 'Eve Tan-Lopez'; contact = '0917-555-0100' }
    Check 'PUT changed name and contact' $r '200 with updated values' ($r.Status -eq 200 -and $r.Json.fullName -eq 'Eve Tan-Lopez' -and $r.Json.contact -eq '0917-555-0100') "HTTP $($r.Status), $($r.Json.fullName), $($r.Json.contact)"
    $row = Sql "SELECT ""Name""||'|'||coalesce(""Contact"",'') FROM ""Students"" WHERE ""StudentNumber""='ST-500';"
    Check 'PostgreSQL: edit persisted on the same row' $null 'Eve Tan-Lopez|0917-555-0100' ($row -eq 'Eve Tan-Lopez|0917-555-0100') "row=$row"
    $dups = Sql "SELECT count(*) FROM ""Students"" WHERE lower(""StudentNumber"")='st-500';"
    Check 'PostgreSQL: exactly one ST-500' $null '1' ($dups -eq '1') "count=$dups"

    $mid = Fingerprint
    $r = Call POST '/api/v1/students' @{ studentNumber = 'ST-501'; fullName = '   '; contact = $null }
    Check 'POST blank name' $r '400' ($r.Status -eq 400) "HTTP $($r.Status), code=$($r.Json.code)"
    $r = Call POST '/api/v1/students' @{ studentNumber = ' st-100 '; fullName = 'Duplicate Ada'; contact = $null }
    Check 'POST duplicate " st-100 " (case/whitespace)' $r '409' ($r.Status -eq 409) "HTTP $($r.Status), code=$($r.Json.code)"
    Check 'PostgreSQL: rejected requests added nothing' $null 'fingerprint unchanged' ($mid -eq (Fingerprint)) 'compared before/after'

    $r = Call PATCH "/api/v1/students/$s1/eligibility" @{ isEligible = $false }
    Check 'PATCH restrict S1' $r '200, isEligible=false' ($r.Status -eq 200 -and $r.Json.isEligible -eq $false) "HTTP $($r.Status), eligible=$($r.Json.isEligible)"
    $s1Flag = Sql 'SELECT "IsActive" FROM "Students" WHERE "StudentNumber"=''ST-100'';'
    $s1Active = ActiveOf 'ST-100'
    Check 'PostgreSQL: S1 restricted, active loan kept' $null 'IsActive=f, 1 active loan' ($s1Flag -eq 'f' -and $s1Active -eq '1') "IsActive=$s1Flag, active=$s1Active"
    $r = Call POST '/api/v1/borrowings' @{ studentId = $s1; equipmentId = (Eid 'EQ-002'); expectedReturnDate = $Due }
    Check 'POST issue to restricted S1' $r '409' ($r.Status -eq 409) "HTTP $($r.Status), code=$($r.Json.code)"
    $r = Call POST "/api/v1/borrowings/$e1b/return" @{}
    Check 'Return S1 existing loan while restricted' $r '200, Returned' ($r.Status -eq 200 -and $r.Json.status -eq 'Returned') "HTTP $($r.Status), $($r.Json.status)"
    $r = Call PATCH "/api/v1/students/$s1/eligibility" @{ isEligible = $true }
    Check 'PATCH permit S1' $r '200, isEligible=true' ($r.Status -eq 200 -and $r.Json.isEligible -eq $true) "HTTP $($r.Status)"
    $r = Call POST '/api/v1/borrowings' @{ studentId = $s1; equipmentId = (Eid 'EQ-002'); expectedReturnDate = $Due }
    Check 'POST valid issue after permitting' $r '201' ($r.Status -eq 201) "HTTP $($r.Status)"
    $before = Fingerprint
    $r = Call PATCH "/api/v1/students/$s1/eligibility" @{ isEligible = $true }
    Check 'PATCH same eligibility again (no-op)' $r '200, nothing changes' ($r.Status -eq 200 -and $before -eq (Fingerprint)) "HTTP $($r.Status), fingerprint unchanged=$($before -eq (Fingerprint))"
    Check 'PostgreSQL: S1 history preserved' $null '3 records for ST-100 (EQ-001 returned, EQ-003 returned, EQ-002 active)' ((AllOf 'ST-100') -eq '3') "count=$(AllOf 'ST-100')"
    End-Test
}

# =====================================================================================================
function Run-T03 {
    Begin-Test 'T03' 'Equipment create / edit, uniqueness and protected state'
    Reset-Data
    $e1 = Eid 'EQ-001'; $e2 = Eid 'EQ-002'

    $r = Call POST '/api/v1/equipment' @{ equipmentCode = 'EQ-008'; name = 'Monitor'; description = $null }
    $newId = $r.Json.id
    Check 'POST EQ-008 with null description' $r '201 + Location, available' ($r.Status -eq 201 -and $r.Location -match '/api/v1/equipment/\d+' -and $r.Json.isAvailable -eq $true) "HTTP $($r.Status), Location=$($r.Location), available=$($r.Json.isAvailable)"
    $g = Call GET $r.Location
    Check 'GET the Location' $g '200, EQ-008' ($g.Status -eq 200 -and $g.Json.equipmentCode -eq 'EQ-008') "HTTP $($g.Status)"
    $r = Call PUT "/api/v1/equipment/$newId" @{ equipmentCode = 'EQ-008'; name = 'Monitor 27in'; description = $null }
    Check 'PUT edited name' $r '200 with new name' ($r.Status -eq 200 -and $r.Json.name -eq 'Monitor 27in') "HTTP $($r.Status), $($r.Json.name)"
    $newRows = Sql 'SELECT count(*) FROM "Equipment" WHERE "Identifier"=''EQ-008'';'
    $newAvail = Avail 'EQ-008'
    $newActive = ActiveOfItem 'EQ-008'
    Check 'PostgreSQL: one EQ-008, available, no active borrowing' $null '1 row, IsAvailable=t, 0 active' ($newRows -eq '1' -and $newAvail -eq 't' -and $newActive -eq '0') "rows=$newRows, available=$newAvail, active=$newActive"

    $r = Call PUT "/api/v1/equipment/$e1" @{ equipmentCode = 'EQ-001'; name = 'Camera'; description = 'Mirrorless body' }
    Check 'PUT E1 descriptive change' $r '200, still unavailable' ($r.Status -eq 200 -and $r.Json.description -eq 'Mirrorless body' -and $r.Json.isAvailable -eq $false) "HTTP $($r.Status), available=$($r.Json.isAvailable)"
    $e1Avail = Avail 'EQ-001'
    $e1Active = ActiveOfItem 'EQ-001'
    Check 'PostgreSQL: E1 unavailable with its active borrowing' $null 'IsAvailable=f, 1 active' ($e1Avail -eq 'f' -and $e1Active -eq '1') "available=$e1Avail, active=$e1Active"

    $mid = Fingerprint
    $r = Call PUT "/api/v1/equipment/$e1" @{ equipmentCode = 'EQ-001'; name = ' '; description = $null }
    Check 'PUT blank name' $r '400' ($r.Status -eq 400) "HTTP $($r.Status)"
    $r = Call PUT "/api/v1/equipment/$e2" @{ equipmentCode = ' eq-001 '; name = 'Laptop'; description = $null }
    Check 'PUT duplicate " eq-001 "' $r '409' ($r.Status -eq 409) "HTTP $($r.Status), code=$($r.Json.code)"
    $r = Call PUT "/api/v1/equipment/$e1" @{ equipmentCode = 'EQ-001'; name = 'Camera'; description = 'x'; isAvailable = $true }
    Check 'PUT with isAvailable in the body' $r '400 (protected field)' ($r.Status -eq 400) "HTTP $($r.Status), code=$($r.Json.code)"
    $unchanged = ($mid -eq (Fingerprint))
    $stillBusy = (Avail 'EQ-001')
    Check 'PostgreSQL: rejected edits changed nothing' $null 'fingerprint unchanged; E1 still unavailable, description kept' ($unchanged -and $stillBusy -eq 'f') "unchanged=$unchanged, E1 available=$stillBusy"
    End-Test
}

# =====================================================================================================
function Run-T04 {
    Begin-Test 'T04' 'Single issue and return: validation and persistence (clock fixed to 2026-11-10)'
    Reset-Data
    $s4 = Sid 'ST-400'; $e2 = Eid 'EQ-002'

    $r = Call POST '/api/v1/borrowings' @{ studentId = $s4; equipmentId = $e2; expectedReturnDate = $Due }
    $bid = $r.Json.id
    Check 'POST issue S4 / E2 due 2026-11-12' $r '201, Active, borrowedDate 2026-11-10, Location' ($r.Status -eq 201 -and $r.Json.status -eq 'Active' -and $r.Json.borrowedDate -eq '2026-11-10' -and $r.Location -match '/api/v1/borrowings/\d+') "HTTP $($r.Status), $($r.Json.status), borrowed=$($r.Json.borrowedDate)"
    $g = Call GET $r.Location
    Check 'GET the Location' $g '200, Active' ($g.Status -eq 200 -and $g.Json.status -eq 'Active') "HTTP $($g.Status)"
    $s4Active = ActiveOf 'ST-400'
    $e2Now = Avail 'EQ-002'
    Check 'PostgreSQL: one active row, E2 unavailable' $null '1 active (ST-400/EQ-002), IsAvailable=f' ($s4Active -eq '1' -and $e2Now -eq 'f') "active=$s4Active, available=$e2Now"

    $fp = Fingerprint
    $r = Call POST '/api/v1/borrowings' @{ studentId = (Sid 'ST-200'); equipmentId = (Eid 'EQ-006'); expectedReturnDate = $Due }
    Check 'Reject ineligible student S2' $r '409' ($r.Status -eq 409) "HTTP $($r.Status), code=$($r.Json.code)"
    $r = Call POST '/api/v1/borrowings' @{ studentId = $s4; equipmentId = (Eid 'EQ-001'); expectedReturnDate = $Due }
    Check 'Reject unavailable item E1' $r '409' ($r.Status -eq 409) "HTTP $($r.Status), code=$($r.Json.code)"
    $r = Call POST '/api/v1/borrowings' @{ studentId = 999999; equipmentId = (Eid 'EQ-006'); expectedReturnDate = $Due }
    Check 'Reject missing student id' $r '404' ($r.Status -eq 404) "HTTP $($r.Status), code=$($r.Json.code)"
    $r = Call POST '/api/v1/borrowings' @{ studentId = $s4; equipmentId = 999999; expectedReturnDate = $Due }
    Check 'Reject missing equipment id' $r '404' ($r.Status -eq 404) "HTTP $($r.Status), code=$($r.Json.code)"
    $r = Call POST '/api/v1/borrowings' @{ studentId = $s4; equipmentId = (Eid 'EQ-006'); expectedReturnDate = '2026-11-10' }
    Check 'Reject return date equal to checkout date' $r '400' ($r.Status -eq 400) "HTTP $($r.Status), code=$($r.Json.code)"
    $r = Call POST '/api/v1/borrowings' @{ studentId = $s4; equipmentId = (Eid 'EQ-006'); expectedReturnDate = 'not-a-date' }
    Check 'Reject malformed date' $r '400' ($r.Status -eq 400) "HTTP $($r.Status), code=$($r.Json.code)"
    $r = Call POST '/api/v1/borrowings' @{ studentId = $s4; equipmentId = (Eid 'EQ-006') }
    Check 'Reject missing date' $r '400' ($r.Status -eq 400) "HTTP $($r.Status), code=$($r.Json.code)"
    Check 'PostgreSQL: rejected attempts wrote nothing' $null 'fingerprint unchanged' ($fp -eq (Fingerprint)) 'compared before/after'

    $r = Call POST "/api/v1/borrowings/$bid/return" @{}
    Check 'Return the created borrowing' $r '200, Returned, returnedDate 2026-11-10' ($r.Status -eq 200 -and $r.Json.status -eq 'Returned' -and $r.Json.returnedDate -eq '2026-11-10') "HTTP $($r.Status), $($r.Json.status), returned=$($r.Json.returnedDate)"
    $g = Call GET "/api/v1/borrowings/$bid"
    Check 'GET it again' $g '200, Returned' ($g.Status -eq 200 -and $g.Json.status -eq 'Returned') "HTTP $($g.Status), $($g.Json.status)"
    $fp = Fingerprint
    $r = Call POST "/api/v1/borrowings/$bid/return" @{}
    Check 'Repeat return' $r '409, no change' ($r.Status -eq 409 -and $fp -eq (Fingerprint)) "HTTP $($r.Status), unchanged=$($fp -eq (Fingerprint))"
    $retRow = Sql "SELECT ""Status""||'|'||""ReturnDate"" FROM ""Borrowings"" WHERE ""Id""=$bid;"
    $e2Free = Avail 'EQ-002'
    Check 'PostgreSQL: Returned with date, E2 available again' $null 'Returned, E2 available' ($retRow -eq '1|2026-11-10' -and $e2Free -eq 't') "row=$retRow, E2 available=$e2Free"

    Stop-Api
    $up = Start-Api
    $g = Call GET "/api/v1/borrowings/$bid"
    Check 'Restart the API, read the record again' $g '200, still Returned' ($up -and $g.Status -eq 200 -and $g.Json.status -eq 'Returned') "restarted=$up, HTTP $($g.Status), $($g.Json.status)"
    End-Test
}

# =====================================================================================================
function Co($Student, $Items, [string]$Date = $Due) {
    Call POST '/api/v1/checkout-requests' @{ studentId = $Student; equipmentIds = @($Items); expectedReturnDate = $Date }
}

function Run-T05 {
    Begin-Test 'T05' 'Multi-item checkout: success, limit boundary, invalid requests, atomic rollback'
    Reset-Data
    $e2 = Eid 'EQ-002'; $e6 = Eid 'EQ-006'; $e1 = Eid 'EQ-001'

    $r = Co (Sid 'ST-400') @($e2, $e6)
    Check '1. Checkout S4 with E2 + E6' $r '201, two borrowings' ($r.Status -eq 201 -and @($r.Json.borrowings).Count -eq 2) "HTTP $($r.Status), $(@($r.Json.borrowings).Count) borrowings"
    Check '1. PostgreSQL: both rows and both availability changes' $null 'S4 has 2 active; E2 and E6 unavailable' ((ActiveOf 'ST-400') -eq '2' -and (Avail 'EQ-002') -eq 'f' -and (Avail 'EQ-006') -eq 'f') "active=$(ActiveOf 'ST-400'), E2=$(Avail 'EQ-002'), E6=$(Avail 'EQ-006')"

    Reset-Data
    $r = Call POST '/api/v1/borrowings' @{ studentId = (Sid 'ST-300'); equipmentId = (Eid 'EQ-002'); expectedReturnDate = $Due }
    Check '2a. S3 (2 active) + one item via API-10 = exactly 3' $r '201' ($r.Status -eq 201 -and (ActiveOf 'ST-300') -eq '3') "HTTP $($r.Status), S3 active=$(ActiveOf 'ST-300')"

    Reset-Data
    $r = Co (Sid 'ST-100') @((Eid 'EQ-002'), (Eid 'EQ-006'))
    Check '2b. S1 (1 active) + E2/E6 via API-11 = exactly 3' $r '201, two borrowings' ($r.Status -eq 201 -and @($r.Json.borrowings).Count -eq 2 -and (ActiveOf 'ST-100') -eq '3') "HTTP $($r.Status), S1 active=$(ActiveOf 'ST-100')"

    Reset-Data
    $fp = Fingerprint
    $r = Co (Sid 'ST-300') @((Eid 'EQ-002'), (Eid 'EQ-006'))
    Check '2c. S3 (2 active) + E2/E6 = over the limit' $r '409, nothing written' ($r.Status -eq 409 -and $fp -eq (Fingerprint) -and (ActiveOf 'ST-300') -eq '2') "HTTP $($r.Status), code=$($r.Json.code), S3 active=$(ActiveOf 'ST-300')"

    Reset-Data
    $fp = Fingerprint
    $s4 = Sid 'ST-400'; $e2 = Eid 'EQ-002'; $e6 = Eid 'EQ-006'; $e1 = Eid 'EQ-001'
    $r = Co $s4 @($e2, $e2)
    Check '3. Duplicate items' $r '400' ($r.Status -eq 400 -and $fp -eq (Fingerprint)) "HTTP $($r.Status), unchanged=$($fp -eq (Fingerprint))"
    $r = Co $s4 @($e2)
    Check '3. Only one item' $r '400' ($r.Status -eq 400 -and $fp -eq (Fingerprint)) "HTTP $($r.Status), unchanged=$($fp -eq (Fingerprint))"
    $r = Co $s4 @($e1, $e2)
    Check '3. Unavailable item (E1) + E2' $r '409' ($r.Status -eq 409 -and $fp -eq (Fingerprint)) "HTTP $($r.Status), unchanged=$($fp -eq (Fingerprint))"
    $r = Co (Sid 'ST-200') @($e2, $e6)
    Check '3. Ineligible student S2' $r '409' ($r.Status -eq 409 -and $fp -eq (Fingerprint)) "HTTP $($r.Status), unchanged=$($fp -eq (Fingerprint))"
    $r = Co $s4 @($e2, 999999)
    Check '3. Missing equipment id' $r '404' ($r.Status -eq 404 -and $fp -eq (Fingerprint)) "HTTP $($r.Status), unchanged=$($fp -eq (Fingerprint))"
    $r = Co 999999 @($e2, $e6)
    Check '3. Missing student id' $r '404' ($r.Status -eq 404 -and $fp -eq (Fingerprint)) "HTTP $($r.Status), unchanged=$($fp -eq (Fingerprint))"
    $r = Co $s4 @($e2, $e6) '2026-11-10'
    Check '3. Return date equal to checkout date' $r '400' ($r.Status -eq 400 -and $fp -eq (Fingerprint)) "HTTP $($r.Status), unchanged=$($fp -eq (Fingerprint))"
    $r = Co $s4 @($e2, $e6) 'not-a-date'
    Check '3. Malformed date' $r '400' ($r.Status -eq 400 -and $fp -eq (Fingerprint)) "HTTP $($r.Status), unchanged=$($fp -eq (Fingerprint))"

    # 4. injected failure inside the transaction
    Reset-Data
    $fp1 = Fingerprint
    Stop-Api
    $env:Fault__Mode = 'AfterWriteBeforeCommit'
    $up = Start-Api
    $r = Co $s4 @($e2, $e6)
    $body = $r.Raw
    $fp2 = Fingerprint
    $log = (Read-Log $script:ApiOut) + (Read-Log $script:ApiErr)
    Check '4. Checkout with a failure injected before COMMIT' $r '500 with a safe { code, message } body' ($up -and $r.Status -eq 500 -and $r.Json.code -eq 'server_error' -and $body -notmatch 'Exception|StackTrace| at EquiBorrow|Password') "API up=$up, HTTP $($r.Status), code=$($r.Json.code)"
    Check '4. PostgreSQL after the failure (fresh connection)' $null 'fingerprint identical to before: 0 new rows, E2 and E6 still available' ($fp1 -eq $fp2 -and (Avail 'EQ-002') -eq 't' -and (Avail 'EQ-006') -eq 't' -and (ActiveOf 'ST-400') -eq '0') "unchanged=$($fp1 -eq $fp2), E2=$(Avail 'EQ-002'), E6=$(Avail 'EQ-006'), S4 active=$(ActiveOf 'ST-400')"
    $insertLogged = [bool]($log -match 'INSERT INTO "Borrowings"')
    $faultLogged = [bool]($log -match 'FAULT INJECTION')
    Check '4. Failure point documented in the API log' $null 'INSERT sent inside the transaction, then the injected failure' ($insertLogged -and $faultLogged) "INSERT logged=$insertLogged, fault logged=$faultLogged"
    Note "Failure point: the INSERT INTO ""Borrowings"" and UPDATE ""Equipment"" commands were sent inside the open transaction; the injected failure fires in FaultInjectionInterceptor just before COMMIT, so PostgreSQL rolls the whole transaction back. Log: $(Split-Path $script:ApiOut -Leaf), $(Split-Path $script:ApiErr -Leaf)."

    Stop-Api
    Remove-Item Env:Fault__Mode -ErrorAction SilentlyContinue
    $up = Start-Api
    $r = Co $s4 @($e2, $e6)
    Check '4. Recovery: same request after removing the fault' $r '201, two borrowings persisted' ($up -and $r.Status -eq 201 -and (ActiveOf 'ST-400') -eq '2') "API up=$up, HTTP $($r.Status), S4 active=$(ActiveOf 'ST-400')"
    Note 'Not run: connection lost exactly during COMMIT (unknown outcome) cannot be forced safely here. The code path is EfUnitOfWork.CommitAsync -> CommitOutcomeUnknownException -> "outcome_unknown" (HTTP 500) and the desktop shows it as an unknown outcome.'
    End-Test
}

# =====================================================================================================
function Run-T06 {
    Begin-Test 'T06' 'Histories, search, filters, sorting and empty results'
    Reset-Data
    $fp = Fingerprint

    $r = Call GET "/api/v1/students/$(Sid 'ST-100')/borrowings"
    Check 'S1 history' $r '2 records, all ST-100' ($r.Status -eq 200 -and (Cnt $r) -eq 2 -and @(@($r.Json) | Where-Object { $_.studentNumber -ne 'ST-100' }).Count -eq 0) "HTTP $($r.Status), $(Cnt $r) records"
    $r = Call GET "/api/v1/students/$(Sid 'ST-400')/borrowings"
    Check 'S4 history' $r '[]' ($r.Status -eq 200 -and $r.Raw.Trim() -eq '[]') "body=$($r.Raw.Trim())"
    $r = Call GET "/api/v1/equipment/$(Eid 'EQ-001')/borrowings"
    Check 'E1 history' $r '1 Active record, ST-100' ($r.Status -eq 200 -and (Cnt $r) -eq 1 -and @($r.Json)[0].studentNumber -eq 'ST-100') "HTTP $($r.Status), $(Cnt $r) records"
    $r = Call GET "/api/v1/equipment/$(Eid 'EQ-003')/borrowings"
    Check 'E3 history' $r '1 Returned record, returnedDate 2026-11-08' ($r.Status -eq 200 -and (Cnt $r) -eq 1 -and @($r.Json)[0].returnedDate -eq '2026-11-08') "HTTP $($r.Status), $(Cnt $r) records"
    $r = Call GET '/api/v1/students/999999/borrowings'
    Check 'Unknown student history' $r '404' ($r.Status -eq 404) "HTTP $($r.Status)"
    $r = Call GET '/api/v1/equipment/999999/borrowings'
    Check 'Unknown equipment history' $r '404' ($r.Status -eq 404) "HTTP $($r.Status)"

    $r = Call GET '/api/v1/borrowings?search=ADA'
    Check 'search=ADA (mixed-case partial student name)' $r '2 records, all ST-100' ($r.Status -eq 200 -and (Cnt $r) -eq 2 -and @(@($r.Json) | Where-Object { $_.studentNumber -ne 'ST-100' }).Count -eq 0) "HTTP $($r.Status), $(Cnt $r) records"
    $r = Call GET '/api/v1/borrowings?search=st-300'
    Check 'search=st-300 (student number)' $r '2 records' ($r.Status -eq 200 -and (Cnt $r) -eq 2) "HTTP $($r.Status), $(Cnt $r) records"
    $r = Call GET '/api/v1/borrowings?search=cam'
    Check 'search=cam (equipment name)' $r 'EQ-001 only' ($r.Status -eq 200 -and (Codes $r) -eq 'EQ-001') "HTTP $($r.Status), [$(Codes $r)]"
    $r = Call GET '/api/v1/borrowings?search=%20tablet%20'
    Check 'search with surrounding spaces is trimmed' $r 'EQ-004 only' ($r.Status -eq 200 -and (Codes $r) -eq 'EQ-004') "HTTP $($r.Status), [$(Codes $r)]"

    $r = Call GET '/api/v1/borrowings?status=Active'
    Check 'status=Active' $r '3 records' ($r.Status -eq 200 -and (Cnt $r) -eq 3) "$(Cnt $r) records"
    $r = Call GET '/api/v1/borrowings?status=Returned'
    Check 'status=Returned' $r '1 record (EQ-003)' ($r.Status -eq 200 -and (Cnt $r) -eq 1 -and (Codes $r) -eq 'EQ-003') "[$(Codes $r)]"
    $r = Call GET '/api/v1/borrowings?status=All'
    Check 'status=All' $r '4 records' ($r.Status -eq 200 -and (Cnt $r) -eq 4) "$(Cnt $r) records"

    $r = Call GET '/api/v1/borrowings?sort=borrowedDate&direction=asc'
    Check 'sort borrowedDate asc' $r 'EQ-001,EQ-003,EQ-004,EQ-005 (tie broken by id)' ((Codes $r) -eq 'EQ-001,EQ-003,EQ-004,EQ-005') "[$(Codes $r)]"
    $r = Call GET '/api/v1/borrowings?sort=borrowedDate&direction=desc'
    Check 'sort borrowedDate desc' $r 'EQ-004,EQ-005,EQ-003,EQ-001' ((Codes $r) -eq 'EQ-004,EQ-005,EQ-003,EQ-001') "[$(Codes $r)]"
    $r = Call GET '/api/v1/borrowings?sort=expectedReturnDate&direction=asc'
    Check 'sort expectedReturnDate asc' $r 'EQ-001,EQ-003,EQ-004,EQ-005' ((Codes $r) -eq 'EQ-001,EQ-003,EQ-004,EQ-005') "[$(Codes $r)]"
    $r = Call GET '/api/v1/borrowings?sort=expectedReturnDate&direction=desc'
    Check 'sort expectedReturnDate desc' $r 'EQ-003,EQ-004,EQ-005,EQ-001' ((Codes $r) -eq 'EQ-003,EQ-004,EQ-005,EQ-001') "[$(Codes $r)]"

    $r = Call GET '/api/v1/borrowings?search=ST-300&status=Active&sort=expectedReturnDate&direction=desc'
    Check 'combined: search + status + sort' $r 'EQ-004,EQ-005' ((Codes $r) -eq 'EQ-004,EQ-005') "[$(Codes $r)]"
    $r = Call GET '/api/v1/borrowings?search=ada&status=Returned'
    Check 'combined: search + status' $r 'EQ-003' ((Codes $r) -eq 'EQ-003') "[$(Codes $r)]"
    $r = Call GET '/api/v1/borrowings'
    Check 'reset (no criteria) = defaults All, borrowedDate, asc' $r '4 records in default order' ((Cnt $r) -eq 4 -and (Codes $r) -eq 'EQ-001,EQ-003,EQ-004,EQ-005') "$(Cnt $r) records [$(Codes $r)]"

    $r = Call GET '/api/v1/borrowings?search=zzzz'
    Check 'no matches' $r '200 and []' ($r.Status -eq 200 -and $r.Raw.Trim() -eq '[]') "HTTP $($r.Status), body=$($r.Raw.Trim())"
    $r = Call GET '/api/v1/borrowings?status=lost'
    Check 'unsupported status' $r '400' ($r.Status -eq 400) "HTTP $($r.Status)"
    $r = Call GET '/api/v1/borrowings?sort=colour'
    Check 'unsupported sort' $r '400' ($r.Status -eq 400) "HTTP $($r.Status)"
    $r = Call GET '/api/v1/borrowings?direction=sideways'
    Check 'unsupported direction' $r '400' ($r.Status -eq 400) "HTTP $($r.Status)"
    Check 'No writes during T06' $null 'database fingerprint unchanged' ($fp -eq (Fingerprint)) 'compared before/after'
    End-Test
}

# =====================================================================================================
function Run-T08 {
    Begin-Test 'T08' 'Unreachable API vs server/database error, recovery and restart (API side)'
    Reset-Data
    $fp = Fingerprint
    $pw = $env:PGPASSWORD

    Stop-Api
    $r = Call GET '/api/v1/equipment'
    Check '1. API stopped: request' $r 'no HTTP response (transport failure, curl exit 7)' ($r.Status -eq 0 -and $r.CurlExit -ne 0) "no HTTP status, curl exit code $($r.CurlExit)"

    $env:ConnectionStrings__EquiBorrow = 'Host=localhost;Port=5432;Database=' + $DbName + ';Username=postgres;Password=not-the-real-password'
    $up = Start-Api
    $r = Call GET '/api/v1/equipment'
    Check '2. API up, database connection invalid: read' $r '500 with a safe { code, message }' ($up -and $r.Status -eq 500 -and $r.Json.code -eq 'server_error' -and $r.Raw -notmatch 'Exception|StackTrace|Npgsql|Password|password') "API up=$up, HTTP $($r.Status), code=$($r.Json.code)"
    $r = Call POST '/api/v1/students' @{ studentNumber = 'ST-900'; fullName = 'Should Not Exist'; contact = $null }
    Check '2. API up, database connection invalid: write' $r '500, safe body, nothing saved' ($r.Status -eq 500 -and $r.Raw -notmatch 'Exception|StackTrace|Npgsql|Password|password') "HTTP $($r.Status), code=$($r.Json.code)"
    $log = (Read-Log $script:ApiOut) + (Read-Log $script:ApiErr)
    Check '2. API logs contain no credentials' $null 'real password not present in the API logs' (-not $pw -or -not $log.Contains($pw)) 'searched stdout and stderr logs'

    Stop-Api
    $env:ConnectionStrings__EquiBorrow = $GoodConnection
    $up = Start-Api
    $r = Call GET '/api/v1/equipment'
    Check '3. Configuration restored: read' $r '200, 7 items' ($up -and $r.Status -eq 200 -and (Cnt $r) -eq 7) "API up=$up, HTTP $($r.Status), $(Cnt $r) items"
    Check '3. PostgreSQL: failed write left nothing, earlier data intact' $null 'fingerprint identical to the start of T08' ($fp -eq (Fingerprint)) 'compared with the fingerprint taken before the outage'
    Stop-Api
    $up = Start-Api
    $r = Call GET '/api/v1/students'
    Check '3. Restart processes, read prior saved data' $r '200, 4 students' ($up -and $r.Status -eq 200 -and (Cnt $r) -eq 4) "restarted=$up, HTTP $($r.Status), $(Cnt $r) students"
    Note 'Desktop side of T08 (UI shows "cannot reach" vs "server reported an error") is a manual step: see docs/test-execution-record.md.'
    End-Test
}

# =====================================================================================================
Write-Host 'Building the API...' -ForegroundColor Cyan
& dotnet build $ApiProj -v q --nologo | Out-Null
if ($LASTEXITCODE -ne 0) { throw 'Build failed. Stop any running API, run "dotnet build EquiBorrow.slnx" and fix the errors first.' }
New-Item -ItemType Directory -Force $EvidenceDir | Out-Null

try {
    if (-not (Start-Api)) { throw "The API did not start. See the newest docs\evidence\api-*.err.log" }
    foreach ($t in $Tests) {
        $fn = "Run-$t"
        if (-not (Get-Command $fn -ErrorAction SilentlyContinue)) { Write-Warning "No runner for $t"; continue }
        try { & $fn }
        catch {
            if (-not $script:Cur) { Begin-Test $t 'runner error' }
            Check 'Runner error (not a test verdict)' $null 'no exception' $false $_.Exception.Message
            End-Test
        }
    }
}
finally {
    Stop-Api
    Remove-Item Env:Fault__Mode -ErrorAction SilentlyContinue
    $env:ConnectionStrings__EquiBorrow = $GoodConnection
}

Write-Host "`nRunning the xUnit PostgreSQL integration suite in its own disposable database..." -ForegroundColor Cyan
& dotnet test (Join-Path $Root 'EquiBorrow.slnx')
if ($LASTEXITCODE -ne 0) { throw 'The xUnit integration suite failed. Its fixture drops only its uniquely named temporary database.' }

$sb = New-Object System.Text.StringBuilder
[void]$sb.AppendLine('# Lab 5 - automated test summary')
[void]$sb.AppendLine('')
[void]$sb.AppendLine("Run: $(Get-Date -Format 'yyyy-MM-dd HH:mm:ss'), database '$DbName', server clock '$($env:Clock__FixedDate)'.")
[void]$sb.AppendLine('')
[void]$sb.AppendLine('| Test | Title | Steps | Failed | Result | Evidence |')
[void]$sb.AppendLine('|------|-------|-------|--------|--------|----------|')
foreach ($d in $script:Done) {
    $res = if ($d.Failed -eq 0) { 'PASS' } else { 'FAIL' }
    [void]$sb.AppendLine("| $($d.Id) | $($d.Title) | $($d.Steps) | $($d.Failed) | $res | [$($d.Id).md]($($d.Id).md) |")
}
[IO.File]::WriteAllText((Join-Path $EvidenceDir 'summary.md'), $sb.ToString(), $Utf8)
Write-Host "`nSummary:" -ForegroundColor Cyan
$script:Done | Format-Table Id, Steps, Failed -AutoSize
Write-Host "Evidence written to docs\evidence" -ForegroundColor Cyan
