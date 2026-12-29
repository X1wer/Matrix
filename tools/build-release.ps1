# SPDX-FileCopyrightText: 2026 Mátrix contributors
# SPDX-License-Identifier: GPL-3.0-or-later
#
# Builds a release: checks and tests, the single-file program (self-contained: nothing else to install), the portable
# ZIP (one top folder "Matrix" with the program and the licences, "/" separators) and SHA256SUMS.
#
#   powershell -ExecutionPolicy Bypass -File tools/build-release.ps1 [-SkipTests] [-Trial]
#
# A release is made of what is committed, and nothing else. With -Trial it takes the files as they are; the ZIP then says in its
# name that it is not a release, and goes into artifacts/trial instead of dist.
param([switch]$SkipTests, [switch]$Trial)
$ErrorActionPreference = 'Stop'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_NOLOGO = '1'
$root = Split-Path $PSScriptRoot -Parent
Set-Location $root
Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem

[xml]$props = Get-Content (Join-Path $root 'Directory.Build.props')
$version = $props.Project.PropertyGroup.Version | Select-Object -First 1
if (-not $version) { throw 'Version not found in Directory.Build.props' }
if (-not $Trial) {
    $changed = @(& git status --porcelain)
    if ($LASTEXITCODE -ne 0) { throw 'git status failed' }
    if ($changed) { throw "$($changed.Count) files are not committed: commit them first, or use -Trial for a package to try out" }
    if ((Get-Content (Join-Path $root 'CHANGELOG.md') -Encoding UTF8 | Select-Object -First 5) -join ' ' -notmatch "## $([regex]::Escape($version)) \S+ \d{4}-\d\d-\d\d") { throw "CHANGELOG.md has no date for $version" }
}
$dist = Join-Path $root $(if ($Trial) { 'artifacts\trial' } else { 'dist' })
if (Test-Path $dist) { Remove-Item $dist -Recurse -Force }
New-Item -ItemType Directory $dist | Out-Null

if (-not $SkipTests) {
    & python -X utf8 -I tools/check_strings.py
    if ($LASTEXITCODE -ne 0) { throw 'check_strings.py failed' }
    & python -X utf8 -I tools/check_project.py
    if ($LASTEXITCODE -ne 0) { throw 'check_project.py failed' }
    # What measures time comes after the others: beside them it says more about how busy the computer is.
    & dotnet test Matrix.slnx -c Release -m:4 --nologo --filter 'Category!=Speed&FullyQualifiedName!~Matrix.Tests.SpeedTests'
    if ($LASTEXITCODE -ne 0) { throw 'tests failed' }
    & dotnet test Matrix.slnx -c Release -m:4 --nologo --no-build --filter 'Category=Speed|FullyQualifiedName~Matrix.Tests.SpeedTests'
    if ($LASTEXITCODE -ne 0) { throw 'tests of speed failed' }
}

$rid = 'win-x64'
$out = Join-Path $root "artifacts\publish\$rid"
if (Test-Path $out) { Remove-Item $out -Recurse -Force }
& dotnet publish src/Matrix.App/Matrix.App.csproj -c Release -r $rid -o $out -m:4 --nologo
if ($LASTEXITCODE -ne 0) { throw "publish $rid failed" }
$exe = Join-Path $out 'Matrix.exe'
if (-not (Test-Path $exe)) { throw 'Matrix.exe missing' }
# Everything must be inside the one program file (the native libraries unpack themselves at start).
$extra = Get-ChildItem $out -File | Where-Object { $_.Name -ne 'Matrix.exe' -and $_.Extension -ne '.pdb' }
if ($extra) { throw "unexpected files next to the program: $($extra.Name -join ', ')" }
# The .NET inside is not older than the one asked for (both parts: the runtime and the windows).
[xml]$app = Get-Content (Join-Path $root 'src\Matrix.App\Matrix.App.csproj')
$runtime = $app.Project.PropertyGroup.NewestRuntime | Where-Object { $_ } | Select-Object -First 1
if (-not $runtime) { throw 'NewestRuntime not found in Matrix.App.csproj' }
$config = Get-ChildItem (Join-Path $root 'src\Matrix.App\bin\Release') -Recurse -Filter 'Matrix.runtimeconfig.json' | Where-Object { $_.DirectoryName -like "*\$rid" }
$inside = @((Get-Content $config.FullName -Raw | ConvertFrom-Json).runtimeOptions.includedFrameworks)
if ($inside.Count -lt 2 -or ($inside | Where-Object { [version]$_.version -lt [version]$runtime })) { throw "the program holds another .NET: $($inside | ForEach-Object { $_.name + ' ' + $_.version })" }
# No path of the build machine (it holds the user's name) may be left in the program's own parts.
foreach ($dll in Get-ChildItem (Join-Path $root 'src\*\bin\Release') -Recurse -Filter 'Matrix*.dll') {
    $text = [Text.Encoding]::GetEncoding(28591).GetString([IO.File]::ReadAllBytes($dll.FullName))
    if ($text.Contains($root)) { throw "the path of the build folder is in $($dll.Name)" }
}

