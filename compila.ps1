<#
.SYNOPSIS
    Compila Moosek e mette il risultato nella cartella dist.
.DESCRIPTION
    Serve un .NET SDK, dalla versione 3.1 in poi. I file intermedi vanno in %LOCALAPPDATA%\Moosek-build, non qui.
.PARAMETER Prove
    Prima di consegnare esegue le prove automatiche, con prove.ps1. Serve anche FFmpeg.
.EXAMPLE
    powershell -ExecutionPolicy Bypass -File compila.ps1 -Prove
#>
param([switch]$Prove)

$ErrorActionPreference = 'Stop'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_NOLOGO = '1'

function Invoke-Dotnet {
    & dotnet @args
    if ($LASTEXITCODE -ne 0) { throw "dotnet $($args[0]) si è fermato con un errore." }
}

if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
    throw 'Serve il .NET SDK. Si installa con: winget install Microsoft.DotNet.SDK.8'
}

Invoke-Dotnet build "$PSScriptRoot\src\Moosek" -c Release -v quiet -nologo '-clp:NoSummary' # tra apici: attraverso una funzione PowerShell lo spezzerebbe in due

if ($Prove) { & "$PSScriptRoot\prove.ps1" }

# Un file solo con due nomi: quando si chiama Setup, Moosek si installa.
$exe = "$env:LOCALAPPDATA\Moosek-build\Moosek\bin\Release\net48\Moosek.exe"
New-Item -ItemType Directory -Force "$PSScriptRoot\dist" | Out-Null
foreach ($name in 'Moosek.exe', 'Moosek-Setup.exe') { Copy-Item $exe "$PSScriptRoot\dist\$name" -Force }

Get-ChildItem "$PSScriptRoot\dist" -Filter *.exe | ForEach-Object {
    '{0,-17} {1,6:N0} KB   SHA-256 {2}' -f $_.Name, ($_.Length / 1KB), (Get-FileHash $_.FullName -Algorithm SHA256).Hash
}
