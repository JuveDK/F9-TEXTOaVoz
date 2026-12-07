# run-hook.ps1 - Invocado limpiamente por cmd.exe desde hooks.json
$inRaw = [Console]::In.ReadToEnd()
$transcriptPath = $null
if ($inRaw) {
    try {
        $inObj = $inRaw | ConvertFrom-Json
        if ($inObj.transcriptPath) { $transcriptPath = $inObj.transcriptPath }
    } catch {}
}

# 1. Cumplir contrato de hooks devolviendo JSON valido a stdout de inmediato
Write-Output "{}"

# 2. Desacoplar la ejecucion de speak-hook.ps1 en segundo plano sin crear ventana
$argList = "-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File `"D:\PROYECTOS IA\TEXTOaVoz\speak-hook.ps1`""
if ($transcriptPath) {
    $argList += " -TranscriptPath `"$transcriptPath`""
}
$psi = New-Object System.Diagnostics.ProcessStartInfo
$psi.FileName = "powershell.exe"
$psi.Arguments = $argList
$psi.UseShellExecute = $false
$psi.CreateNoWindow = $true
$psi.WindowStyle = [System.Diagnostics.ProcessWindowStyle]::Hidden
[void][System.Diagnostics.Process]::Start($psi)