$zipName = if ($Trial) { "Matrix-$version-trial.zip" } else { "Matrix-$version-Windows-x64-portable.zip" }
$zipPath = Join-Path $dist $zipName
$zip = [IO.Compression.ZipFile]::Open($zipPath, [IO.Compression.ZipArchiveMode]::Create)
try {
    $entries = [ordered]@{
        'Matrix/Matrix.exe' = $exe
        'Matrix/LICENSE.txt' = (Join-Path $root 'LICENSE')
        'Matrix/THIRD_PARTY_NOTICES.md' = (Join-Path $root 'THIRD_PARTY_NOTICES.md')
        'Matrix/README.md' = (Join-Path $root 'README.md')
        'Matrix/README.en.md' = (Join-Path $root 'README.en.md')
        'Matrix/CHANGELOG.md' = (Join-Path $root 'CHANGELOG.md')
        'Matrix/docs/ARCHITECTURE.md' = (Join-Path $root 'docs/ARCHITECTURE.md')
        'Matrix/docs/DATABASE.md' = (Join-Path $root 'docs/DATABASE.md')
    }
    # What the README leads to: the manual and the notices, in both languages (the program shows the same).
    foreach ($name in 'MANUAL', 'PRIVACY', 'DISCLAIMER') {
        foreach ($end in '.hu.md', '.md') { $entries["Matrix/docs/$name$end"] = Join-Path $root "docs/$name$end" }
    }
    # The licence texts of the bundled components (required next to the program).
    $licenses = Join-Path $root 'licenses'
    if (-not (Get-ChildItem (Join-Path $licenses 'dotnet') -File -ErrorAction SilentlyContinue)) { throw 'licenses/dotnet is missing' }
    foreach ($f in Get-ChildItem $licenses -File -Recurse) {
        $relative = $f.FullName.Substring($licenses.Length + 1).Replace('\', '/')
        $entries["Matrix/licenses/$relative"] = $f.FullName
    }
    foreach ($name in $entries.Keys) {
        if ($name -like 'Matrix/README*') {
            # In the ZIP the licence has an ending, so that it opens with a double click.
            $text = [IO.File]::ReadAllText($entries[$name]).Replace('](LICENSE)', '](LICENSE.txt)')
            $entry = $zip.CreateEntry($name, [IO.Compression.CompressionLevel]::Optimal)
            $writer = New-Object IO.StreamWriter($entry.Open(), (New-Object Text.UTF8Encoding $false))
            try { $writer.Write($text) } finally { $writer.Dispose() }
            continue
        }
        [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, $entries[$name], $name, [IO.Compression.CompressionLevel]::Optimal)
    }
}
finally {
    $zip.Dispose()
}

# Check the ZIP: "/" separators, one top folder, the program inside.
$check = [IO.Compression.ZipFile]::OpenRead($zipPath)
try {
    $names = $check.Entries | ForEach-Object { $_.FullName }
    if ($names | Where-Object { $_ -match '\\' }) { throw 'ZIP entry with a backslash' }
    if ($names | Where-Object { -not $_.StartsWith('Matrix/') }) { throw 'ZIP entry outside the top folder' }
    if (-not ($names -contains 'Matrix/Matrix.exe')) { throw 'program missing from the ZIP' }
    # What the texts lead to has to be there as well.
    foreach ($entry in $check.Entries | Where-Object { $_.FullName -like '*.md' }) {
        $reader = New-Object IO.StreamReader($entry.Open(), [Text.Encoding]::UTF8)
        try { $text = $reader.ReadToEnd() } finally { $reader.Dispose() }
        $folder = $entry.FullName.Substring(0, $entry.FullName.LastIndexOf('/'))
        foreach ($link in [regex]::Matches($text, '\]\((?!https?:|mailto:|#)([^)#\s]+)')) {
            $target = "$folder/$($link.Groups[1].Value)"
            if (-not ($names -contains $target) -and -not ($names | Where-Object { $_.StartsWith("$target/") })) { throw "$($entry.FullName) leads to $target, which is not in the ZIP" }
        }
    }
}
finally {
    $check.Dispose()
}

$sha = (Get-FileHash $zipPath -Algorithm SHA256).Hash.ToLowerInvariant()
[IO.File]::WriteAllText((Join-Path $dist 'SHA256SUMS'), "$sha  $zipName`n", (New-Object Text.UTF8Encoding $false))

Write-Output "$(if ($Trial) { 'Trial package of' } else { 'Release' }) v$version in $dist :"
Get-ChildItem $dist | ForEach-Object { Write-Output ("  {0,-50} {1,14:N0} bytes" -f $_.Name, $_.Length) }
Write-Output "SHA-256: $sha"
