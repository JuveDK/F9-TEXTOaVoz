param(
    [Parameter(Mandatory=$false)]
    [string]$Mode = "last",

    [Parameter(Mandatory=$false)]
    [string]$ConversationId,

    [Parameter(Mandatory=$false)]
    [string]$TranscriptPath,

    [Parameter(Mandatory=$false)]
    [switch]$Auto,

    [Parameter(Mandatory=$false)]
    [switch]$AnnounceContext,

    [Parameter(Mandatory=$false)]
    [string]$Engine,

    [Parameter(Mandatory=$false)]
    [string]$Voice,

    [Parameter(Mandatory=$false)]
    [double]$Rate,

    [Parameter(Mandatory=$false)]
    [double]$Volume,

    [Parameter(Mandatory=$false)]
    [switch]$NoTranslate,

    [Parameter(Mandatory=$false)]
    [switch]$Translate,

    [Parameter(Mandatory=$false)]
    [switch]$DryRun
)

# Helper ligero de traza en f9-hotkey.log para no fallar nunca en silencio
function Write-ReaderLog([string]$msg) {
    try {
        $logPath = Join-Path $PSScriptRoot "f9-hotkey.log"
        $ts = (Get-Date).ToString("yyyy-MM-dd HH:mm:ss.fff")
        Add-Content -Path $logPath -Value "[$ts] [read-last] $msg" -Encoding UTF8 -ErrorAction SilentlyContinue
    } catch {}
}

# ==============================================================================
# CANDADO GLOBAL DE SISTEMA (Global\AntigravitySpeakerLock)
# Evita ejecuciones concurrentes entre F9, autolectura y comandos /leeme
# ==============================================================================
$speakerMutex = $null
$hasSpeakerLock = $false

try {
    $speakerMutex = [System.Threading.Mutex]::new($false, "Global\AntigravitySpeakerLock")
    try {
        $hasSpeakerLock = $speakerMutex.WaitOne(0, $false)
    } catch [System.Threading.AbandonedMutexException] {
        # Si el proceso previo fue detenido con taskkill /F, el hilo actual adquirió la propiedad del mutex
        $hasSpeakerLock = $true
    }
    if (-not $hasSpeakerLock) {
        if ($Auto.IsPresent) {
            exit 0
        } else {
            Write-ReaderLog "Omitido: candado Global\AntigravitySpeakerLock ocupado (otra locucion activa)."
            Write-Warning "Lectura de voz ya en curso (Candado Global\AntigravitySpeakerLock ocupado). Omitiendo lectura concurrente."
            exit 0
        }
    }
} catch {
    try {
        $speakerMutex = [System.Threading.Mutex]::new($false, "AntigravitySpeakerLock")
        try {
            $hasSpeakerLock = $speakerMutex.WaitOne(0, $false)
        } catch [System.Threading.AbandonedMutexException] {
            $hasSpeakerLock = $true
        }
        if (-not $hasSpeakerLock) { exit 0 }
    } catch {}
}

