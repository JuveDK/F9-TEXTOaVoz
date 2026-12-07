# Autostart transcript watcher
$configFile = "D:\PROYECTOS IA\TEXTOaVoz\speak-config.json"
$logFile = "D:\PROYECTOS IA\TEXTOaVoz\watcher.log"

function Log-Watcher([string]$m) {
    "[" + (Get-Date).ToString("yyyy-MM-dd HH:mm:ss") + "] $m" | Out-File -FilePath $logFile -Append -Encoding UTF8
}

Log-Watcher "Iniciando Transcript Watcher local..."

$brainDir = "$env:USERPROFILE\.gemini\antigravity\brain"
$lastHandledStep = -1

while ($true) {
    Start-Sleep -Seconds 2

    # Verificar si AutoSpeak sigue en true
    if (Test-Path $configFile) {
        try {
            $cfg = Get-Content $configFile -Raw -Encoding UTF8 | ConvertFrom-Json
            if (-not $cfg.AutoSpeak) { continue }
        } catch { continue }
    } else { continue }

    # Buscar el transcript más reciente
    $latest = Get-ChildItem -Path $brainDir -Filter "transcript.jsonl" -Recurse -ErrorAction SilentlyContinue | 
              Sort-Object LastWriteTime -Descending | Select-Object -First 1

    if (-not $latest) { continue }

    try {
        $lines = Get-Content $latest.FullName -Tail 15 -Encoding UTF8
        if (-not $lines -or $lines.Count -eq 0) { continue }

        # Buscar la última entrada
        $lastEntry = $null
        for ($i = $lines.Count - 1; $i -ge 0; $i--) {
            if ($lines[$i].Trim()) {
                $item = $lines[$i] | ConvertFrom-Json
                if ($item.type -eq "PLANNER_RESPONSE" -and $item.content -and (-not $item.tool_calls -or $item.tool_calls.Count -eq 0)) {
                    $lastEntry = $item
                    break
                }
            }
        }

        if ($lastEntry -and $lastEntry.step_index -ne $lastHandledStep) {
            # Si se acaba de generar por primera vez en el inicio, ignorar el paso previo
            if ($lastHandledStep -eq -1) {
                $lastHandledStep = $lastEntry.step_index
                Log-Watcher "Sincronizado paso inicial: $lastHandledStep"
                continue
            }

            $lastHandledStep = $lastEntry.step_index
            Log-Watcher "NUEVA RESPUESTA DETECTADA en step $lastHandledStep. Limpiando y reproduciendo..."

            $clean = $lastEntry.content -replace '(?s)```.*?```', ''
            $clean = $clean -replace '(?s)⚡\[CHEQUEO LIN-MJO\]⚡[\s\S]*?---', ''
            $clean = $clean -replace '`[^`]*`', ''
            $clean = $clean -replace '\[([^\]]+)\]\([^\)]+\)', '$1'
            $clean = $clean -replace 'file:///[^\s\)]+', ''
            $clean = $clean -replace '[#*_\-\|~>]', ' '
            $clean = $clean -replace '\s+', ' '
            $clean = $clean.Trim()

            if ($clean.Length -gt 800) {
                $clean = $clean.Substring(0, 800) + " ... y más contenido en pantalla."
            }

            if ($clean.Length -gt 0) {
                Log-Watcher "Llamando a speak.ps1 con Piper..."
                & "D:\PROYECTOS IA\TEXTOaVoz\speak.ps1" -Text $clean
                Log-Watcher "Lectura completada."
            }
        }
    } catch {
        Log-Watcher "Error en watcher loop: $_"
    }
}
