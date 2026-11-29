<# Switches the desktop project to the HTTP client. Run once from the repo root; safe to run twice. #>
$root = (Get-Location).Path
$utf8 = New-Object System.Text.UTF8Encoding($false)
if (-not (Test-Path (Join-Path $root 'src\EquiBorrow.UI'))) { throw 'Run this from the repository root.' }

# 1. UI project: no reference to Infrastructure any more (EF Core / Npgsql must not reach the desktop)
$proj = Join-Path $root 'src\EquiBorrow.UI\EquiBorrow.UI.csproj'
$text = [IO.File]::ReadAllText($proj)
$pattern = '(?m)^[ \t]*<ProjectReference Include="\.\.\\EquiBorrow\.Infrastructure\\EquiBorrow\.Infrastructure\.csproj"\s*/>[ \t]*\r?\n'
if ([regex]::IsMatch($text, $pattern)) {
    $text = [regex]::Replace($text, $pattern, '')
    [IO.File]::WriteAllText($proj, $text, $utf8)
    Write-Host 'csproj: Infrastructure reference removed.'
} else { Write-Host 'csproj: Infrastructure reference already gone.' }

# 2. Screens now use the HTTP versions of the services (same class names)
$changed = 0
$files = Get-ChildItem (Join-Path $root 'src\EquiBorrow.UI') -Recurse -Filter *.cs |
    Where-Object { $_.FullName -notmatch '\\(obj|bin|Api)\\' -and $_.Name -ne 'Program.cs' }
foreach ($f in $files) {
    $c = [IO.File]::ReadAllText($f.FullName)
    if ($c.Contains('using EquiBorrow.Application.Services;')) {
        [IO.File]::WriteAllText($f.FullName, $c.Replace('using EquiBorrow.Application.Services;', 'using EquiBorrow.UI.Api;'), $utf8)
        $changed++
        Write-Host "using switched: $($f.Name)"
    }
}
Write-Host "Files switched: $changed (expected 5 on the first run, 0 on a repeat)."

# 3. Boundary check: nothing database-related may remain in the desktop project
$bad = Get-ChildItem (Join-Path $root 'src\EquiBorrow.UI') -Recurse -Include *.cs, *.csproj, *.axaml, *.json |
    Where-Object { $_.FullName -notmatch '\\(obj|bin)\\' } |
    Select-String -Pattern 'EquiBorrow\.Infrastructure|EntityFrameworkCore|Npgsql|DbContext|Host=localhost'
if ($bad) { Write-Warning 'Database-related text still found in the desktop project:'; $bad | ForEach-Object { "  $($_.Path):$($_.LineNumber): $($_.Line.Trim())" } }
else { Write-Host 'Boundary check passed: no EF Core, Npgsql, DbContext, Infrastructure reference or connection string in the desktop project.' }

# 4. README pointer (once)
$readme = Join-Path $root 'README.md'
if ((Test-Path $readme) -and -not (Select-String -Path $readme -Pattern 'docs/LAB5.md' -Quiet)) {
    Add-Content -Path $readme -Value "`r`n## Laboratory Activity 5 - REST API and desktop client`r`nSetup, endpoints, tests, architecture decisions and the baseline record: see [docs/LAB5.md](docs/LAB5.md).`r`n"
    Write-Host 'README.md: Lab 5 pointer added.'
}