try {

# 1. Cargar configuracion desde speak-config.json
$configFile = Join-Path $PSScriptRoot "speak-config.json"
$config = @{
    Engine = "piper"
    Voice = "es_MX-claude-high"
    Rate = 1.05
    SentenceSilence = 0.18
    Volume = 1.0
    AnnounceOnAuto = $true
    AnnounceOnManual = $true
    ProjectAnnounceCooldownMin = 5.0
    IntroPause = 1.0
}
if (Test-Path $configFile) {
    try {
        $loaded = Get-Content $configFile -Raw -Encoding UTF8 | ConvertFrom-Json
        if ($loaded.Engine) { $config.Engine = $loaded.Engine }
        if ($loaded.Voice) { $config.Voice = $loaded.Voice }
        if ($null -ne $loaded.Rate) { $config.Rate = [double]$loaded.Rate }
        if ($null -ne $loaded.SentenceSilence) { $config.SentenceSilence = [double]$loaded.SentenceSilence }
        if ($null -ne $loaded.Volume) { $config.Volume = [double]$loaded.Volume }
        if ($null -ne $loaded.AnnounceOnAuto) { $config.AnnounceOnAuto = [bool]$loaded.AnnounceOnAuto }
        if ($null -ne $loaded.AnnounceOnManual) { $config.AnnounceOnManual = [bool]$loaded.AnnounceOnManual }
        if ($null -ne $loaded.ProjectAnnounceCooldownMin) { $config.ProjectAnnounceCooldownMin = [double]$loaded.ProjectAnnounceCooldownMin }
        if ($null -ne $loaded.IntroPause) { $config.IntroPause = [double]$loaded.IntroPause }
    } catch {}
}

# 2. Localizar transcript de la conversacion
$geminiRoots = @(
    "$env:USERPROFILE\.gemini\antigravity",
    "$env:USERPROFILE\.gemini\antigravity-ide"
) | Where-Object { Test-Path $_ }

if ($TranscriptPath -and (Test-Path $TranscriptPath)) {
    $transcriptPath = $TranscriptPath
}
elseif (-not $ConversationId) {
    # 2.1 Deteccion del chat ACTIVO en pantalla mediante Electron CDP (si DevToolsActivePort existe)
    $portFile = "$env:APPDATA\Antigravity\DevToolsActivePort"
    if (Test-Path $portFile) {
        try {
            $port = (Get-Content $portFile -ErrorAction Stop)[0].Trim()
            $pages = Invoke-RestMethod -Uri "http://127.0.0.1:$port/json" -TimeoutSec 1 -ErrorAction Stop
            foreach ($p in $pages) {
                if ($p.type -eq "page" -and $p.url -match '/c/([0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12})') {
                    $activeId = $matches[1]
                    foreach ($gRoot in $geminiRoots) {
                        $candidate = Join-Path $gRoot "brain\$activeId\.system_generated\logs\transcript.jsonl"
                        if (Test-Path $candidate) {
                            $transcriptPath = $candidate
                            break
                        }
                    }
                    if ($transcriptPath) { break }
                }
            }
        } catch {}
    }

    # 2.2 Deteccion del chat ACTIVO en pantalla mediante annotations\*.pbtxt (last_user_view_time)
    $bestViewMs = [int64]0
    if (-not $transcriptPath) {
        try {
            $bestAnnTranscript = $null
            $bestAnnTranscriptTicks = [int64]0
            $epochUtc = [datetime]::new(1970, 1, 1, 0, 0, 0, [System.DateTimeKind]::Utc)

            foreach ($gRoot in $geminiRoots) {
                $annDir = Join-Path $gRoot "annotations"
                if (-not (Test-Path $annDir)) { continue }

                $recentPbtxt = Get-ChildItem -Path $annDir -Filter "*.pbtxt" -File -ErrorAction SilentlyContinue |
                               Sort-Object LastWriteTimeUtc -Descending | Select-Object -First 15

                foreach ($f in $recentPbtxt) {
                    $cid = [System.IO.Path]::GetFileNameWithoutExtension($f.Name)
                    if ($cid -notmatch '^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$') { continue }

                    $candidate = Join-Path $gRoot "brain\$cid\.system_generated\logs\transcript.jsonl"
                    if (-not [System.IO.File]::Exists($candidate)) { continue }

                    $viewMs = [int64]0
                    try {
                        $rawAnn = [System.IO.File]::ReadAllText($f.FullName)
                        if ($rawAnn -match 'last_user_view_time\s*:\s*\{[^}]*seconds\s*:\s*(\d+)(?:[^}]*nanos\s*:\s*(\d+))?') {
                            $sec = [int64]$matches[1]
                            $nanos = if ($matches[2]) { [int64]$matches[2] } else { [int64]0 }
                            $viewMs = ($sec * 1000) + [int64]($nanos / 1000000)
                        }
                    } catch {}
                    if ($viewMs -le 0) {
                        $viewMs = [int64](($f.LastWriteTimeUtc - $epochUtc).TotalMilliseconds)
                    }

                    $tTicks = [System.IO.File]::GetLastWriteTimeUtc($candidate).Ticks
                    if ($viewMs -gt $bestViewMs -or ($viewMs -eq $bestViewMs -and $tTicks -gt $bestAnnTranscriptTicks)) {
                        $bestViewMs = $viewMs
                        $bestAnnTranscriptTicks = $tTicks
                        $bestAnnTranscript = $candidate
                    }
                }
            }

            if ($bestAnnTranscript) {
                $transcriptPath = $bestAnnTranscript
            }
        } catch {}
    }

    # 2.3 Fallback / guardia para chats recien creados sin .pbtxt:
    # Buscar directamente el archivo transcript.jsonl mas reciente (ignorando tempmediaStorage u otras carpetas sin transcript)
    try {
        $latestTranscript = $null
        $latestTranscriptTicks = [int64]0
        $latestHasPbtxt = $true

        foreach ($gRoot in $geminiRoots) {
            $brainDir = Join-Path $gRoot "brain"
            if (-not [System.IO.Directory]::Exists($brainDir)) { continue }
            $annDir = Join-Path $gRoot "annotations"

            foreach ($dir in [System.IO.Directory]::EnumerateDirectories($brainDir)) {
                $candidate = Join-Path $dir ".system_generated\logs\transcript.jsonl"
                if ([System.IO.File]::Exists($candidate)) {
                    $ticks = [System.IO.File]::GetLastWriteTimeUtc($candidate).Ticks
                    if ($ticks -gt $latestTranscriptTicks) {
                        $latestTranscriptTicks = $ticks
                        $latestTranscript = $candidate
                        $cid = [System.IO.Path]::GetFileName($dir)
                        $latestHasPbtxt = [System.IO.File]::Exists((Join-Path $annDir "$cid.pbtxt"))
                    }
                }
            }
        }

        if (-not $transcriptPath -and $latestTranscript) {
            $transcriptPath = $latestTranscript
        } elseif ($transcriptPath -and $latestTranscript -and (-not $latestHasPbtxt)) {
            # Si el chat mas reciente en disco aun no tiene .pbtxt y se escribio despues del ultimo chat visto, usarlo
            $epochUtc = [datetime]::new(1970, 1, 1, 0, 0, 0, [System.DateTimeKind]::Utc)
            $latestMs = [int64](([datetime]::new($latestTranscriptTicks, [System.DateTimeKind]::Utc) - $epochUtc).TotalMilliseconds)
            if ($latestMs -gt $bestViewMs) {
                $transcriptPath = $latestTranscript
            }
        }
    } catch {}
} else {
    foreach ($gRoot in $geminiRoots) {
        $candidate = Join-Path $gRoot "brain\$ConversationId\.system_generated\logs\transcript.jsonl"
        if (Test-Path $candidate) {
            $transcriptPath = $candidate
            break
        }
    }
}

if (-not $transcriptPath -or -not (Test-Path $transcriptPath)) {
    Write-ReaderLog "ERROR: No se encontro archivo transcript valido (Mode=$Mode)."
    Write-Warning "No se encontro el archivo transcript."
    exit 1
}

# Funcion para normalizar nombres a pronunciacion natural
function Format-ForSpeech([string]$name) {
    if (-not $name) { return $name }
    if ($name -match '^TEXTOaVoz$') { return "TEXTO a Voz" }
    $name = $name -replace '[-_]', ' '
    $name = $name -creplace '([a-z])([A-Z])', '$1 $2'
    $name = $name -creplace '([A-Z]+)([A-Z][a-z])', '$1 $2'
    $name = $name -replace '\s+', ' '
    return $name.Trim()
}

# Funcion para extraer titulo del proyecto y del chat
function Get-ChatContextInfo([string]$conversationId, [string]$transcriptPath) {
    $project = $null
    $chat = $null

    # 1. Metodo 1: Consulta Electron CDP (Instantaneo, exacto y con nombres oficiales de UI)
    $portFile = "$env:APPDATA\Antigravity\DevToolsActivePort"
    if (Test-Path $portFile) {
        try {
            $port = (Get-Content $portFile -ErrorAction Stop)[0].Trim()
            $pages = Invoke-RestMethod -Uri "http://127.0.0.1:$port/json" -TimeoutSec 1 -ErrorAction Stop
            foreach ($p in $pages) {
                if ($conversationId -and $p.url -match "/c/$conversationId") {
                    $rawTitle = $p.title -replace '\s*-\s*Antigravity\s*$', ''
                    $parts = $rawTitle -split '\s*-\s*'
                    if ($parts.Count -ge 2) {
                        $chat = ($parts[0..($parts.Count - 2)] -join " - ").Trim()
                        $project = $parts[-1].Trim()
                    } else {
                        $chat = $rawTitle.Trim()
                    }
                    break
                }
            }
        } catch {}
    }

    # 1.5 Metodo rapido (0ms): Mapa de workspaces de AntigravityContextHud (chat_workspaces.json)
    if (-not $project -and $conversationId) {
        $wsJson = "$env:LOCALAPPDATA\AntigravityContextHud\chat_workspaces.json"
        if (Test-Path $wsJson) {
            try {
                $wsData = Get-Content $wsJson -Raw -Encoding UTF8 | ConvertFrom-Json
                if ($wsData -and $wsData.models -and $wsData.models.PSObject.Properties[$conversationId]) {
                    $entry = $wsData.models.PSObject.Properties[$conversationId].Value
                    if ($entry.model_name) {
                        $project = [string]$entry.model_name
                    }
                }
            } catch {}
        }
    }

    # 2. Metodo 2: Base de datos oficial de resumenes de Antigravity (conversation_summaries.db)
    if ((-not $project -or -not $chat) -and $conversationId) {
        $dbFile = "$env:USERPROFILE\.gemini\antigravity\conversation_summaries.db"
        if (Test-Path $dbFile) {
            try {
                $pyCmd = "import sqlite3, sys; sys.stdout.reconfigure(encoding='utf-8'); conn = sqlite3.connect(r'$dbFile'); r = conn.execute('SELECT title, workspace_uris FROM conversation_summaries WHERE conversation_id = ?', ('$conversationId',)).fetchone(); print((r[0] if r else '') + '|||' + (r[1] if r else ''))"
                $res = python -c $pyCmd 2>$null
                if ($res -and $res -match '^(.*?)\s*\|\|\|\s*(.*)$') {
                    $dbTitle = $matches[1].Trim()
                    $dbUris = $matches[2].Trim()
                    if (-not $chat -and $dbTitle) { $chat = $dbTitle }
                    if (-not $project -and $dbUris) {
                        if ($dbUris -match 'file:///([^\",\]]+)') {
                            $decoded = [System.Uri]::UnescapeDataString($matches[1]) -replace '/', '\'
                            $project = Split-Path $decoded -Leaf
                        }
                    }
                }
            } catch {}
        }
    }

    # 3. Metodo 3: Archivo de anotaciones de Antigravity (annotations\<id>.pbtxt)
    if (-not $chat -and $conversationId) {
        $pbtxt = "$env:USERPROFILE\.gemini\antigravity\annotations\$conversationId.pbtxt"
        if (Test-Path $pbtxt) {
            try {
                $pbtxtContent = Get-Content $pbtxt -Raw -Encoding UTF8
                if ($pbtxtContent -match 'title:\s*"([^"]+)"') {
                    $chat = $matches[1].Trim()
                }
            } catch {}
        }
    }

    # 4. Metodo 4: Fallback desde la primera linea de solicitud del usuario en el transcript
    if (-not $chat -and $transcriptPath -and (Test-Path $transcriptPath)) {
        try {
            $firstLines = Get-Content $transcriptPath -TotalCount 25 -Encoding UTF8
            foreach ($fl in $firstLines) {
                if ($fl -match '"type"\s*:\s*"USER_INPUT"' -and $fl -match '<USER_REQUEST>\s*([\s\S]*?)(?:</USER_REQUEST>|\n)') {
                    $req = $matches[1].Trim()
                    if ($req.Length -gt 45) { $req = $req.Substring(0, 42) + "..." }
                    $chat = $req
                    break
                }
            }
        } catch {}
    }

    return [PSCustomObject]@{
        Project = if ($project) { $project } else { "Antigravity" }
        Chat = if ($chat) { $chat } else { "Conversacion" }
    }
}

# Funcion para normalizar texto a lenguaje natural hablado fluido
function Sanitize-ForSpeech([string]$text) {
    if (-not $text) { return "" }

    # A. Omitir bloque LIN-MJO si viene separado por --- o al inicio
    $parts = $text -split '(?m)^---+\s*$'
    if ($parts.Count -gt 1 -and $parts[0] -match 'CHEQUEO LIN-MJO') {
        $text = ($parts[1..($parts.Count - 1)] -join "`n`n").Trim()
    } else {
        $text = $text -replace '(?s)^[\s\S]*?\[CHEQUEO LIN-MJO\][\s\S]*?---+', ''
    }
    $text = $text -replace '(?i)\[CHEQUEO LIN-MJO\]', ''

    # B. Omitir bloque final PROJECT_MEMORY.DIFF si existe
    $text = $text -replace '(?s)---+\s*PROJECT_MEMORY\.DIFF\s*---+[\s\S]*$', ''

    # C. Eliminar bloques de codigo multilínea ```...```
    $text = $text -replace '(?s)```.*?```', ''

    # D. Eliminar metadatos XML/sistema y etiquetas HTML conocidas (sin borrar comodines como <Chat> o <Proyecto>)
    $text = $text -replace '(?s)<ADDITIONAL_METADATA>.*?</ADDITIONAL_METADATA>', ''
    $text = $text -replace '(?s)<USER_SETTINGS_CHANGE>.*?</USER_SETTINGS_CHANGE>', ''
    $text = $text -replace '(?s)<SYSTEM_MESSAGE>.*?</SYSTEM_MESSAGE>', ''
    $text = $text -replace '(?s)<CONTEXT_SUMMARY>.*?</CONTEXT_SUMMARY>', ''
    $text = $text -replace '</?(?:USER_REQUEST|Quote|Rule|Skill|Thought|Action)\b[^>]*>', ''
    $text = $text -replace '</?(?:div|span|p|b|i|u|strong|em|table|tr|td|th|tbody|thead|ul|ol|li|h[1-6]|pre|code|details|summary|blockquote|a|hr|br|img|font|section|article|aside|header|footer|nav|button|input|form)\b[^>]*>', ''
    $text = $text -replace '@\[Quote\]', ''

    # E. Eliminar tablas markdown (separadores |---| y barras de alineación)
    $text = $text -replace '(?m)^\s*\|?[\s\-:]+\|[\s\-:\|]*$', ''
    $text = $text -replace '(?m)^\s*\|\s*', ''
    $text = $text -replace '(?m)\s*\|\s*$', ''
    $text = $text -replace '\s*\|\s*', ', '

    # F. Convertir enlaces markdown [Texto legible](url) -> Texto legible
    $text = $text -replace '\[([^\]]+)\]\([^\)]+\)', '$1'

    # G. Checklists interactivos: transformarlos a texto natural
    $text = $text -replace '(?m)^\s*[\*\-]?\s*\[[xX✔]\]\s*', 'Listo, '
    $text = $text -replace '(?m)^\s*[\*\-]?\s*\[\s*\]\s*', 'Pendiente, '

    # H. Limpiar formato markdown bold/italic y viñetas tempranamente para no dejar asteriscos huérfanos
    $text = $text -replace '\*{1,3}([^\*\n]+)\*{1,3}', '$1'
    $text = $text -replace '(?m)^\s*[\*\-]\s+', ''
    $text = $text -replace '\*', ''

    # I. Retirar comillas invertidas de codigo inline
    $text = $text -replace '`', ''

    # J. Transformar pares JSON con explicación humana en la misma línea:
    # Ej: "AutoSpeak": true (Autolectura activada) -> Autolectura activada.
    $text = $text -replace '(?m)^\s*["'']?[a-zA-Z0-9_\-]+["'']?[^\S\r\n]*:[^\S\r\n]*(?:true|false|\d+|"[^"\r\n]*")[^\S\r\n]*\(([^)\r\n]+)\)[^\S\r\n]*$', '$1.'
    $text = $text -replace '(?m)^\s*["'']?[a-zA-Z0-9_\-]+["'']?[^\S\r\n]*:[^\S\r\n]*(?:true|false|\d+|"[^"\r\n]*")[^\S\r\n]*\(([^)\r\n]+)\)', '$1'

    # K. Limpiar PIDs y números de proceso (PID 18884, PID: 20784)
    $text = $text -replace '(?i)\(?\bPID\s*[:=]?\s*\d+\)?', ''

    # L. Limpiar códigos de color hexadecimales (#00E659, #FFFFFF, etc.)
    $text = $text -replace '\s*\(?#[0-9a-fA-F]{3,8}\)?', ''

    # M. Limpiar secuencias repetitivas de dimensiones y resoluciones (16x16, 20x20, 24x24...)
    $text = $text -replace '(?:\b\d{2,4}\s*[xX]\s*\d{2,4}\b[,\s]*){2,}', 'diversas resoluciones '

    # N. Limpiar ejemplos o notas entre paréntesis que contengan URLs o esquemas técnicos
    $text = $text -replace '(?i)\((?:ej\.\s*)?file:///[^\)\r\n]*?[\u2192\u21D2\->]+\s*([^\)]+)\)', '($1)'
    $text = $text -replace '(?i)\((?:ej\.|e\.g\.)\s*[^)]*(?:file:|https?:|\\|\/)[^)]*\)', ''
    $text = $text -replace '\(?file:///[^\)\r\n"''<>]+\)?', ''
    $text = $text -replace '\(https?://[^\)\r\n""]+\)', ''
    $text = $text -replace 'https?://\S+', ''

    # O. Limpiar direcciones de memoria hexadecimales (0x00007FF, 0x80070002)
    $text = $text -replace '\b0x[0-9a-fA-F]{4,16}\b', ''

    # P. Simplificar rutas conocidas de Antigravity y Windows a nombres amigables
    $text = $text -replace '(?i)%USERPROFILE%\\\.gemini\\antigravity\\annotations\\<?[a-z0-9_\-]+>?\.pbtxt', 'el archivo de anotaciones'
    $text = $text -replace '(?i)%USERPROFILE%\\\.gemini\\antigravity\\conversation_summaries\.db', 'la base de datos de resúmenes'
    $text = $text -replace '%[A-Za-z0-9_]+%\\(?:[^\\/\r\n\s"''\)]*\\)*([^\\/\r\n\s"''\)]+)', '$1'
    $text = $text -replace '[a-zA-Z]:\\(?:[^\\/\r\n\s"''\)]*\\)+([^\\/\r\n\s"''\)]+)', '$1'

    # Q. Limpiar UUIDs y comodines de identificación
    $text = $text -replace '\b[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}\b', ''
    $text = $text -replace '(?i)<conversation_id>', 'identificador de conversación'
    $text = $text -replace '(?i)<id>', 'identificador'
    $text = $text -replace '<([a-zA-Z0-9_\-\s]{1,30})>', '$1'
    $text = $text -replace '[<>]', ''

    # R. Omitir paréntesis redundantes que solo contengan nombres de funciones o variables técnicas
    $text = $text -replace '\(\s*(?:Get|Set|Format|Sanitize|Invoke|Add|Split)-[a-zA-Z0-9]+\s*\)', ''
    $text = $text -replace '\(\s*DevToolsActivePort\s*\)', ''

    # S. Normalizar términos técnicos específicos a español fluido (ORDEN CRÍTICO: speak-config antes de speak)
    $text = $text -replace '(?i)\bspeak-config(\.json)?\b', 'la configuración de voz'
    $text = $text -replace '(?i)\bread-last(\.ps1)?\b', 'el script de lectura'
    $text = $text -replace '(?i)\bspeak-hook(\.ps1)?\b', 'el conector de voz'
    $text = $text -replace '(?i)(?<!/)\bspeak(\.ps1)?\b', 'el script de voz'
    $text = $text -replace '(?i)\bconversation_summaries(\.db)?\b', 'la base de datos de resúmenes'
    $text = $text -replace '(?i)\bDevToolsActivePort\b', 'el puerto de depuración'
    $text = $text -replace '(?i)\bworkspace_uris\b', 'la ruta del proyecto'
    $text = $text -replace '(?i)\bGet-ChatContextInfo\b', 'la detección de contexto'
    $text = $text -replace '(?i)\bFormat-ForSpeech\b', 'la normalización de voz'
    $text = $text -replace '(?i)\bSanitize-ForSpeech\b', 'el filtro de lectura'
    $text = $text -replace '(?i)\bpowershell(\.exe)?\b', 'PowerShell'
    $text = $text -replace '(?i)\bAntigravityF9(\.exe)?\b', 'Antigravity'

    # T. Limpiar extensiones de archivo residuales
    $text = $text -replace '(?i)\.(ps1|json|jsonl|pbtxt|db|onnx|exe|dll|xml|yaml|yml|md|py|cs|ts|js|bat|cmd|sh|txt|log|tmp|bak)\b', ''

    # U. Limpiar redundancias donde el término ya estaba explicado en español
    $text = $text -replace '(?i)(Base de Datos(?: Oficial)? de Res[uú]menes)\s*la base de datos de res[uú]menes', '$1'
    $text = $text -replace '(?i)(puerto de depuraci[oó]n(?: activo)?)\s*el puerto de depuraci[oó]n', '$1'
    $text = $text -replace '(?i)(Normalizaci[oó]n Fon[eé]tica)\s*la normalizaci[oó]n de voz', '$1'
    $text = $text -replace '(?i)(la base de datos de res[uú]menes)\s+\1', '$1'
    $text = $text -replace '(?i)(el puerto de depuraci[oó]n)\s+\1', '$1'

    # V. Reemplazar guiones bajos dentro de identificadores por espacios (evita que diga "guión bajo")
    $text = $text -replace '(?<=\w)_(?=\w)', ' '

    # W. Limpiar hashes y tokens alfanuméricos aislados (evita deletreo interminable)
    $text = $text -replace '\b(?=[0-9a-fA-F]*[0-9])(?=[0-9a-fA-F]*[a-fA-F])[0-9a-fA-F]{7,40}\b', ''

    # X. Convertir operadores y unidades técnicas a palabras naturales
    $text = $text -replace '<=\s*', 'menor o igual a '
    $text = $text -replace '>=\s*', 'mayor o igual a '
    $text = $text -replace '<\s*(\d+)', 'menor a $1'
    $text = $text -replace '>\s*(\d+)', 'mayor a $1'
    $text = $text -replace '(?<=\d)\s*ms\b', ' milisegundos'
    $text = $text -replace '(?<=\d)\s*seg\b', ' segundos'
    $text = $text -replace '(?<=\d)\s*%', ' por ciento'
    $text = $text -replace '\$(?:env:)?([a-zA-Z0-9_]+)', '$1'

    # Y. Eliminar corchetes cuadrados y llaves restantes [Texto] -> Texto (evita que diga "corchete" o "llave")
    $text = $text -replace '[\[\]\{\}]', ''

    # Z. Convertir flechas a lenguaje hablado
    $text = $text -replace '[\u2192\u21D2]', ' a '
    $text = $text -replace '(?:\->|=>)', ' a '

    # AA. Limpiar paréntesis vacíos o con solo signos residuales: (), (.), (:), y espacios internos
    $text = $text -replace '\(\s+', '('
    $text = $text -replace '\s+\)', ')'
    $text = $text -replace '\(\s*[\.\,\;\:\-]?\s*\)', ''

    # BB. Normalizar viñetas residuales y guiones conectores
    $text = $text -replace '(?m)^\s*[\u2022\u25CF\*\-]\s+', ''
    $text = $text -replace '\s*[\u2022\u25CF]\s*', ', '
    $text = $text -replace '\s+[-–—]\s+', ', '

    # CC. Quitar encabezados markdown
    $text = $text -replace '(?m)^#+\s*', ''

    # DD. Limpiar comillas innecesarias alrededor de frases cortas ("Texto" -> Texto)
    $text = $text -replace '["'']([^"''\n]{1,60})["'']', '$1'

    # EE. Limpiar contrabarras de rutas residuales (evita que diga "barra invertida")
    $text = $text -replace '(?<=\w)\\(?=\w)', ' '
    $text = $text -replace '\\', ' '

    # FF. Limpiar caracteres gráficos y emojis
    $text = $text -replace '[\u26A1\u2022\u25CF\u251C\u2514\u2500\u2297\u2227\u2228\u00AC\u21D2\u2192\u2190\u2194\u2714\u2716\u26A0\uD83D\uDC49\uD83D\uDC48\uD83D\uDE80\uD83D\uDD25]', ' '
    $text = $text -replace '[_~>\|]', ' '

    # GG. Separar palabras compuestas en CamelCase estándar para dicción fluida (ej. AutoSpeak -> Auto Speak)
    $text = $text -replace '(?i)\bTEXTOaVoz\b', 'TEXTO a Voz'
    $text = $text -creplace '([a-z])([A-Z])', '$1 $2'
    # Guardrail Anti-Bucle / Anti-Repetición / Filtro de Textos de Estado
    $cleanLines = @()
    $prevLine = ""
    $repeatCount = 0
    foreach ($line in ($text -split "`r?`n")) {
        $trimmed = $line.Trim()
        if (-not $trimmed) { $cleanLines += ""; continue }
        if ($trimmed -match '^(?i)(?:ready|done|wait|standing by|listening|listo|hecho|espera|en espera|escuchando|idle|stop|halt)[\.\?!]*$') {
            continue
        }
        if ($trimmed -eq $prevLine) {
            $repeatCount++
            if ($repeatCount -lt 2) { $cleanLines += $line }
        } else {
            $repeatCount = 0
            $prevLine = $trimmed
            $cleanLines += $line
        }
    }
    $text = $cleanLines -join "`n"


    # HH. Puntuación y pausas naturales
    $text = $text -replace "\r\n", "`n"
    $text = $text -replace '(?m)([\p{L}\p{N}\)])\s*$', '$1.'
    $text = $text -replace '(?m)^[ \t]+', ''
    $text = $text -replace '[ \t]+', ' '
    $text = $text -replace ':\.', ':'
    $text = $text -replace '\s+([,\.\?!;:])', '$1'
    $text = $text -replace '([,\.\?!;:])\1+', '$1'
    $text = $text -replace '\n{3,}', "`n`n"

    return $text.Trim()
}

# Helper para detectar si un mensaje de usuario es un comando de voz
function Test-IsSpeakCommand([string]$userText) {
    if (-not $userText) { return $false }
    $clean = $userText
    if ($clean -match '(?s)<USER_REQUEST>\s*([\s\S]*?)\s*</USER_REQUEST>') {
        $clean = $matches[1]
    }
    return [bool]($clean.Trim() -match '(?i)^[/]?(?:leeme|leer|speak)\b')
}

# ==============================================================================
# GESTOR DE MEMORIA DE TURNO INCREMENTAL (Anti-Repetición Multi-Paso)
# Mantiene memoria de los trozos hablados dentro del mismo turno conversacional.
# Se descarta automáticamente al iniciar un nuevo turno de usuario.
# ==============================================================================
$turnStateFile = Join-Path $env:TEMP "antigravity_turn_spoken_state.json"

function Get-TurnState([string]$tPath) {
    if (-not (Test-Path $turnStateFile)) { return $null }
    try {
        $raw = Get-Content $turnStateFile -Raw -Encoding UTF8 -ErrorAction SilentlyContinue
        if (-not $raw) { return $null }
        $map = $raw | ConvertFrom-Json
        if ($map -and $map.PSObject.Properties[$tPath]) {
            return $map.PSObject.Properties[$tPath].Value
        }
    } catch {}
    return $null
}

function Set-TurnState([string]$tPath, [string]$turnId, [string]$spokenText, [int]$chunksCount, [bool]$announced) {
    try {
        $map = @{}
        if (Test-Path $turnStateFile) {
            try {
                $raw = Get-Content $turnStateFile -Raw -Encoding UTF8 -ErrorAction SilentlyContinue
                if ($raw) {
                    $existing = $raw | ConvertFrom-Json
                    if ($existing) {
                        foreach ($p in $existing.PSObject.Properties) {
                            $map[$p.Name] = $p.Value
                        }
                    }
                }
            } catch {}
        }
        $map[$tPath] = [PSCustomObject]@{
            TurnId = $turnId
            SpokenSanitized = $spokenText
            SpokenChunksCount = $chunksCount
            AnnouncedIntro = $announced
            UpdatedAt = (Get-Date).ToString("o")
        }
        $map | ConvertTo-Json -Depth 5 | Set-Content $turnStateFile -Encoding UTF8 -Force
    } catch {}
}

function Get-SpeechDelta([string]$currentSanitized, [string]$prevSpoken) {
    if (-not $currentSanitized -or -not $currentSanitized.Trim()) { return "" }
    if (-not $prevSpoken -or -not $prevSpoken.Trim()) { return $currentSanitized.Trim() }

    $curr = $currentSanitized.Trim()
    $prev = $prevSpoken.Trim()

    if ($curr -eq $prev) { return "" }

    # 1. Si comienza exactamente con lo previamente hablado
    if ($curr.StartsWith($prev)) {
        $delta = $curr.Substring($prev.Length).TrimStart('.', ',', ';', ':', ' ', "`t", "`r", "`n")
        return $delta.Trim()
    }

    # 2. Longest Common Prefix (LCP)
    $minLen = [Math]::Min($curr.Length, $prev.Length)
    $matchLen = 0
    for ($i = 0; $i -lt $minLen; $i++) {
        if ($curr[$i] -eq $prev[$i]) {
            $matchLen++
        } else {
            break
        }
    }

    if ($matchLen -ge 30 -or ($prev.Length -gt 0 -and ($matchLen / $prev.Length) -ge 0.5)) {
        $delta = $curr.Substring($matchLen).TrimStart('.', ',', ';', ':', ' ', "`t", "`r", "`n")
        return $delta.Trim()
    }

    # 3. Aviso de espera temporal previo sustituido por respuesta real
    if ($prev.Length -lt 120 -and $curr.Length -gt 150) {
        return $curr
    }

    # 4. Búsqueda de subcadena
    $idx = $curr.IndexOf($prev)
    if ($idx -ge 0) {
        $after = $curr.Substring($idx + $prev.Length).TrimStart('.', ',', ';', ':', ' ', "`t", "`r", "`n")
        return $after.Trim()
    }

    return $curr
}

# 3. Parsear el transcript en turnos conversacionales
$lines = Get-Content $transcriptPath -Encoding UTF8
$turns = @()
$currentUser = $null
$currentUserStep = 0
$currentUserCreatedAt = ""
$currentAssistant = @()
$currentAssistantSteps = @()

foreach ($line in $lines) {
    if (-not $line.Trim()) { continue }
    try {
        $entry = $line | ConvertFrom-Json
        if ($entry.type -eq "USER_INPUT" -and $entry.source -eq "USER_EXPLICIT") {
            if ($null -ne $currentUser) {
                $turns += [PSCustomObject]@{
                    User = $currentUser
                    UserStep = $currentUserStep
                    UserCreatedAt = $currentUserCreatedAt
                    Assistant = ($currentAssistant -join "`n")
                    AssistantChunks = @($currentAssistant)
                    AssistantSteps = @($currentAssistantSteps)
                }
            }
            $currentUser = $entry.content
            $currentUserStep = if ($entry.step_index) { [int]$entry.step_index } else { 0 }
            $currentUserCreatedAt = if ($entry.created_at) { [string]$entry.created_at } else { "" }
            $currentAssistant = @()
            $currentAssistantSteps = @()
        }
        elseif ($entry.type -eq "ERROR_MESSAGE" -or ($entry.status -and $entry.status -eq "ERROR") -or ($entry.error)) {
            # Guardrail: Si el stream fue interrumpido o hubo error en el turno, descartar texto parcial previo
            $currentAssistant = @()
            $currentAssistantSteps = @()
        }
        elseif ($entry.type -eq "PLANNER_RESPONSE" -and $entry.source -eq "MODEL") {
            # Extraer preguntas interactivas si existen en tool_calls (ej. ask_question)
            $interactivePrompt = ""
            if ($entry.tool_calls) {
                foreach ($tc in $entry.tool_calls) {
                    if ($tc.name -eq "ask_question" -and $tc.args) {
                        $qData = $tc.args.questions
                        if ($qData -is [string]) {
                            try { $qData = $qData | ConvertFrom-Json } catch {}
                        }
                        if ($qData) {
                            foreach ($qItem in $qData) {
                                if ($qItem.question) {
                                    $interactivePrompt += "`nPregunta: " + $qItem.question.Trim()
                                }
                                if ($qItem.options) {
                                    $opts = ($qItem.options | ForEach-Object { $_.ToString().Trim() }) -join ", "
                                    $interactivePrompt += ". Opciones: $opts."
                                }
                            }
                        }
                    }
                }
            }

            $textToAdd = ""
            if ($entry.content) {
                $textToAdd = $entry.content.Trim()
            }
            if ($interactivePrompt) {
                if ($textToAdd) {
                    $textToAdd += "`n" + $interactivePrompt.Trim()
                } else {
                    $textToAdd = $interactivePrompt.Trim()
                }
            }

            # Agregar si no tiene herramientas intermedias, o si tiene una pregunta interactiva (ask_question)
            if (-not $entry.tool_calls -or $entry.tool_calls.Count -eq 0 -or $interactivePrompt) {
                if ($textToAdd) {
                    # Si el texto previo en este turno era solo un aviso de ejecucion/espera de fondo, reemplazar con la respuesta real
                    if ($currentAssistant.Count -gt 0 -and $currentAssistant[-1] -match '(?i)^(?:Ejecutando|Iniciando|Esperando|Procesando|Awaiting)\b' -and $textToAdd.Length -gt 60) {
                        $currentAssistant[-1] = $textToAdd
                        if ($currentAssistantSteps.Count -gt 0) {
                            $currentAssistantSteps[-1] = if ($entry.step_index) { [int]$entry.step_index } else { 0 }
                        }
                    } else {
                        $currentAssistant += $textToAdd
                        $currentAssistantSteps += if ($entry.step_index) { [int]$entry.step_index } else { 0 }
                    }
                }
            }
        }
    } catch {}
}

if ($null -ne $currentUser) {
    $turns += [PSCustomObject]@{
        User = $currentUser
        UserStep = $currentUserStep
        UserCreatedAt = $currentUserCreatedAt
        Assistant = ($currentAssistant -join "`n")
        AssistantChunks = @($currentAssistant)
        AssistantSteps = @($currentAssistantSteps)
    }
}

if ($turns.Count -eq 0) {
    Write-Warning "No hay mensajes en el chat para leer."
    exit 0
}

# 3.1 Filtrar turnos conversacionales reales para que los comandos de voz (/leeme, /leer)
# no desplacen ni consuman los N turnos solicitados por el usuario
$conversationalTurns = @()
for ($tIdx = 0; $tIdx -lt $turns.Count; $tIdx++) {
    $t = $turns[$tIdx]
    $isCmd = Test-IsSpeakCommand $t.User

    # Si es el último turno registrado y es un comando de voz, descartarlo
    if ($tIdx -eq ($turns.Count - 1) -and $isCmd) {
        continue
    }
    # Si un turno anterior fue un comando de voz sin contenido sustancial de asistente, omitirlo
    if ($isCmd -and (-not $t.Assistant -or $t.Assistant -match '(?i)(?:iniciando la lectura|reproduciendo|leyendo los)')) {
        continue
    }
    $conversationalTurns += $t
}
if ($conversationalTurns.Count -eq 0) {
    $conversationalTurns = $turns
}

if ($Mode -eq "noop") {
    return
}

# 4. Determinar que turnos leer segun el modo
$speechBlocks = @()
$suppressIntro = $false

if ($Mode -eq "last" -or $Mode -eq "") {
    # Modo 'last': Lee la última respuesta de Antigravity (F9 y Autolectura al terminar turno)
    $candidateTurn = $null
    for ($i = $conversationalTurns.Count - 1; $i -ge 0; $i--) {
        $t = $conversationalTurns[$i]
        $cleanCandidate = Sanitize-ForSpeech $t.Assistant
        if ($cleanCandidate -or ($t.AssistantChunks -and $t.AssistantChunks.Count -gt 0)) {
            $candidateTurn = $t
            break
        }
    }

    if (-not $candidateTurn) {
        Write-Warning "No se encontro respuesta de asistente para leer."
        exit 0
    }

    $rawTurnKey = "$transcriptPath|$($candidateTurn.UserStep)|$($candidateTurn.UserCreatedAt)|$($candidateTurn.User)"
    $hasher = [System.Security.Cryptography.SHA256]::Create()
    $turnHashBytes = $hasher.ComputeHash([System.Text.Encoding]::UTF8.GetBytes($rawTurnKey))
    $currentTurnId = [System.BitConverter]::ToString($turnHashBytes) -replace '-'

    $turnState = Get-TurnState -tPath $transcriptPath
    $isSameTurn = ($null -ne $turnState) -and ($turnState.TurnId -eq $currentTurnId)

    $fullSanitized = Sanitize-ForSpeech $candidateTurn.Assistant

    if ($Auto.IsPresent) {
        if (-not $isSameTurn) {
            # NUEVO TURNO DE USUARIO: Descartar estado previo y leer desde el inicio
            if (-not $fullSanitized -or -not $fullSanitized.Trim()) {
                Write-Host "Autolectura: Sin texto legible en el primer paso del turno."
                exit 0
            }
            $speechBlocks += $fullSanitized
            Set-TurnState -tPath $transcriptPath -turnId $currentTurnId -spokenText $fullSanitized -chunksCount $candidateTurn.AssistantChunks.Count -announced $true
        } else {
            # CONTINUACIÓN DEL MISMO TURNO: Extraer exclusivamente el nuevo delta no leído
            $prevSpoken = [string]$turnState.SpokenSanitized
            $prevChunksCount = if ($null -ne $turnState.SpokenChunksCount) { [int]$turnState.SpokenChunksCount } else { 0 }

            $deltaText = ""

            # Prioridad 1: Chunks acumulados en steps posteriores de este turno
            if ($candidateTurn.AssistantChunks.Count -gt $prevChunksCount -and $prevChunksCount -ge 0) {
                $newChunks = $candidateTurn.AssistantChunks[$prevChunksCount..($candidateTurn.AssistantChunks.Count - 1)]
                $deltaCandidate = Sanitize-ForSpeech ($newChunks -join "`n")
                if ($deltaCandidate -and $deltaCandidate.Trim()) {
                    $deltaText = $deltaCandidate.Trim()
                }
            }

            # Prioridad 2: Delta por Longest Common Prefix (LCP)
            if (-not $deltaText) {
                $deltaText = Get-SpeechDelta -currentSanitized $fullSanitized -prevSpoken $prevSpoken
            }

            if (-not $deltaText -or -not $deltaText.Trim()) {
                Write-Host "Autolectura omitida: No hay nuevo texto (delta) en este paso del turno."
                exit 0
            }

            $speechBlocks += $deltaText
            # En deltas subsiguientes del mismo turno, no repetir la intro
            $suppressIntro = $true

            Set-TurnState -tPath $transcriptPath -turnId $currentTurnId -spokenText $fullSanitized -chunksCount $candidateTurn.AssistantChunks.Count -announced $true
        }
    } else {
        # MODO MANUAL (Pulsación de tecla F9 o comando /leeme sin -Auto):
        # Reproduce la respuesta completa del turno y actualiza el estado para que el watcher no la re-lea
        if ($fullSanitized) {
            $speechBlocks += $fullSanitized
            Set-TurnState -tPath $transcriptPath -turnId $currentTurnId -spokenText $fullSanitized -chunksCount $candidateTurn.AssistantChunks.Count -announced $true
        }
    }
}
elseif ($Mode -match '^\d+$') {
    # Modo '<N>' (ej. /leeme 1, /leeme 2, /leer 3):
    # Lee exactamente los últimos N turnos conversacionales completos:
    # "Tu dijiste: [pregunta]" y "Respuesta: [respuesta]" por cada turno
    $numTurns = [int]$Mode
    $startIndex = [Math]::Max(0, $conversationalTurns.Count - $numTurns)
    
    for ($i = $startIndex; $i -lt $conversationalTurns.Count; $i++) {
        $u = Sanitize-ForSpeech $conversationalTurns[$i].User
        $a = Sanitize-ForSpeech $conversationalTurns[$i].Assistant
        
        if ($u -and -not (Test-IsSpeakCommand $conversationalTurns[$i].User)) {
            $speechBlocks += "Tu dijiste: $u"
        }
        if ($a) {
            $speechBlocks += "Respuesta: $a"
        }
    }
}
elseif ($Mode -eq "todo" -or $Mode -eq "all") {
    # Modo 'todo': Lee la conversación completa
    for ($i = 0; $i -lt $conversationalTurns.Count; $i++) {
        $u = Sanitize-ForSpeech $conversationalTurns[$i].User
        $a = Sanitize-ForSpeech $conversationalTurns[$i].Assistant
        
        if ($u -and -not (Test-IsSpeakCommand $conversationalTurns[$i].User)) {
            $speechBlocks += "Tu dijiste: $u"
        }
        if ($a) {
            $speechBlocks += "Respuesta: $a"
        }
    }
}

if ($speechBlocks.Count -eq 0) {
    Write-Warning "No se encontro texto legible para reproducir."
    exit 0
}

# Unir texto a sintetizar respetando pausas de parrafo
$finalSpeech = $speechBlocks -join "`n`n"

# ==============================================================================
# MEMORIA DEL ULTIMO PROYECTO LEIDO (Presentar proyecto SOLO si cambia de proyecto)
# ==============================================================================
$lastProjectStateFile = Join-Path $env:TEMP "antigravity_last_spoken_project.json"

function Get-LastSpokenProject() {
    if (-not (Test-Path $lastProjectStateFile)) { return $null }
    try {
        $raw = Get-Content $lastProjectStateFile -Raw -Encoding UTF8 -ErrorAction SilentlyContinue
        if (-not $raw) { return $null }
        return ($raw | ConvertFrom-Json)
    } catch {
        return $null
    }
}

function Set-LastSpokenProject([string]$projectKey, [string]$projectName, [string]$conversationId) {
    try {
        $obj = [PSCustomObject]@{
            ProjectKey = $projectKey
            ProjectName = $projectName
            ConversationId = $conversationId
            UpdatedAt = (Get-Date).ToString("o")
        }
        $obj | ConvertTo-Json -Depth 3 | Set-Content $lastProjectStateFile -Encoding UTF8 -Force
    } catch {}
}

# 4.1 Inyectar anuncio previo SOLO si cambia de lectura a otro proyecto
$isAutoMode = $Auto.IsPresent -or ($TranscriptPath -and $TranscriptPath.Trim())
$announceAllowed = $false
if ($AnnounceContext.IsPresent) {
    $announceAllowed = $true
} elseif ($isAutoMode) {
    $announceAllowed = ($null -eq $config.AnnounceOnAuto) -or [bool]$config.AnnounceOnAuto
} else {
    $announceAllowed = [bool]$config.AnnounceOnManual -or [bool]$config.AnnounceChat -or (($null -eq $config.AnnounceOnManual) -and [bool]$config.AnnounceOnAuto)
}

$cid = $ConversationId
if (-not $cid -and $transcriptPath -match '([0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12})') {
    $cid = $matches[1]
}
$ctx = Get-ChatContextInfo -conversationId $cid -transcriptPath $transcriptPath
$currentProjectName = if ($ctx -and $ctx.Project) { [string]$ctx.Project } else { "Antigravity" }
$currentProjectKey = $currentProjectName.Trim().ToLowerInvariant()

$lastProj = Get-LastSpokenProject
$prevProjectKey = if ($lastProj -and $lastProj.ProjectKey) { ([string]$lastProj.ProjectKey).Trim().ToLowerInvariant() } else { "" }
$projectChanged = (-not $prevProjectKey) -or ($prevProjectKey -ne $currentProjectKey)

$cooldownMin = if ($null -ne $config.ProjectAnnounceCooldownMin) { [double]$config.ProjectAnnounceCooldownMin } else { 5.0 }
$elapsedMin = [double]::PositiveInfinity
if ($lastProj -and $lastProj.UpdatedAt) {
    $parsedDto = [System.DateTimeOffset]::MinValue
    if ([System.DateTimeOffset]::TryParse([string]$lastProj.UpdatedAt, [ref]$parsedDto)) {
        $elapsedMin = ([System.DateTimeOffset]::UtcNow - $parsedDto.ToUniversalTime()).TotalMinutes
        if ($elapsedMin -lt 0) { $elapsedMin = 0.0 }
    }
}
$cooldownExpired = ($elapsedMin -ge $cooldownMin)

# Presentar el proyecto si:
# 1) Cambió a otro proyecto, O
# 2) Pasaron >= 5 minutos (ProjectAnnounceCooldownMin) desde la última lectura del mismo proyecto.
# Si sigue en el mismo proyecto y pasaron < 5 minutos, omitir el anuncio.
$intro = $null
if ($announceAllowed -and ($projectChanged -or $cooldownExpired -or ($AnnounceContext.IsPresent -and -not $suppressIntro))) {
    $spokenProj = Format-ForSpeech $currentProjectName
    if ($spokenProj) {
        $intro = "Proyecto $spokenProj."
    }
}

if ($DryRun.IsPresent) {
    Set-LastSpokenProject -projectKey $currentProjectKey -projectName $currentProjectName -conversationId $cid
    [PSCustomObject]@{
        TranscriptPath = $transcriptPath
        ConversationId = $cid
        Project = $currentProjectName
        PreviousProjectKey = $prevProjectKey
        ProjectChanged = $projectChanged
        ElapsedMin = if ([double]::IsInfinity($elapsedMin)) { -1 } else { [Math]::Round($elapsedMin, 2) }
        CooldownExpired = $cooldownExpired
        Intro = $intro
        Mode = $Mode
        IsAuto = [bool]$isAutoMode
        Preview = if ($finalSpeech.Length -gt 80) { $finalSpeech.Substring(0, 77) + "..." } else { $finalSpeech }
    } | ConvertTo-Json -Compress
    return
}

Set-LastSpokenProject -projectKey $currentProjectKey -projectName $currentProjectName -conversationId $cid

# Parametros finales
$selectedEngine = if ($Engine) { $Engine } elseif ($config.Engine) { $config.Engine } else { "piper" }
$selectedVoice = if ($Voice) { $Voice } else { $config.Voice }
$selectedRate = if ($PSBoundParameters.ContainsKey('Rate')) { $Rate } else { $config.Rate }
$selectedSilence = if ($config.SentenceSilence) { [double]$config.SentenceSilence } else { 0.28 }
$selectedVolume = if ($PSBoundParameters.ContainsKey('Volume')) { $Volume } else { $config.Volume }
$selectedIntroPause = if ($config.IntroPause) { [double]$config.IntroPause } else { 1.0 }

$transParams = @{}
if ($NoTranslate.IsPresent) {
    $transParams['NoTranslate'] = $true
} elseif ($Translate.IsPresent) {
    $transParams['Translate'] = $true
} elseif ($null -ne $config.AutoTranslate -and -not [bool]$config.AutoTranslate) {
    $transParams['NoTranslate'] = $true
}

$previewSpeech = if ($finalSpeech.Length -gt 80) { $finalSpeech.Substring(0, 77) + "..." } else { $finalSpeech }
$deltaTag = if ($isSameTurn) { "[Delta Incremental]" } else { "[Turno Completo]" }
$elapsedStr = if ([double]::IsInfinity($elapsedMin)) { "inf" } else { "$([Math]::Round($elapsedMin, 2))m" }
Write-ReaderLog "Lectura [$Mode] Proyecto=$currentProjectName | Prev=$prevProjectKey | Cambio=$projectChanged | Elapsed=$elapsedStr | CooldownExp=$cooldownExpired | Intro='$intro'"
Write-Host "Iniciando lectura [$Mode] $deltaTag [Proyecto: $currentProjectName | Cambio: $projectChanged | Elapsed: $elapsedStr] - `"$previewSpeech`" (Motor: $selectedEngine, Voz: $selectedVoice)..." -ForegroundColor Cyan
& (Join-Path $PSScriptRoot "speak.ps1") -Text $finalSpeech -IntroText $intro -IntroPause $selectedIntroPause -Voice $selectedVoice -Rate $selectedRate -SentenceSilence $selectedSilence -Volume $selectedVolume -Engine $selectedEngine @transParams
# Refrescar timestamp al terminar de leer para contar los 5 min desde el fin de la lectura
Set-LastSpokenProject -projectKey $currentProjectKey -projectName $currentProjectName -conversationId $cid
} finally {
    if ($hasSpeakerLock -and $speakerMutex) {
        try {
            $speakerMutex.ReleaseMutex()
            $speakerMutex.Dispose()
        } catch {}
    }
}
