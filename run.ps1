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
$WebOutLog = Join-Path $LogsDir 'web.log'
$WebErrLog = Join-Path $LogsDir 'web.err.log'

$ApiHealthUrl = 'http://localhost:5000/api/health'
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
    Stop-ProcessTree -Label 'Frontend (Vite)' -ProcessId ([int]$state.webPid)

    Remove-Item -LiteralPath $StateFile -Force -ErrorAction SilentlyContinue
    Write-Host 'BroadcastMonitor detenido correctamente.' -ForegroundColor Green
    exit 0
}

if (Test-Path -LiteralPath $StateFile) {
    $existing = Get-Content -LiteralPath $StateFile -Raw | ConvertFrom-Json
    $apiAlive = Test-ProcessAlive -ProcessId ([int]$existing.apiPid)
    $webAlive = Test-ProcessAlive -ProcessId ([int]$existing.webPid)

    if ($apiAlive -or $webAlive) {
        Write-Host 'BroadcastMonitor ya está en ejecución.' -ForegroundColor Cyan
        Write-Host "  API PID: $($existing.apiPid) (activo: $apiAlive) -> http://localhost:5000"
        Write-Host "  Web PID: $($existing.webPid) (activo: $webAlive) -> $WebUrl"
        Write-Host 'Usa .\run.ps1 -stop para detenerlo.' -ForegroundColor Yellow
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

Write-Host 'Iniciando Backend (Broadcast.Api)...' -ForegroundColor Cyan
$apiProc = Start-Process `
    -FilePath 'dotnet' `
    -ArgumentList @('run', '--project', 'src/Broadcast.Api', '--launch-profile', 'http') `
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
    webPid    = $webProc.Id
    startedAt = (Get-Date).ToUniversalTime().ToString('o')
}
$statePayload | ConvertTo-Json | Set-Content -LiteralPath $StateFile -Encoding UTF8

$apiReady = Wait-HttpReady -Url $ApiHealthUrl -TimeoutSeconds 25
$webReady = Wait-HttpReady -Url $WebUrl -TimeoutSeconds 25

Write-Host ''
Write-Host 'BroadcastMonitor iniciado:' -ForegroundColor Green
Write-Host "  Backend API : http://localhost:5000  (PID: $($apiProc.Id), listo: $apiReady)"
Write-Host "  Frontend UI : $WebUrl  (PID: $($webProc.Id), listo: $webReady)"
Write-Host "  Logs        : $LogsDir"
Write-Host ''
Write-Host 'Para detener la aplicación ejecuta: .\run.ps1 -stop' -ForegroundColor Yellow

if (-not $apiReady) {
    Write-Warning "El backend no respondió en $ApiHealthUrl a tiempo. Revisa $ApiOutLog y $ApiErrLog"
}
if (-not $webReady) {
    Write-Warning "El frontend no respondió en $WebUrl a tiempo. Revisa $WebOutLog y $WebErrLog"
}
