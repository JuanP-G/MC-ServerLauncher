# Firma los paquetes de una release ya publicada y sube las firmas.
# Uso:  .\tools\signing\sign-release.ps1 -Tag v1.24.1
#       .\tools\signing\sign-release.ps1 -Tag v1.24.1 -CheckOnly     (comprueba sin firmar ni subir)
#
# Los workflows de Linux y macOS construyen el AppImage y los .dmg en GitHub Actions, y la clave no
# puede estar allí. Así que la firma se hace aquí, en cuanto esos workflows terminan: este script
# espera a que estén todos los paquetes, comprueba cada uno, los firma con la clave local y sube los
# .sig2. Mientras no estén subidos, la app lleva a quien actualice a la página de la release en vez de
# instalar.
#
# Qué se comprueba antes de firmar cada paquete:
#   1. que coincide con su .sha256: la descarga está entera (el .sha256 sale de la misma release, así
#      que no dice nada de quién lo hizo);
#   2. que su hash es el que imprimió el workflow que construyó esta versión, en una ejecución de la
#      etiqueta o lanzada a mano desde main. Un archivo cambiado en la release después no pasa.
# Lo que no prueba: que el workflow o el repositorio no estuvieran comprometidos al construir. Eso
# firmaría un paquete malicioso (ver docs/articles/signing.md).
param(
    [Parameter(Mandatory)][string]$Tag,
    [string]$Repo = "JuanP-G/MC-ServerLauncher",
    # Hace las comprobaciones y para ahí: no pide la contraseña, no firma y no sube nada.
    [switch]$CheckOnly,
    # Para las pruebas; sin él se pide por consola.
    [string]$Passphrase
)
$ErrorActionPreference = "Stop"
. "$PSScriptRoot\common.ps1"

# $ErrorActionPreference no mira el código de salida de los programas: sin esto, una subida fallida
# acababa diciendo "Firmas subidas".
function Invoke-Gh {
    $output = & gh @args
    if ($LASTEXITCODE -ne 0) { throw "gh $($args -join ' ') ha fallado ($LASTEXITCODE)." }
    return $output
}

# El instalador de Windows se firma en publish.ps1, donde se construye; aquí solo lo que construye
# GitHub Actions, con el workflow que construye cada uno.
$builtBy = [ordered]@{
    "MC-ServerLauncher-x86_64.AppImage"  = "release-linux.yml"
    "MC-ServerLauncher-AppleSilicon.dmg" = "release-macos.yml"
    "MC-ServerLauncher-Intel.dmg"        = "release-macos.yml"
}
$wanted = @($builtBy.Keys)

# Los logs de las ejecuciones que valen para esta etiqueta, del workflow dado. Vacío si todavía no
# ha terminado ninguna.
function Get-BuildLogs {
    param([string]$Workflow)
    $runs = (Invoke-Gh run list --workflow $Workflow --repo $Repo --limit 30 `
        --json "databaseId,headBranch,event,conclusion") -join "`n" | ConvertFrom-Json
    foreach ($run in $runs) {
        $ours = ($run.event -eq "release" -and $run.headBranch -eq $Tag) -or
                ($run.event -eq "workflow_dispatch" -and $run.headBranch -eq "main")
        if (-not $ours -or $run.conclusion -ne "success") { continue }
        $log = (Invoke-Gh run view $run.databaseId --repo $Repo --log) -join "`n"
        # Una ejecución a mano desde main puede ser de cualquier versión: la etiqueta está en su log.
        if ($log -match "(?m)\sTAG: $([regex]::Escape($Tag))\s*$") { $log }
    }
}

$work = Join-Path ([IO.Path]::GetTempPath()) ("mcsl-release-" + [IO.Path]::GetRandomFileName())
New-Item -ItemType Directory $work | Out-Null
try {
    # Hasta quince minutos por los workflows de Linux y macOS.
    $deadline = (Get-Date).AddMinutes(15)
    do {
        $assets = ((Invoke-Gh release view $Tag --repo $Repo --json assets) -join "`n" |
            ConvertFrom-Json).assets.name
        $missing = $wanted | Where-Object { $_ -notin $assets }
        $logs = @{}
        if (-not $missing) {
            foreach ($workflow in ($builtBy.Values | Select-Object -Unique)) {
                $logs[$workflow] = @(Get-BuildLogs $workflow)
                if (-not $logs[$workflow]) { $missing = @($missing) + "el final de $workflow" }
            }
        }
        if ($missing) {
            if ((Get-Date) -gt $deadline) { throw "Faltan en la release ${Tag}: $($missing -join ', ')" }
            Write-Host "Esperando a: $($missing -join ', ')..." -ForegroundColor Yellow
            Start-Sleep -Seconds 20
        }
    } while ($missing)

    foreach ($name in $wanted) {
        Invoke-Gh release download $Tag --repo $Repo --pattern $name --dir $work
        Invoke-Gh release download $Tag --repo $Repo --pattern "$name.sha256" --dir $work
    }

    foreach ($name in $wanted) {
        $actual = (Get-FileHash (Join-Path $work $name) -Algorithm SHA256).Hash.ToLower()
        $expected = (Get-Content (Join-Path $work "$name.sha256") |
            Where-Object { $_ -match [regex]::Escape($name) } | Select-Object -First 1) -split "\s+" |
            Select-Object -First 1
        if ($expected -ne $actual) { throw "$name no coincide con su checksum (esperado $expected, obtenido $actual). No firmo." }

        $line = "(?m)\s$actual\s+\*?$([regex]::Escape($name))\s*$"
        if (-not ($logs[$builtBy[$name]] | Where-Object { $_ -match $line })) {
            throw "$name ($actual) no es el que construyó $($builtBy[$name]) para ${Tag}: su hash no está en el log. No firmo."
        }
        Write-Host "$name  $actual" -ForegroundColor DarkGray
    }

    if ($CheckOnly) {
        Write-Host "==> Los paquetes de $Tag son los que construyeron sus workflows. No se ha firmado nada." -ForegroundColor Green
        return
    }

    $files = $wanted | ForEach-Object { Join-Path $work $_ }
    & "$PSScriptRoot\sign-package.ps1" -Path $files -Version $Tag.TrimStart('v', 'V') -Passphrase $Passphrase

    # .sig2: la firma de la versión, el nombre y el hash (ver sign-package.ps1).
    $sigs = $wanted | ForEach-Object { Join-Path $work "$_.sig2" }
    Invoke-Gh release upload $Tag @sigs --clobber --repo $Repo
    Write-Host "==> Firmas subidas a $Tag." -ForegroundColor Green
} finally {
    Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue
}
