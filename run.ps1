[CmdletBinding()]
param(
    [switch]$Stop
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$RootDir = $PSScriptRoot
$StateFile = Join-Path $RootDir '.broadcastmonitor.run.json'
$LogsDir = Join-Path $RootDir 'logs'
$ApiOutLog = Join-Path $LogsDir 'api.log'
$ApiErrLog = Join-Path $LogsDir 'api.err.log'
$SimOutLog = Join-Path $LogsDir 'simulators.log'
$SimErrLog = Join-Path $LogsDir 'simulators.err.log'
$WebOutLog = Join-Path $LogsDir 'web.log'
$WebErrLog = Join-Path $LogsDir 'web.err.log'

$ApiHealthUrl = 'http://localhost:5000/api/health'
$SimHealthUrl = 'http://127.0.0.1:8099/control/status'
$WebUrl = 'http://localhost:5173'

function Test-ProcessAlive {
    param([int]$ProcessId)
    if ($ProcessId -le 0) { return $false }
    return $null -ne (Get-Process -Id $ProcessId -ErrorAction SilentlyContinue)
}

function Stop-ProcessTree {
    param(
        [string]$Label,
        [int]$ProcessId
    )

    if (-not (Test-ProcessAlive -ProcessId $ProcessId)) {
        Write-Host "$Label (PID $ProcessId) no está en ejecución." -ForegroundColor DarkGray
        return
    }

    Write-Host "Deteniendo $Label (PID $ProcessId)..." -ForegroundColor Yellow
    $null = & taskkill.exe /PID $ProcessId /T /F 2>&1
    if ($LASTEXITCODE -eq 0) {
        Write-Host "$Label detenido." -ForegroundColor Green
    }
    else {
        Write-Warning "No se pudo detener completamente $Label (PID $ProcessId). Código de salida: $LASTEXITCODE"
    }
}

function Wait-HttpReady {
    param(
        [string]$Url,
        [int]$TimeoutSeconds = 20
    )

    $deadline = (Get-Date).AddSeconds($TimeoutSeconds)
    while ((Get-Date) -lt $deadline) {
        try {
            $resp = Invoke-WebRequest -Uri $Url -UseBasicParsing -TimeoutSec 2 -ErrorAction Stop
            if ($resp.StatusCode -ge 200 -and $resp.StatusCode -lt 500) {
                return $true
            }
        }
        catch {
            Start-Sleep -Milliseconds 400
        }
    }

    return $false
}

if ($Stop) {
    if (-not (Test-Path -LiteralPath $StateFile)) {
        Write-Host 'No hay ninguna instancia de BroadcastMonitor registrada en ejecución.' -ForegroundColor DarkGray
        exit 0
    }

    $state = Get-Content -LiteralPath $StateFile -Raw | ConvertFrom-Json
    Stop-ProcessTree -Label 'Backend (Broadcast.Api)' -ProcessId ([int]$state.apiPid)
    if ($null -ne $state.PSObject.Properties['simPid'] -and $state.simPid) {
        Stop-ProcessTree -Label 'Simulators Daemon (Broadcast.Simulators)' -ProcessId ([int]$state.simPid)
    }
    Stop-ProcessTree -Label 'Frontend (Vite)' -ProcessId ([int]$state.webPid)

    Remove-Item -LiteralPath $StateFile -Force -ErrorAction SilentlyContinue
    Write-Host 'BroadcastMonitor detenido correctamente.' -ForegroundColor Green
    exit 0
}

if (Test-Path -LiteralPath $StateFile) {
    $existing = Get-Content -LiteralPath $StateFile -Raw | ConvertFrom-Json
    $apiAlive = Test-ProcessAlive -ProcessId ([int]$existing.apiPid)
    $simAlive = ($null -ne $existing.PSObject.Properties['simPid'] -and $existing.simPid -and (Test-ProcessAlive -ProcessId ([int]$existing.simPid)))
    $webAlive = Test-ProcessAlive -ProcessId ([int]$existing.webPid)

    if ($apiAlive -or $simAlive -or $webAlive) {
        Write-Host 'BroadcastMonitor ya está en ejecución.' -ForegroundColor Cyan
        Write-Host "  API PID: $($existing.apiPid) (activo: $apiAlive) -> http://localhost:5000"
        if ($null -ne $existing.PSObject.Properties['simPid']) {
            Write-Host "  SIM PID: $($existing.simPid) (activo: $simAlive) -> $SimHealthUrl"
        }
        Write-Host "  Web PID: $($existing.webPid) (activo: $webAlive) -> $WebUrl"
        Write-Host "  Simulator UI: $WebUrl/?view=simulators"
        Write-Host 'Usa .\run.ps1 -Stop para detenerlo.' -ForegroundColor Yellow
        exit 0
    }

    Remove-Item -LiteralPath $StateFile -Force -ErrorAction SilentlyContinue
}

if (-not (Test-Path -LiteralPath $LogsDir)) {
    New-Item -ItemType Directory -Path $LogsDir | Out-Null
}

$WebNodeModules = Join-Path (Join-Path $RootDir 'web') 'node_modules'
if (-not (Test-Path -LiteralPath $WebNodeModules)) {
    Write-Host 'Instalando dependencias del frontend (web/)...' -ForegroundColor Cyan
    & npm.cmd install --prefix web
    if ($LASTEXITCODE -ne 0) {
        throw "Falló npm install en web/ (código $LASTEXITCODE)."
    }
}

Write-Host 'Compilando Backend y Simulators Daemon...' -ForegroundColor Cyan
& dotnet build 'src/Broadcast.Api/Broadcast.Api.csproj' --nologo -v minimal
if ($LASTEXITCODE -ne 0) {
    throw "Falló la compilación de Broadcast.Api (código $LASTEXITCODE)."
}
& dotnet build 'tools/Broadcast.Simulators/Broadcast.Simulators.csproj' --nologo -v minimal
if ($LASTEXITCODE -ne 0) {
    throw "Falló la compilación de Broadcast.Simulators (código $LASTEXITCODE)."
}

Write-Host 'Iniciando Simulators Daemon (Broadcast.Simulators)...' -ForegroundColor Cyan
$simProc = Start-Process `
    -FilePath 'dotnet' `
    -ArgumentList @('run', '--no-build', '--project', 'tools/Broadcast.Simulators', '--', '--daemon', '--control-port', '8099', '--bind', '127.0.0.1') `
    -WorkingDirectory $RootDir `
    -WindowStyle Hidden `
    -PassThru `
    -RedirectStandardOutput $SimOutLog `
    -RedirectStandardError $SimErrLog

Write-Host 'Iniciando Backend (Broadcast.Api)...' -ForegroundColor Cyan
$apiProc = Start-Process `
    -FilePath 'dotnet' `
    -ArgumentList @('run', '--no-build', '--project', 'src/Broadcast.Api', '--launch-profile', 'http') `
    -WorkingDirectory $RootDir `
    -WindowStyle Hidden `
    -PassThru `
    -RedirectStandardOutput $ApiOutLog `
    -RedirectStandardError $ApiErrLog

Write-Host 'Iniciando Frontend (Vite)...' -ForegroundColor Cyan
$webProc = Start-Process `
    -FilePath 'npm.cmd' `
    -ArgumentList @('run', 'dev', '--prefix', 'web') `
    -WorkingDirectory $RootDir `
    -WindowStyle Hidden `
    -PassThru `
    -RedirectStandardOutput $WebOutLog `
    -RedirectStandardError $WebErrLog

$statePayload = [ordered]@{
    apiPid    = $apiProc.Id
    simPid    = $simProc.Id
    webPid    = $webProc.Id
    startedAt = (Get-Date).ToUniversalTime().ToString('o')
}
$statePayload | ConvertTo-Json | Set-Content -LiteralPath $StateFile -Encoding UTF8

$simReady = Wait-HttpReady -Url $SimHealthUrl -TimeoutSeconds 20
$apiReady = Wait-HttpReady -Url $ApiHealthUrl -TimeoutSeconds 25
$webReady = Wait-HttpReady -Url $WebUrl -TimeoutSeconds 25

Write-Host ''
Write-Host 'BroadcastMonitor iniciado:' -ForegroundColor Green
Write-Host "  Backend API   : http://localhost:5000  (PID: $($apiProc.Id), listo: $apiReady)"
Write-Host "  Simulators API: $SimHealthUrl  (PID: $($simProc.Id), listo: $simReady)"
Write-Host "  Frontend UI   : $WebUrl  (PID: $($webProc.Id), listo: $webReady)"
Write-Host "  Simulator UI  : $WebUrl/?view=simulators"
Write-Host "  Logs          : $LogsDir"
Write-Host ''
Write-Host 'Para detener la aplicación ejecuta: .\run.ps1 -Stop' -ForegroundColor Yellow

if (-not $simReady) {
    Write-Warning "El daemon de simuladores no respondió en $SimHealthUrl a tiempo. Revisa $SimOutLog y $SimErrLog"
}
if (-not $apiReady) {
    Write-Warning "El backend no respondió en $ApiHealthUrl a tiempo. Revisa $ApiOutLog y $ApiErrLog"
}
if (-not $webReady) {
    Write-Warning "El frontend no respondió en $WebUrl a tiempo. Revisa $WebOutLog y $WebErrLog"
}
