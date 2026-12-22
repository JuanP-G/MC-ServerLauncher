# Vuelve a cifrar la clave de firma que ya tienes, con más iteraciones. La clave no cambia: la pública
# es la misma, así que no hay que tocar la app ni volver a firmar nada.
# Uso:  .\tools\signing\reencrypt-key.ps1                  (misma contraseña)
#       .\tools\signing\reencrypt-key.ps1 -NewPassword     (además, cambia la contraseña)
#
# Escribe la clave nueva a un lado, firma con ella un mensaje de prueba y lo comprueba con la clave
# pública de siempre. Solo entonces sustituye a la anterior, sin dejar la copia vieja, que es la que se
# adivina 300 veces más deprisa. Después, renueva también tu copia de seguridad de fuera del equipo.
param(
    [switch]$NewPassword,
    # Para las pruebas; sin él se pide por consola.
    [string]$Passphrase
)
$ErrorActionPreference = "Stop"
. "$PSScriptRoot\common.ps1"

if (-not (Test-Path $script:PrivateKeyPath)) {
    throw "No hay clave de firma en $script:PrivateKeyPath. Genérala con tools\signing\new-key.ps1."
}
if (-not $Passphrase) { $Passphrase = Read-SigningPassphrase "Contraseña actual de la clave" }
$next = $Passphrase
if ($NewPassword -or $Passphrase.Length -lt $script:MinPassphraseLength) {
    $next = Read-SigningPassphrase "Contraseña nueva para la clave"
    if ($next -ne (Read-SigningPassphrase "Repítela")) { throw "Las contraseñas no coinciden." }
}
Assert-PassphraseLength $next

$fresh = "$script:PrivateKeyPath.new"
$work = Join-Path ([IO.Path]::GetTempPath()) ("mcsl-sign-" + [IO.Path]::GetRandomFileName())
try {
    $env:MCSL_KEY_PASS = $Passphrase
    $env:MCSL_NEW_PASS = $next
    Protect-SigningKey $script:PrivateKeyPath $fresh

    New-Item -ItemType Directory $work | Out-Null
    $message = Join-Path $work "message.txt"
    $der = Join-Path $work "sig.der"
    [IO.File]::WriteAllText($message, "prueba de la clave")
    Invoke-OpenSsl @("dgst", "-sha256", "-sign", $fresh, "-passin", "env:MCSL_NEW_PASS",
        "-out", $der, $message) | Out-Null
    Invoke-OpenSsl @("dgst", "-sha256", "-verify", $script:PublicKeyPath,
        "-signature", $der, $message) | Out-Null

    Move-Item -LiteralPath $fresh -Destination $script:PrivateKeyPath -Force
    Write-Host "==> Clave recifrada: $script:PrivateKeyPath" -ForegroundColor Green
    Write-Host "Actualiza tu copia de seguridad de fuera del equipo y borra la antigua." -ForegroundColor Yellow
} finally {
    Remove-Item Env:\MCSL_KEY_PASS, Env:\MCSL_NEW_PASS -ErrorAction SilentlyContinue
    Remove-Item $fresh -Force -ErrorAction SilentlyContinue
    Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue
}
