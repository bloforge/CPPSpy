# Publishes CppSpy.exe for win-x64 into dist/ and writes SHA256SUMS.txt next to it,
# so people can check what they downloaded.
$ErrorActionPreference = "Stop"
Set-Location (Join-Path $PSScriptRoot "..")

$project = "src\CppSpy.App\CppSpy.App.csproj"

$version = $null
$fromProject = Select-String -Path $project -Pattern '<Version>(.+)</Version>' | Select-Object -First 1
if ($fromProject) { $version = $fromProject.Matches[0].Groups[1].Value }
if (-not $version) {
    $fromLog = Select-String -Path "CHANGELOG.md" -Pattern '^## (\d+\.\d+\.\d+\S*)' | Select-Object -First 1
    if ($fromLog) { $version = $fromLog.Matches[0].Groups[1].Value }
}
if (-not $version) { throw "no version in $project or in CHANGELOG.md" }

$dist = "dist"
$publish = Join-Path $dist "publish"

Remove-Item -Recurse -Force $dist -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Force $publish | Out-Null

dotnet publish $project -c Release -r win-x64 -o $publish
if ($LASTEXITCODE -ne 0) { throw "publish failed" }

$extra = Get-ChildItem $publish -Recurse -File | Where-Object { $_.Name -ne "CppSpy.exe" -and $_.Extension -ne ".pdb" }
if ($extra) { throw "publish wrote more than CppSpy.exe: $($extra.Name -join ', ')" }

Copy-Item (Join-Path $publish "CppSpy.exe") $dist
Remove-Item -Recurse -Force $publish

$distPath = (Resolve-Path $dist).Path
$exe = Join-Path $distPath "CppSpy.exe"
$hash = (Get-FileHash $exe -Algorithm SHA256).Hash.ToLower()
"$hash  CppSpy.exe" | Set-Content -Path (Join-Path $distPath "SHA256SUMS.txt") -Encoding ascii

Write-Host "version $version"
Write-Host "wrote $exe"
Write-Host "sha256 $hash  CppSpy.exe"
Write-Host "wrote $(Join-Path $distPath 'SHA256SUMS.txt')"
