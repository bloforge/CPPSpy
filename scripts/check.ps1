# Runs the CI checks on Windows: formatting, a Release build, and the tests when a test project exists.
# Stops at the first failure.

$ErrorActionPreference = "Stop"
Set-Location (Join-Path $PSScriptRoot "..")

function Invoke-Step($name, [scriptblock]$command) {
    Write-Host ""
    Write-Host "== $name"
    & $command
    if ($LASTEXITCODE -ne 0) { throw "$name failed" }
}

Invoke-Step "dotnet: restore" { dotnet restore CppSpy.sln -p:Configuration=Release }

dotnet format --version *> $null
if ($LASTEXITCODE -eq 0) {
    Invoke-Step "dotnet: format" { dotnet format CppSpy.sln --verify-no-changes --no-restore }
} else {
    Write-Host ""
    Write-Host "== dotnet: format skipped, dotnet format is not available"
}

Invoke-Step "dotnet: build" { dotnet build CppSpy.sln -c Release --no-restore }

$tests = Get-ChildItem -Path . -Recurse -Filter "*.csproj" |
    Where-Object { $_.FullName -notmatch "[\\/](obj|bin)[\\/]" } |
    Where-Object { Select-String -Path $_.FullName -Pattern "Microsoft.NET.Test.Sdk" -Quiet }
if ($tests) {
    Invoke-Step "dotnet: tests" { dotnet test CppSpy.sln -c Release --no-build }
} else {
    Write-Host ""
    Write-Host "== dotnet: tests skipped, there is no test project yet"
}

Write-Host ""
Write-Host "all checks passed"
