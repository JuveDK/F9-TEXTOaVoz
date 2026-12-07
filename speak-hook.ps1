param(
    [string]$TranscriptPath
)

$dbgFile = "D:\PROYECTOS IA\TEXTOaVoz\hook_exec.log"

# Si AntigravityF9 está en ejecución, el servicio residente gestiona la autolectura
# mediante su propio Transcript Watcher de forma autónoma, evitando doble locución.
$f9Proc = Get-Process -Name "AntigravityF9" -ErrorAction SilentlyContinue
if ($f9Proc) {
    "[" + (Get-Date).ToString("yyyy-MM-dd HH:mm:ss") + "] AntigravityF9 activo detectado. Autolectura delegada al Watcher residente autónomo." | Out-File -FilePath $dbgFile -Append -Encoding UTF8
    exit 0
}

# Fallback si AntigravityF9 no está activo:
# 1. Verificar si AutoSpeak está activo en speak-config.json
$configFile = Join-Path $PSScriptRoot "speak-config.json"
if (Test-Path $configFile) {
    try {
        $config = Get-Content $configFile -Raw -Encoding UTF8 | ConvertFrom-Json
        if (-not $config.AutoSpeak) {
            "[" + (Get-Date).ToString("yyyy-MM-dd HH:mm:ss") + "] AutoSpeak desactivado. Omitiendo autolectura." | Out-File -FilePath $dbgFile -Append -Encoding UTF8
            exit 0
        }
    } catch {
        exit 0
    }
} else {
    exit 0
}

"[" + (Get-Date).ToString("yyyy-MM-dd HH:mm:ss") + "] AutoSpeak ACTIVO (Fallback Hook). Invocando autolectura para transcript: $TranscriptPath" | Out-File -FilePath $dbgFile -Append -Encoding UTF8

# 2. Delegar ejecución al script rector read-last.ps1
$params = @("-Mode", "last")
if ($TranscriptPath -and (Test-Path $TranscriptPath)) {
    $params += @("-TranscriptPath", $TranscriptPath)
}

& (Join-Path $PSScriptRoot "read-last.ps1") @params
