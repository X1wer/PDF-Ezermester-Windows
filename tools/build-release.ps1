# SPDX-FileCopyrightText: 2026 PDF Ezermester contributors
# SPDX-License-Identifier: GPL-3.0-or-later
#
# Builds a release: checks and tests, the single-file program (self-contained: nothing else to install), the portable
# ZIP (one top folder "PdfEzermester" with the program and the licences, "/" separators) and SHA256SUMS.
#
#   powershell -ExecutionPolicy Bypass -File tools/build-release.ps1 [-SkipTests]
param([switch]$SkipTests)
$ErrorActionPreference = 'Stop'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_NOLOGO = '1'
$root = Split-Path $PSScriptRoot -Parent
Set-Location $root
Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem

[xml]$props = Get-Content (Join-Path $root 'Directory.Build.props')
$version = $props.Project.PropertyGroup.Version | Select-Object -First 1
if (-not $version) { throw 'Version not found in Directory.Build.props' }
$dist = Join-Path $root 'dist'
if (Test-Path $dist) { Remove-Item $dist -Recurse -Force }
New-Item -ItemType Directory $dist | Out-Null

if (-not $SkipTests) {
    & python -X utf8 -I tools/check_project.py
    if ($LASTEXITCODE -ne 0) { throw 'check_project.py failed' }
    & dotnet test PdfEzermester.slnx -c Release --nologo
    if ($LASTEXITCODE -ne 0) { throw 'tests failed' }
}

$rid = 'win-x64'
$out = Join-Path $root "artifacts\publish\$rid"
if (Test-Path $out) { Remove-Item $out -Recurse -Force }
& dotnet publish src/PdfEzermester.App/PdfEzermester.App.csproj -c Release -r $rid -o $out --nologo
if ($LASTEXITCODE -ne 0) { throw "publish $rid failed" }
$exe = Join-Path $out 'PdfEzermester.exe'
if (-not (Test-Path $exe)) { throw 'PdfEzermester.exe missing' }
# Everything must be inside the one program file (the native libraries unpack themselves at start).
$extra = Get-ChildItem $out -File | Where-Object { $_.Name -ne 'PdfEzermester.exe' -and $_.Extension -ne '.pdb' }
if ($extra) { throw "unexpected files next to the program: $($extra.Name -join ', ')" }

$zipName = "PdfEzermester-$version-Windows-x64-portable.zip"
$zipPath = Join-Path $dist $zipName
$zip = [IO.Compression.ZipFile]::Open($zipPath, [IO.Compression.ZipArchiveMode]::Create)
try {
    $entries = [ordered]@{
        'PdfEzermester/PdfEzermester.exe' = $exe
        'PdfEzermester/LICENSE.txt' = (Join-Path $root 'LICENSE')
        'PdfEzermester/THIRD_PARTY_NOTICES.md' = (Join-Path $root 'THIRD_PARTY_NOTICES.md')
        'PdfEzermester/README.md' = (Join-Path $root 'README.md')
        'PdfEzermester/README.en.md' = (Join-Path $root 'README.en.md')
    }
    # The licence texts of the bundled components (required next to the program).
    $licenses = Join-Path $root 'licenses'
    if (-not (Test-Path (Join-Path $licenses 'pdfium\pdfium.txt'))) { throw 'licenses/pdfium is missing' }
    foreach ($f in Get-ChildItem $licenses -File -Recurse) {
        $relative = $f.FullName.Substring($licenses.Length + 1).Replace('\', '/')
        $entries["PdfEzermester/licenses/$relative"] = $f.FullName
    }
    foreach ($name in $entries.Keys) {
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
    if ($names | Where-Object { -not $_.StartsWith('PdfEzermester/') }) { throw 'ZIP entry outside the top folder' }
    if (-not ($names -contains 'PdfEzermester/PdfEzermester.exe')) { throw 'program missing from the ZIP' }
}
finally {
    $check.Dispose()
}

$sha = (Get-FileHash $zipPath -Algorithm SHA256).Hash.ToLowerInvariant()
[IO.File]::WriteAllText((Join-Path $dist 'SHA256SUMS'), "$sha  $zipName`n", (New-Object Text.UTF8Encoding $false))

Write-Output "Release v$version in $dist :"
Get-ChildItem $dist | ForEach-Object { Write-Output ("  {0,-50} {1,14:N0} bytes" -f $_.Name, $_.Length) }
Write-Output "SHA-256: $sha"
