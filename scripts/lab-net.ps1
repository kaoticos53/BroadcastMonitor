[CmdletBinding(DefaultParameterSetName = 'List')]
param(
    [Parameter(ParameterSetName = 'List')]
    [switch]$List,

    [Parameter(ParameterSetName = 'Add', Mandatory = $true)]
    [switch]$Add,

    [Parameter(ParameterSetName = 'Remove', Mandatory = $true)]
    [switch]$Remove,

    [Parameter(ParameterSetName = 'List')]
    [Parameter(ParameterSetName = 'Add', Mandatory = $true)]
    [Parameter(ParameterSetName = 'Remove', Mandatory = $true)]
    [string]$InterfaceAlias,

    [Parameter(ParameterSetName = 'Add', Mandatory = $true)]
    [Parameter(ParameterSetName = 'Remove', Mandatory = $true)]
    [string[]]$Addresses,

    [Parameter(ParameterSetName = 'Add')]
    [string]$Mask = '255.255.255.0'
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

function Test-IsAdministrator {
    $identity = [Security.Principal.WindowsIdentity]::GetCurrent()
    $principal = New-Object Security.Principal.WindowsPrincipal($identity)
    return $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
}

if ($PSCmdlet.ParameterSetName -eq 'List') {
    if ([string]::IsNullOrWhiteSpace($InterfaceAlias)) {
        Write-Host 'Direcciones IPv4 actuales (netsh interface ipv4 show addresses):' -ForegroundColor Cyan
        & netsh.exe interface ipv4 show addresses
    }
    else {
        Write-Host "Direcciones IPv4 en interfaz '$InterfaceAlias':" -ForegroundColor Cyan
        & netsh.exe interface ipv4 show addresses name="$InterfaceAlias"
    }
    exit $LASTEXITCODE
}

if (-not (Test-IsAdministrator)) {
    throw "Este comando (-Add / -Remove) requiere ejecutar PowerShell como Administrador."
}

if ($Add) {
    foreach ($addr in $Addresses) {
        $trimmed = $addr.Trim()
        if ([string]::IsNullOrWhiteSpace($trimmed)) { continue }

        Write-Host "Añadiendo IP secundaria $trimmed/$Mask en '$InterfaceAlias'..." -ForegroundColor Cyan
        & netsh.exe interface ipv4 add address name="$InterfaceAlias" addr=$trimmed mask=$Mask
        if ($LASTEXITCODE -ne 0) {
            throw "Falló netsh add address para $trimmed (código $LASTEXITCODE)."
        }
    }

    Write-Host ''
    Write-Host 'Listo. Recuerda permitir en el Firewall de Windows los puertos del laboratorio si conectas equipos externos:' -ForegroundColor Yellow
    Write-Host '  Videohub TCP: 9990 | HyperDeck TCP: 9993 | TSL UMD UDP/TCP: 40001 | NMOS HTTP: 8010 | SW-P-08 TCP: 8910 | Ember+ TCP: 9000 | SNMP UDP: 161/16100'
    exit 0
}

if ($Remove) {
    foreach ($addr in $Addresses) {
        $trimmed = $addr.Trim()
        if ([string]::IsNullOrWhiteSpace($trimmed)) { continue }

        Write-Host "Eliminando IP secundaria $trimmed de '$InterfaceAlias'..." -ForegroundColor Yellow
        & netsh.exe interface ipv4 delete address name="$InterfaceAlias" addr=$trimmed
        if ($LASTEXITCODE -ne 0) {
            Write-Warning "No se pudo eliminar $trimmed de '$InterfaceAlias' (código $LASTEXITCODE)."
        }
    }

    Write-Host 'Operación completada.' -ForegroundColor Green
    exit 0
}
