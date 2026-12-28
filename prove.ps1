<#
.SYNOPSIS
    Esegue le prove automatiche di Moosek, un gruppo per processo.
.DESCRIPTION
    Senza parametri esegue tutto tranne i gruppi a richiesta. I gruppi vanno tutti insieme, o due alla volta se il computer
    è già occupato da altro. Quelli di velocità vanno per ultimi e da soli. Serve FFmpeg.
    Le finestre si aprono su un desktop invisibile e la musica è muta: intanto si può usare il computer.
.PARAMETER Gruppi
    Solo questi: decodifica, audio, tag, libreria, logica, finestra, programma, tempi. A richiesta:
      rete     i servizi online veri, con poche domande
      foto     le immagini di ogni pagina, con una libreria finta
      vera     che cosa proporrebbe «Da sistemare» sulla libreria di chi usa questo PC, e le sue pagine. Legge soltanto
      misure   quanto ci mette Moosek.exe su quella libreria. A computer tranquillo
.PARAMETER Filtro
    Solo le prove che contengono questo testo nel nome.
.PARAMETER GiaCompilato
    Non ricompila.
.EXAMPLE
    powershell -ExecutionPolicy Bypass -File prove.ps1 -Gruppi finestra,audio
.EXAMPLE
    powershell -ExecutionPolicy Bypass -File prove.ps1 -Filtro Volume
#>
param([string[]]$Gruppi, [string]$Filtro, [switch]$GiaCompilato)

$ErrorActionPreference = 'Stop'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_NOLOGO = '1'
$project = "$PSScriptRoot\tests\Moosek.Tests"
$logs = "$env:LOCALAPPDATA\Moosek-build\prove"

$known = [ordered]@{ # prima i più lunghi
    finestra   = 'Gruppo=finestra'
    decodifica = 'FullyQualifiedName~AudioDecoderTests'
    audio      = 'Gruppo=audio&Gruppo!=tempi&FullyQualifiedName!~AudioDecoderTests'
    tag        = 'Gruppo=tag'
    programma  = 'Gruppo=programma'
    libreria   = 'Gruppo=libreria'
    tempi      = 'Gruppo=tempi'
    rete       = 'Gruppo=rete'
    foto       = 'Gruppo=foto'
    vera       = 'Gruppo=vera'
    misure     = 'Gruppo=misure'
    logica     = '' # tutto ciò che non sta in un altro gruppo
}
$asked = 'rete', 'foto', 'vera', 'misure'
$alone = 'tempi', 'misure' # misurano la velocità: mentre girano non deve girare altro
$known.logica = ($known.Keys | Where-Object { $_ -notin 'logica', 'decodifica' } | ForEach-Object { "Gruppo!=$_" }) -join '&'

$Gruppi = @($Gruppi -split ',' | Where-Object { $_ }) # con -File arrivano come un testo solo
$wrong = @($Gruppi | Where-Object { $_ -notin $known.Keys })
if ($wrong) { throw "Non conosco il gruppo $($wrong -join ', '). Ci sono: $($known.Keys -join ', ')" }
if ($Filtro) { $known['filtro'] = "FullyQualifiedName~$Filtro"; $Gruppi = @('filtro') }
elseif (-not $Gruppi) { $Gruppi = @($known.Keys | Where-Object { $_ -notin $asked }) }

$load = (Get-CimInstance Win32_Processor | Measure-Object LoadPercentage -Average).Average # prima di compilare
$lanes = 99
if ($load -gt 60) {
    $lanes = 2
    Write-Host ('Il computer è già occupato al {0:0}%: due gruppi alla volta. Le misure di velocità possono risentirne.' -f $load)
}

if (-not $GiaCompilato) {
    & dotnet build $project -c Release -v quiet -nologo -clp:NoSummary
    if ($LASTEXITCODE -ne 0) { throw 'La compilazione si è fermata con un errore.' }
}
New-Item -ItemType Directory -Force $logs | Out-Null

function Start-Group($name) {
    $detail = if ($name -in $asked) { 'detailed' } else { 'normal' } # quelle a richiesta hanno anche qualcosa da dire
    $arguments = "test `"$project`" -c Release --no-build --filter `"$($known[$name])`" --logger `"console;verbosity=$detail`""
    $process = Start-Process dotnet $arguments -PassThru -WindowStyle Hidden -RedirectStandardOutput "$logs\$name.txt" -RedirectStandardError "$logs\$name.errori.txt"
    $null = $process.Handle # senza, il codice di uscita si perde
    [pscustomobject]@{ Name = $name; Process = $process }
}

$failed = 0
function Show-Group($run) {
    $run.Process.WaitForExit()
    $lines = @(Get-Content "$logs\$($run.Name).txt" -Encoding Oem)
    $passed = @($lines -match '^\s+[V√] Moosek').Count
    $broken = @($lines -match '^\s+X Moosek').Count
    $stopped = -not $broken -and ($run.Process.ExitCode -ne 0 -or -not $passed) # non è arrivato in fondo, o non c'era niente da provare
    $script:failed += $broken + [int]$stopped
    $how = if ($broken) { ", $broken fallite" } elseif ($stopped -and $run.Process.ExitCode -eq 0) { ', nessuna prova con questo nome' } elseif ($stopped) { ', interrotto' }
    Write-Host ('{0,-11} {1,4} riuscite{2}   {3:0} s' -f $run.Name, $passed, $how, ($run.Process.ExitTime - $run.Process.StartTime).TotalSeconds)
    if ($broken -or $stopped) {
        $lines | Where-Object { $_ -match '^\s+X Moosek|^(Expected|Actual|Range):|Exception :|^\s+in Moosek' } | Select-Object -First 40 | ForEach-Object { Write-Host "    $($_.Trim())" }
    }
    if ($run.Name -in $asked) {
        $talking = $false # i messaggi di una prova stanno sotto il suo nome, dopo un'intestazione e fino alla riga vuota
        for ($i = 1; $i -lt $lines.Count; $i++) {
            if ($lines[$i - 1] -match '^\s+[V√] Moosek' -and $lines[$i] -match ':\s*$') { $talking = $true }
            elseif (-not $lines[$i].Trim()) { $talking = $false }
            elseif ($talking) { Write-Host "    $($lines[$i].Trim())" }
        }
    }
}

$clock = [Diagnostics.Stopwatch]::StartNew()
$waiting = @($Gruppi | Where-Object { $_ -notin $alone })
$running = @()
while ($waiting -or $running) {
    $room = [Math]::Max(0, $lanes - $running.Count)
    $running += @($waiting | Select-Object -First $room | ForEach-Object { Start-Group $_ })
    $waiting = @($waiting | Select-Object -Skip $room)
    $over = @($running | Where-Object { $_.Process.HasExited })
    $over | ForEach-Object { Show-Group $_ }
    $running = @($running | Where-Object { $_ -notin $over })
    if (-not $over) { Start-Sleep -Milliseconds 300 }
}
$Gruppi | Where-Object { $_ -in $alone } | ForEach-Object { Show-Group (Start-Group $_) }

Write-Host ('In tutto {0:0} s. Il dettaglio è in {1}' -f $clock.Elapsed.TotalSeconds, $logs)
if ($failed) { throw "$failed prove non sono riuscite." }
