param(

    [Parameter(Mandatory=$false, Position=0)]
    [string]$Text,
    [Parameter(Mandatory=$false)]
    [string]$InputFile,
    [Parameter(Mandatory=$false)]
    [string]$Engine,
    [Parameter(Mandatory=$false)]
    [string]$Voice,
    [Parameter(Mandatory=$false)]
    [double]$Rate = 1.0,
    [Parameter(Mandatory=$false)]
    [double]$SentenceSilence = 0.18,
    [Parameter(Mandatory=$false)]
    [double]$LinePause = 0.26,
    [Parameter(Mandatory=$false)]
    [double]$ParagraphPause = 0.40,
    [Parameter(Mandatory=$false)]
    [double]$Volume = 1.0,
    [Parameter(Mandatory=$false)]
    [string]$IntroText,
    [Parameter(Mandatory=$false)]
    [double]$IntroPause = 0.45,
    [Parameter(Mandatory=$false)]
    [string]$ApiKey,
    [Parameter(Mandatory=$false)]
    [switch]$ListVoices,
    [Parameter(Mandatory=$false)]
    [switch]$Translate,
    [Parameter(Mandatory=$false)]
    [switch]$NoTranslate,
    [Parameter(Mandatory=$false)]
    [string]$TranslateEngine
)

# ==============================================================================

# ECUALIZADOR AUTOMÃTICO PCM - Delegado a AntigravityF9 nativo

# ==============================================================================

# La ecualizaciÃ³n se procesa directamente en C# nativo dentro de AntigravityF9.exe

# en tiempo de reproducciÃ³n (PlayWav), eliminando el overhead de 1.2s de compilaciÃ³n JIT.

function Apply-WavEQ([string]$filePath, [string]$preset = "clear") {

    # No-op delegado a AntigravityF9.exe en tiempo de reproducciÃ³n

    return

}

# Funcion para inyectar silencio PCM en WAV (evita clipping al inicio y truncamiento al final)

function Add-WavPadding([string]$filePath, [double]$leadSec = 0.08, [double]$tailSec = 0.25) {

    if (-not (Test-Path $filePath)) { return }

    try {

        $bytes = [System.IO.File]::ReadAllBytes($filePath)

        if ($bytes.Length -lt 44) { return }

        if ([System.Text.Encoding]::ASCII.GetString($bytes, 0, 4) -ne 'RIFF' -or [System.Text.Encoding]::ASCII.GetString($bytes, 8, 4) -ne 'WAVE') { return }

        $sampleRate = [System.BitConverter]::ToInt32($bytes, 24)

        $blockAlign = [System.BitConverter]::ToInt16($bytes, 32)

        if ($sampleRate -le 0 -or $blockAlign -le 0) { return }

        $dataOffset = 12

        while ($dataOffset -lt ($bytes.Length - 8)) {

            $chunkId = [System.Text.Encoding]::ASCII.GetString($bytes, $dataOffset, 4)

            if ($chunkId -eq 'data') {

                $dataOffset += 8

                break

            }

            $cSize = [System.BitConverter]::ToInt32($bytes, $dataOffset + 4)

            if ($cSize -lt 0) { $dataOffset = 44; break }

            $dataOffset += 8 + $cSize

        }

        if ($dataOffset -ge $bytes.Length) { $dataOffset = 44 }

        $leadLen = [int]($sampleRate * $blockAlign * $leadSec)

        $leadLen -= ($leadLen % $blockAlign)

        $tailLen = [int]($sampleRate * $blockAlign * $tailSec)

        $tailLen -= ($tailLen % $blockAlign)

        $totalAdded = $leadLen + $tailLen

        $newBytes = New-Object byte[] ($bytes.Length + $totalAdded)

        # 1. Cabecera RIFF hasta el inicio de datos PCM

        [System.Buffer]::BlockCopy($bytes, 0, $newBytes, 0, $dataOffset)
        # 2. Silencio inicial (newBytes ya inicializado en ceros)

        # 3. Audio original

        $dataLen = $bytes.Length - $dataOffset

        [System.Buffer]::BlockCopy($bytes, $dataOffset, $newBytes, $dataOffset + $leadLen, $dataLen)
        # 4. Silencio final (ceros al final)

        # 5. Ajustar tamaños RIFF reales (corrige incluso cabeceras streaming 0xFFFFFFFF de xAI /v1/tts)

        $newChunkSize = $newBytes.Length - 8

        $newSubchunk2Size = $dataLen + $totalAdded

        [System.Buffer]::BlockCopy([System.BitConverter]::GetBytes($newChunkSize), 0, $newBytes, 4, 4)
        [System.Buffer]::BlockCopy([System.BitConverter]::GetBytes($newSubchunk2Size), 0, $newBytes, ($dataOffset - 4), 4)
        [System.IO.File]::WriteAllBytes($filePath, $newBytes)
    } catch {}

}

# Funcion para dividir texto en bloques respetando cada salto de linea y parrafo con su pausa PCM real
function Split-TextIntoChunks([string]$text, [int]$maxWords = 28, [double]$sentencePause = 0.28, [double]$linePause = 0.45, [double]$paragraphPause = 0.65) {
    if (-not $text) { return @() }
    $normalized = $text -replace "`r`n", "`n"
    $rawLines = @($normalized -split "`n")

    # Conservar cada linea no vacia marcando si le sigue una linea en blanco (cambio de parrafo)
    $lineEntries = @()
    for ($li = 0; $li -lt $rawLines.Count; $li++) {
        $trimmed = "$($rawLines[$li])".Trim()
        if (-not $trimmed) { continue }

        $hasBlankAfter = $false
        $nextIdx = $li + 1
        while ($nextIdx -lt $rawLines.Count -and -not "$($rawLines[$nextIdx])".Trim()) {
            $hasBlankAfter = $true
            $nextIdx++
        }

        $lineEntries += [PSCustomObject]@{
            Text = $trimmed
            PauseAfter = if ($hasBlankAfter) { $paragraphPause } else { $linePause }
        }
    }

    $chunks = @()
    foreach ($entry in $lineEntries) {
        # Dividir solo dentro de la misma linea si excede maxWords (nunca fusionar lineas distintas)
        $rawParts = @([System.Text.RegularExpressions.Regex]::Split($entry.Text, '(?<=[.?!:;])\s+') | Where-Object { $_.Trim() })
        $lineChunks = @()
        $current = ""

        foreach ($part in $rawParts) {
            $p = "$part".Trim()
            if (-not $p) { continue }

            if (-not $current) {
                $current = $p
            } else {
                $wordsCurrent = ($current -split '\s+').Count
                $wordsPart = ($p -split '\s+').Count
                if ($wordsCurrent + $wordsPart -le $maxWords) {
                    $current += " " + $p
                } else {
                    $lineChunks += $current
                    $current = $p
                }
            }
        }
        if ($current) {
            $lineChunks += $current
        }

        for ($ci = 0; $ci -lt $lineChunks.Count; $ci++) {
            $isEndOfLine = ($ci -eq ($lineChunks.Count - 1))
            $chunks += [PSCustomObject]@{
                Text = $lineChunks[$ci]
                PauseAfter = if ($isEndOfLine) { [double]$entry.PauseAfter } else { [double]$sentencePause }
                IsIntro = $false
            }
        }
    }

    return $chunks
}

# 1. Cargar configuración de speak-config.json

$configFile = Join-Path $PSScriptRoot "speak-config.json"

$config = @{

    Engine = "piper"

    Voice = "es_MX-claude-high"

    Rate = 1.05

    SentenceSilence = 0.28

    LinePause = 0.45

    ParagraphPause = 0.65

    Volume = 1.0

    AutoSpeak = $false

    IntroPause = 1.0

    EQPreset = "clear"

    GrokApiKey = ""

    GrokModel = "grok-tts"

    GrokVoice = "eve"

    AutoTranslate = $true

    TranslateEngine = "google"

    AnnounceTranslation = $false

}

if (Test-Path $configFile) {

    try {

        $loaded = Get-Content $configFile -Raw -Encoding UTF8 | ConvertFrom-Json

        if ($loaded.Engine) { $config.Engine = $loaded.Engine }

        if ($loaded.Voice) { $config.Voice = $loaded.Voice }

        if ($null -ne $loaded.Rate) { $config.Rate = [double]$loaded.Rate }

        if ($null -ne $loaded.SentenceSilence) { $config.SentenceSilence = [double]$loaded.SentenceSilence }

        if ($null -ne $loaded.LinePause) { $config.LinePause = [double]$loaded.LinePause }

        if ($null -ne $loaded.ParagraphPause) { $config.ParagraphPause = [double]$loaded.ParagraphPause }

        if ($null -ne $loaded.Volume) { $config.Volume = [double]$loaded.Volume }

        if ($null -ne $loaded.AutoSpeak) { $config.AutoSpeak = [bool]$loaded.AutoSpeak }

        if ($null -ne $loaded.IntroPause) { $config.IntroPause = [double]$loaded.IntroPause }

        if ($loaded.EQPreset) { $config.EQPreset = $loaded.EQPreset }

        if ($loaded.GrokApiKey) { $config.GrokApiKey = $loaded.GrokApiKey }

        elseif ($loaded.XaiApiKey) { $config.GrokApiKey = $loaded.XaiApiKey }

        if ($loaded.GrokModel) { $config.GrokModel = $loaded.GrokModel }

        if ($loaded.GrokVoice) { $config.GrokVoice = $loaded.GrokVoice }

        if ($null -ne $loaded.AutoTranslate) { $config.AutoTranslate = [bool]$loaded.AutoTranslate }

        if ($loaded.TranslateEngine) { $config.TranslateEngine = $loaded.TranslateEngine }

        if ($null -ne $loaded.AnnounceTranslation) { $config.AnnounceTranslation = [bool]$loaded.AnnounceTranslation }

    } catch {}

}

# 2. Rutas del motor Piper

$piperDir = Join-Path $PSScriptRoot "piper"

$piperExe = Join-Path $piperDir "piper.exe"

$piperVoicesDir = Join-Path $piperDir "voices"

$espeakDir = Join-Path $piperDir "espeak-ng-data"

# Parámetros seleccionados

$selectedEngine = if ($PSBoundParameters.ContainsKey('Engine') -and $Engine) { $Engine.ToLowerInvariant().Trim() } else { $config.Engine.ToLowerInvariant().Trim() }

if ($selectedEngine -eq "xai") { $selectedEngine = "grok" }

$selectedVoiceName = if ($PSBoundParameters.ContainsKey('Voice')) { $Voice } else { $config.Voice }

$selectedRate = if ($PSBoundParameters.ContainsKey('Rate')) { $Rate } else { $config.Rate }

$selectedSentenceSilence = if ($PSBoundParameters.ContainsKey('SentenceSilence')) { $SentenceSilence } else { $config.SentenceSilence }

$selectedLinePause = if ($PSBoundParameters.ContainsKey('LinePause')) { $LinePause } elseif ($null -ne $config.LinePause) { [double]$config.LinePause } else { 0.45 }

$selectedParagraphPause = if ($PSBoundParameters.ContainsKey('ParagraphPause')) { $ParagraphPause } elseif ($null -ne $config.ParagraphPause) { [double]$config.ParagraphPause } else { 0.65 }

$selectedVolume = if ($PSBoundParameters.ContainsKey('Volume')) { $Volume } else { $config.Volume }

$selectedIntroPause = if ($PSBoundParameters.ContainsKey('IntroPause')) { $IntroPause } elseif ($null -ne $config.IntroPause) { [double]$config.IntroPause } else { 1.0 }

$selectedEQPreset = if ($config.EQPreset) { $config.EQPreset } else { "clear" }

$selectedGrokKey = if ($PSBoundParameters.ContainsKey('ApiKey') -and $ApiKey) { $ApiKey } elseif ($config.GrokApiKey) { $config.GrokApiKey } elseif ($env:XAI_API_KEY) { $env:XAI_API_KEY } elseif ($env:GROK_API_KEY) { $env:GROK_API_KEY } else { "" }

if ($selectedGrokKey) {

    $selectedGrokKey = $selectedGrokKey.Trim() -replace '^(xai\s*:\s*|xai\s+|grok\s*:\s*|grok\s+)', ''

}

$selectedGrokModel = if ($config.GrokModel) { $config.GrokModel } else { "grok-tts" }

$selectedGrokVoice = if ($config.GrokVoice) { $config.GrokVoice } else { "eve" }

# Listar voces si se pide

if ($ListVoices) {

    Write-Output "=== VOCES PIPER (NEURONAL LOCAL ONNX) ==="

    if (Test-Path $piperVoicesDir) {

        Get-ChildItem -Path $piperVoicesDir -Filter "*.onnx" | ForEach-Object {

            [PSCustomObject]@{
                Motor = "Piper (Neuronal)"

                Nombre = $_.BaseName

                Archivo = $_.Name

            }

        } | Format-Table -AutoSize

    } else {

        Write-Output "No hay modelos Piper en $piperVoicesDir"

    }

    Write-Output "`n=== VOCES GROK / xAI (CLOUD - MULTILINGÜE ESPAÑOL) ==="

    [PSCustomObject]@{ Motor = "Grok (xAI)"; Nombre = "iris"; Genero = "Femenino"; Estilo = "Amigable y encantadora"; Idiomas = "Español / Multilingüe" }
    [PSCustomObject]@{ Motor = "Grok (xAI)"; Nombre = "eve"; Genero = "Femenino"; Estilo = "Energética y animada"; Idiomas = "Español / Multilingüe" }
    [PSCustomObject]@{ Motor = "Grok (xAI)"; Nombre = "ara"; Genero = "Femenino"; Estilo = "Cálida y conversacional"; Idiomas = "Español / Multilingüe" }
    [PSCustomObject]@{ Motor = "Grok (xAI)"; Nombre = "luna"; Genero = "Femenino"; Estilo = "Gentil y pausada"; Idiomas = "Español / Multilingüe" }
    [PSCustomObject]@{ Motor = "Grok (xAI)"; Nombre = "carina"; Genero = "Femenino"; Estilo = "Suave y empática"; Idiomas = "Español / Multilingüe" }
    [PSCustomObject]@{ Motor = "Grok (xAI)"; Nombre = "celeste"; Genero = "Femenino"; Estilo = "Compasiva y segura"; Idiomas = "Español / Multilingüe" }
    [PSCustomObject]@{ Motor = "Grok (xAI)"; Nombre = "aurora"; Genero = "Femenino"; Estilo = "Serena y radiante"; Idiomas = "Español / Multilingüe" }
    [PSCustomObject]@{ Motor = "Grok (xAI)"; Nombre = "liora"; Genero = "Femenino"; Estilo = "Calma y luminosa"; Idiomas = "Español / Multilingüe" }
    [PSCustomObject]@{ Motor = "Grok (xAI)"; Nombre = "ursa"; Genero = "Femenino"; Estilo = "Cálida y firme"; Idiomas = "Español / Multilingüe" }
    [PSCustomObject]@{ Motor = "Grok (xAI)"; Nombre = "lumen"; Genero = "Femenino"; Estilo = "Articulada y envolvente"; Idiomas = "Español / Multilingüe" }
    [PSCustomObject]@{ Motor = "Grok (xAI)"; Nombre = "lux"; Genero = "Femenino"; Estilo = "Brillante y clara"; Idiomas = "Español / Multilingüe" }
    [PSCustomObject]@{ Motor = "Grok (xAI)"; Nombre = "leo"; Genero = "Masculino"; Estilo = "Autoritario y firme"; Idiomas = "Español / Multilingüe" }
    [PSCustomObject]@{ Motor = "Grok (xAI)"; Nombre = "rex"; Genero = "Masculino"; Estilo = "Claro y profesional"; Idiomas = "Español / Multilingüe" }
    [PSCustomObject]@{ Motor = "Grok (xAI)"; Nombre = "sal"; Genero = "Masculino"; Estilo = "Suave y equilibrado"; Idiomas = "Español / Multilingüe" }
    [PSCustomObject]@{ Motor = "Grok (xAI)"; Nombre = "altair"; Genero = "Masculino"; Estilo = "Elegante y refinado"; Idiomas = "Español / Multilingüe" }
    [PSCustomObject]@{ Motor = "Grok (xAI)"; Nombre = "atlas"; Genero = "Masculino"; Estilo = "Seguro y profundo"; Idiomas = "Español / Multilingüe" }
    [PSCustomObject]@{ Motor = "Grok (xAI)"; Nombre = "castor"; Genero = "Masculino"; Estilo = "Carismático y cercano"; Idiomas = "Español / Multilingüe" }
    [PSCustomObject]@{ Motor = "Grok (xAI)"; Nombre = "cosmo"; Genero = "Masculino"; Estilo = "Curioso y dinámico"; Idiomas = "Español / Multilingüe" }
    [PSCustomObject]@{ Motor = "Grok (xAI)"; Nombre = "helios"; Genero = "Masculino"; Estilo = "Energético y versátil"; Idiomas = "Español / Multilingüe" }
    [PSCustomObject]@{ Motor = "Grok (xAI)"; Nombre = "helix"; Genero = "Masculino"; Estilo = "Audaz y dinámico"; Idiomas = "Español / Multilingüe" }
    [PSCustomObject]@{ Motor = "Grok (xAI)"; Nombre = "kepler"; Genero = "Masculino"; Estilo = "Carismático e inventivo"; Idiomas = "Español / Multilingüe" }
    [PSCustomObject]@{ Motor = "Grok (xAI)"; Nombre = "naksh"; Genero = "Masculino"; Estilo = "Cálido y reflexivo"; Idiomas = "Español / Multilingüe" }
    [PSCustomObject]@{ Motor = "Grok (xAI)"; Nombre = "orion"; Genero = "Masculino"; Estilo = "Cinematográfico y resonante"; Idiomas = "Español / Multilingüe" }
    [PSCustomObject]@{ Motor = "Grok (xAI)"; Nombre = "perseus"; Genero = "Masculino"; Estilo = "Firme y expresivo"; Idiomas = "Español / Multilingüe" }
    [PSCustomObject]@{ Motor = "Grok (xAI)"; Nombre = "rigel"; Genero = "Masculino"; Estilo = "Preciso y profesional"; Idiomas = "Español / Multilingüe" }
    [PSCustomObject]@{ Motor = "Grok (xAI)"; Nombre = "sirius"; Genero = "Masculino"; Estilo = "Ágil e ingenioso"; Idiomas = "Español / Multilingüe" }
    [PSCustomObject]@{ Motor = "Grok (xAI)"; Nombre = "zagan"; Genero = "Masculino"; Estilo = "Potente y dramático"; Idiomas = "Español / Multilingüe" }
    [PSCustomObject]@{ Motor = "Grok (xAI)"; Nombre = "zenith"; Genero = "Masculino"; Estilo = "Enfocado y directo"; Idiomas = "Español / Multilingüe" }
    Write-Output "`n=== VOCES WINDOWS ONECORE ==="

    [PSCustomObject]@{ Motor = "Windows"; Nombre = "Pablo"; Genero = "Masculino" }
    [PSCustomObject]@{ Motor = "Windows"; Nombre = "Laura"; Genero = "Femenino" }
    [PSCustomObject]@{ Motor = "Windows"; Nombre = "Helena"; Genero = "Femenino" }
    return

}

if (-not $Text -and $InputFile -and (Test-Path $InputFile)) {

    try {

        $Text = [System.IO.File]::ReadAllText($InputFile, [System.Text.Encoding]::UTF8)

    } catch {}

}

if (-not $Text -and $Input) {

    $Text = ($Input | Out-String).Trim()

}

if (-not $Text) {

    Write-Warning "No se especifico ningun texto para hablar (-Text o -InputFile)."

    return

}

# Candado Global del Sistema para ejecuciones directas de speak.ps1

$speakMutex = $null

$hasSpeakLock = $false

try {

    $speakMutex = [System.Threading.Mutex]::new($false, "Global\AntigravitySpeakerLock")

    $hasSpeakLock = $speakMutex.WaitOne(0, $false)

    if (-not $hasSpeakLock) {

        Write-Warning "Locución en curso (Global\AntigravitySpeakerLock ocupado). Omitiendo."

        return

    }

} catch {

    try {

        $speakMutex = [System.Threading.Mutex]::new($false, "AntigravitySpeakerLock")

        $hasSpeakLock = $speakMutex.WaitOne(0, $false)

        if (-not $hasSpeakLock) { return }

    } catch {}

}

try {

# ==============================================================================

# COMUNICACIÓN ACÚSTICA (Bips de estado F8/F9: Inicio, Traducción Google, Listo)

# ==============================================================================

function Send-F9Beep([string]$type) {

    try {

        $pipe = [System.IO.Pipes.NamedPipeClientStream]::new(".", "AntigravityF9_Command", [System.IO.Pipes.PipeDirection]::Out)

        $pipe.Connect(60)

        $writer = [System.IO.StreamWriter]::new($pipe, [System.Text.Encoding]::UTF8)

        $writer.WriteLine("BEEP:$type")

        $writer.Flush()

        $writer.Dispose()

        $pipe.Dispose()

    } catch {

        try {

            $exe = Join-Path $PSScriptRoot "AntigravityF9.exe"

            if (Test-Path $exe) {

                Start-Process -FilePath $exe -ArgumentList "-Beep $type" -NoNewWindow

            }

        } catch {}

    }

}

# ==============================================================================

# MOTOR DE TRADUCCION DUAL A ESPANOL (Google GTX / Modelo IA Gemini Flash)

# ==============================================================================

function Invoke-GoogleTranslateToSpanish([string]$rawText, [switch]$SkipBeep) {

    if ([string]::IsNullOrWhiteSpace($rawText) -or $rawText -notmatch '\p{L}{2,}') {

        return [PSCustomObject]@{ Text = $rawText; WasTranslated = $false; Lang = "es" }

    }

    try {

        if ($rawText.Length -le 3500) {

            $body = @{

                client = "gtx"

                sl     = "auto"

                tl     = "es"

                dt     = "t"

                q      = $rawText

            }

            $res = Invoke-RestMethod -Uri "https://translate.googleapis.com/translate_a/single" -Method Post -Body $body -TimeoutSec 4 -ErrorAction Stop

            $detected = "$($res[2])"

            if ($detected -and $detected -ne "es") {

                if (-not $SkipBeep.IsPresent) { Send-F9Beep "translate" }

                $translated = ""

                foreach ($item in $res[0]) {

                    if ($item -and $item[0]) { $translated += $item[0] }

                }

                if (-not [string]::IsNullOrWhiteSpace($translated)) {

                    return [PSCustomObject]@{

                        Text = $translated

                        WasTranslated = $true

                        Lang = $detected

                    }

                }

            }

            return [PSCustomObject]@{ Text = $rawText; WasTranslated = $false; Lang = if ($detected) { $detected } else { "es" } }

        }

        # Texto extenso (>3500 chars): traducir por parrafos

        $paragraphs = $rawText -split "(\r?\n\r?\n)"

        $translatedParts = @()

        $wasAnyTranslated = $false

        $overallLang = "es"

        foreach ($p in $paragraphs) {

            if ([string]::IsNullOrWhiteSpace($p) -or $p -notmatch '\p{L}{2,}') {

                $translatedParts += $p

                continue

            }

            try {

                $body = @{

                    client = "gtx"

                    sl     = "auto"

                    tl     = "es"

                    dt     = "t"

                    q      = $p

                }

                $res = Invoke-RestMethod -Uri "https://translate.googleapis.com/translate_a/single" -Method Post -Body $body -TimeoutSec 4 -ErrorAction Stop

                $detected = "$($res[2])"

                if ($detected -and $detected -ne "es") {

                    if (-not $wasAnyTranslated -and -not $SkipBeep.IsPresent) {

                        Send-F9Beep "translate"

                    }

                    $wasAnyTranslated = $true

                    $overallLang = $detected

                    $transP = ""

                    foreach ($item in $res[0]) {

                        if ($item -and $item[0]) { $transP += $item[0] }

                    }

                    $translatedParts += $transP

                } else {

                    $translatedParts += $p

                }

            } catch {

                $translatedParts += $p

            }

        }

        return [PSCustomObject]@{

            Text = ($translatedParts -join "")

            WasTranslated = $wasAnyTranslated

            Lang = $overallLang

        }

    } catch {

        return [PSCustomObject]@{ Text = $rawText; WasTranslated = $false; Lang = "unknown" }

    }

}

function Invoke-ModelTranslateToSpanish([string]$rawText) {

    if ([string]::IsNullOrWhiteSpace($rawText) -or $rawText -notmatch '\p{L}{2,}') {

        return [PSCustomObject]@{ Text = $rawText; WasTranslated = $false; Lang = "es" }

    }

    $apiKey = [System.Environment]::GetEnvironmentVariable("GEMINI_API_KEY", "User")

    if (-not $apiKey) { $apiKey = [System.Environment]::GetEnvironmentVariable("GEMINI_API_KEY", "Machine") }

    if (-not $apiKey) { $apiKey = $env:GEMINI_API_KEY }

    if (-not $apiKey) {

        # Fallback a Google GTX si no hay clave del modelo

        return (Invoke-GoogleTranslateToSpanish -rawText $rawText)

    }

    try {

        Send-F9Beep "translate"

        $model = "gemini-3.5-flash"

        $url = "https://generativelanguage.googleapis.com/v1beta/models/${model}:generateContent?key=$apiKey"

        $prompt = @"
Traduce el siguiente texto al espanol. Devuelve UNICAMENTE la traduccion exacta, sin notas, sin explicaciones y sin comillas:

[TEXTO]
$rawText
[/TEXTO]
"@

        $body = @{

            contents = @(

                @{

                    parts = @(

                        @{ text = $prompt }

                    )

                }

            )

            generationConfig = @{

                temperature = 0.0

                maxOutputTokens = 2048

            }

        } | ConvertTo-Json -Depth 5

        $res = Invoke-RestMethod -Uri $url -Method Post -Body $body -ContentType "application/json; charset=utf-8" -TimeoutSec 5 -ErrorAction Stop

        if ($res -and $res.candidates -and $res.candidates[0].content.parts[0].text) {

            $translated = $res.candidates[0].content.parts[0].text.Trim()

            if (-not [string]::IsNullOrWhiteSpace($translated)) {

                $wasTrans = ($translated -ne $rawText)

                return [PSCustomObject]@{

                    Text = $translated

                    WasTranslated = $wasTrans

                    Lang = "model-ia"

                }

            }

        }

        return [PSCustomObject]@{ Text = $rawText; WasTranslated = $false; Lang = "es" }

    } catch {

        # Fallback de resiliencia: si el modelo falla o da timeout, intentar Google GTX sin emitir segundo bip

        return (Invoke-GoogleTranslateToSpanish -rawText $rawText -SkipBeep)

    }

}

function Test-IsProbablySpanish([string]$text) {

    if ([string]::IsNullOrWhiteSpace($text)) { return $true }

    $accentRegex = "[\u00e1\u00e9\u00ed\u00f3\u00fa\u00c1\u00c9\u00cd\u00d3\u00da\u00f1\u00d1\u00bf\u00a1]"

    $commonWords = "\b(el|la|los|las|de|del|en|un|una|unos|unas|que|por|para|con|este|esta|esto|estos|estas|como|pero|mas|muy|cuando|donde|todo|todos|toda|todas|amigo|amigos|hola|gracias|bueno|bien|si|no|ya|nada|es|son|fue|ser|estar|hacer|tiene|tienen|vamos|puedes|porfavor)\b"

    if ($text -match $accentRegex) {

        $m = [regex]::Matches($text, $commonWords, [System.Text.RegularExpressions.RegexOptions]::IgnoreCase)

        if ($m.Count -ge 1) { return $true }

    }

    $m = [regex]::Matches($text, $commonWords, [System.Text.RegularExpressions.RegexOptions]::IgnoreCase)

    $w = [regex]::Matches($text, "\b[a-zA-Z\u0080-\uFFFF]+\b")

    if ($w.Count -gt 0 -and ($m.Count / $w.Count) -ge 0.12) { return $true }

    return $false

}

function Invoke-GroqTranslateToSpanish([string]$rawText) {

    if ([string]::IsNullOrWhiteSpace($rawText) -or $rawText -notmatch '[a-zA-Z\u0080-\uFFFF]{2,}') {

        return [PSCustomObject]@{ Text = $rawText; WasTranslated = $false; Lang = "es" }

    }

    $groqKey = $config.GroqApiKey

    if (-not $groqKey) {

        $wisprConfig = "D:\PROYECTOS IA\WisprMEMORIAx\config.json"

        if (Test-Path $wisprConfig) {

            try {

                $wc = Get-Content -Raw -Path $wisprConfig | ConvertFrom-Json

                if ($wc.groq_api_key) { $groqKey = $wc.groq_api_key }

            } catch {}

        }

    }

    if (-not $groqKey -and $env:GROQ_API_KEY) {
        $groqKey = $env:GROQ_API_KEY
    }

    try {

        Send-F9Beep "translate"

        $groqModel = if ($config.GroqTranslateModel) { $config.GroqTranslateModel } else { "qwen/qwen3.8-27b" }

        $body = @{

            model = $groqModel

            messages = @(

                @{ role = "system"; content = "Eres un traductor profesional. Traduce directamente a espanol nativo. Devuelve UNICAMENTE la traduccion exacta, sin notas, sin comillas y sin explicaciones." },

                @{ role = "user"; content = $rawText }

            )

            temperature = 0.0

            max_tokens = 2048

        } | ConvertTo-Json -Depth 5

        $headers = @{

            "Authorization" = "Bearer $groqKey"

            "Content-Type" = "application/json"

        }

        $res = Invoke-RestMethod -Uri "https://api.groq.com/openai/v1/chat/completions" -Method Post -Body $body -Headers $headers -TimeoutSec 5 -ErrorAction Stop

        if ($res -and $res.choices -and $res.choices[0].message.content) {

            $translated = $res.choices[0].message.content.Trim()

            if (-not [string]::IsNullOrWhiteSpace($translated)) {

                $wasTrans = ($translated -ne $rawText)

                return [PSCustomObject]@{

                    Text = $translated

                    WasTranslated = $wasTrans

                    Lang = "groq-ia"

                }

            }

        }

        return [PSCustomObject]@{ Text = $rawText; WasTranslated = $false; Lang = "es" }

    } catch {

        # Fallback de resiliencia inmediato a Google GTX sin repetir el bip

        return (Invoke-GoogleTranslateToSpanish -rawText $rawText -SkipBeep)

    }

}

function Invoke-LocalMarianTranslateToSpanish([string]$rawText) {

    if ([string]::IsNullOrWhiteSpace($rawText) -or $rawText -notmatch '[a-zA-Z\u0080-\uFFFF]{2,}') {

        return [PSCustomObject]@{ Text = $rawText; WasTranslated = $false; Lang = "es" }

    }

    Send-F9Beep "translate"

    # 1. Intentar traducción inmediata por TCP Socket en memoria (Servidor local en RAM 58291, latencia ~400-600ms)
    try {
        $tcp = New-Object System.Net.Sockets.TcpClient
        $iar = $tcp.BeginConnect("127.0.0.1", 58291, $null, $null)
        if ($iar.AsyncWaitHandle.WaitOne(200, $false)) {
            $tcp.EndConnect($iar)
            $stream = $tcp.GetStream()
            $stream.ReadTimeout = 4000
            $stream.WriteTimeout = 2000
            $utf8 = New-Object System.Text.UTF8Encoding($false)
            $writer = New-Object System.IO.StreamWriter($stream, $utf8)
            $reader = New-Object System.IO.StreamReader($stream, $utf8)

            $jsonReq = (@{ text = $rawText } | ConvertTo-Json -Compress)
            $writer.WriteLine($jsonReq)
            $writer.Flush()

            $respLine = $reader.ReadLine()
            $tcp.Close()

            if (-not [string]::IsNullOrWhiteSpace($respLine)) {
                $respObj = $respLine | ConvertFrom-Json
                if ($respObj.translated) {
                    $tr = $respObj.translated.Trim()
                    return [PSCustomObject]@{
                        Text = $tr
                        WasTranslated = ($tr -ne $rawText)
                        Lang = "marian-local"
                    }
                }
            }
        } else {
            $tcp.Close()
        }
    } catch {}

    # 2. Fallback a script CLI si el servidor en RAM no estuviese activo
    $pyScript = Join-Path $PSScriptRoot "local_translate.py"

    if (-not (Test-Path $pyScript)) {

        return (Invoke-GoogleTranslateToSpanish -rawText $rawText -SkipBeep)

    }

    try {

        $tempInput = [System.IO.Path]::GetTempFileName()

        [System.IO.File]::WriteAllText($tempInput, $rawText, [System.Text.Encoding]::UTF8)

        $startInfo = New-Object System.Diagnostics.ProcessStartInfo

        $startInfo.FileName = "python.exe"

        $startInfo.Arguments = "`"$pyScript`" --file `"$tempInput`""

        $startInfo.RedirectStandardOutput = $true

        $startInfo.RedirectStandardError = $true

        $startInfo.UseShellExecute = $false

        $startInfo.CreateNoWindow = $true

        $startInfo.StandardOutputEncoding = [System.Text.Encoding]::UTF8

        $proc = [System.Diagnostics.Process]::Start($startInfo)

        $stdout = $proc.StandardOutput.ReadToEnd()

        $finished = $proc.WaitForExit(6000)

        if (-not $finished) {
            try { $proc.Kill() } catch {}
        }

        if (Test-Path $tempInput) { Remove-Item $tempInput -Force -ErrorAction SilentlyContinue }

        if (-not [string]::IsNullOrWhiteSpace($stdout)) {

            $translated = $stdout.Trim()

            $wasTrans = ($translated -ne $rawText)

            return [PSCustomObject]@{

                Text = $translated

                WasTranslated = $wasTrans

                Lang = "marian-local"

            }

        }

        return [PSCustomObject]@{ Text = $rawText; WasTranslated = $false; Lang = "es" }

    } catch {

        # Fallback de resiliencia inmediato a Google GTX sin repetir el bip

        return (Invoke-GoogleTranslateToSpanish -rawText $rawText -SkipBeep)

    }

}

function Invoke-TranslateToSpanish([string]$rawText, [string]$engine = "google") {

    if ([string]::IsNullOrWhiteSpace($rawText) -or $rawText -notmatch '[a-zA-Z\u0080-\uFFFF]{2,}') {

        return [PSCustomObject]@{ Text = $rawText; WasTranslated = $false; Lang = "es" }

    }

    # Pre-evaluacion heuristica local en 0.05ms: si es espanol indudable, bypass total sin tocar la red

    if (Test-IsProbablySpanish -text $rawText) {

        return [PSCustomObject]@{ Text = $rawText; WasTranslated = $false; Lang = "es" }

    }

    if ($engine -eq "groq") {

        return Invoke-GroqTranslateToSpanish -rawText $rawText

    } elseif ($engine -eq "local" -or $engine -eq "marian" -or $engine -eq "opus") {

        return Invoke-LocalMarianTranslateToSpanish -rawText $rawText

    } elseif ($engine -eq "model" -or $engine -eq "gemini") {

        return Invoke-ModelTranslateToSpanish -rawText $rawText

    } else {

        return Invoke-GoogleTranslateToSpanish -rawText $rawText

    }

}

# 0. Traducción Automática si está habilitada o solicitada (Bypass instantáneo si está apagada)

$shouldTranslate = $false

if ($NoTranslate.IsPresent) {

    $shouldTranslate = $false

} elseif ($Translate.IsPresent) {

    $shouldTranslate = $true

} elseif ($null -ne $config.AutoTranslate) {

    $shouldTranslate = [bool]$config.AutoTranslate

}

if ($shouldTranslate -and $Text) {

    $transEngine = if ($PSBoundParameters.ContainsKey('TranslateEngine') -and $TranslateEngine) { $TranslateEngine } elseif ($config.TranslateEngine) { $config.TranslateEngine } else { "google" }

    $transResult = Invoke-TranslateToSpanish -rawText $Text -engine $transEngine

    if ($transResult.WasTranslated) {

        $logMsg = "[$([DateTime]::Now.ToString('yyyy-MM-dd HH:mm:ss.fff'))] [TRANSLATE] Motor '$transEngine' (detectado: '$($transResult.Lang)') -> Traducido a español ($($Text.Length) chars -> $($transResult.Text.Length) chars).\n"

        try { [System.IO.File]::AppendAllText("D:\PROYECTOS IA\TEXTOaVoz\f9-hotkey.log", $logMsg) } catch {}

        Write-Host "Texto traducido a español con éxito (Motor: $transEngine)." -ForegroundColor Green

        $Text = $transResult.Text

        if ($config.AnnounceTranslation) {

            $langName = switch ($transResult.Lang) {

                "en" { "inglés" }

                "fr" { "francés" }

                "de" { "alemán" }

                "it" { "italiano" }

                "pt" { "portugués" }

                "ru" { "ruso" }

                "ja" { "japonés" }

                "zh" { "chino" }

                "model-ia" { "idioma original" }

                default { $transResult.Lang }

            }

            if ($IntroText) {

                $IntroText = "Traducido del $langName. $IntroText"

            } else {

                $IntroText = "Traducido del $langName."

            }

        }

    }

}

# Helper para reproducir WAV a través del ejecutable AntigravityF9 (enlazado al Mezclador de Windows)

$antigravityExe = Join-Path $PSScriptRoot "AntigravityF9.exe"

$script:firstChunkPlayed = $false

function Play-WavChunk([string]$wavPath) {

    if (-not $script:firstChunkPlayed) {

        $script:firstChunkPlayed = $true

        Send-F9Beep "ready"

        Start-Sleep -Milliseconds 60

    }

    if (Test-Path $antigravityExe) {

        $null = Start-Process -FilePath $antigravityExe -ArgumentList "-Play `"$wavPath`"" -Wait -NoNewWindow

    } else {

        $player = New-Object System.Media.SoundPlayer $wavPath

        $player.PlaySync()

        $player.Dispose()

    }

}

# Dividir texto en bloques respetando saltos de linea y pausas naturales

$chunks = @()

$hasIntroChunk = $false

if ($IntroText -and $IntroText.Trim()) {

    $chunks += [PSCustomObject]@{
        Text = $IntroText.Trim()
        PauseAfter = [Math]::Max(0.5, [double]$selectedIntroPause)
        IsIntro = $true
    }

    $hasIntroChunk = $true

}

if ($Text -and $Text.Trim()) {

    $bodyChunks = @(Split-TextIntoChunks -text $Text -maxWords 28 -sentencePause $selectedSentenceSilence -linePause $selectedLinePause -paragraphPause $selectedParagraphPause)

    if ($chunks.Count -eq 0 -and $bodyChunks.Count -gt 0) {

        if ($bodyChunks[0].Text -match '(?i)^(?:Leyendo proyecto|Proyecto)\b') {

            $hasIntroChunk = $true
            $bodyChunks[0].IsIntro = $true
            $bodyChunks[0].PauseAfter = [Math]::Max(0.5, [double]$selectedIntroPause)

        }

    }

    $chunks += $bodyChunks

}

if ($chunks.Count -eq 0) {

    return

}

$grokSucceeded = $false

# ==============================================================================

# RAMA 0: EJECUCIÓN CON MOTOR GROK / xAI API (CLOUD MULTILINGÜE - ESPAÑOL)

# ==============================================================================

if ($selectedEngine -eq "grok" -or $selectedEngine -eq "xai") {

    if (-not $selectedGrokKey) {

        $errMsg = "Falta XAI_API_KEY en variables de entorno o speak-config.json"

        Write-Warning "Motor Grok (xAI) seleccionado pero $errMsg. Fallback a modelo local cancelado por configuración."

        try {

            [System.IO.File]::AppendAllText("D:\PROYECTOS IA\TEXTOaVoz\f9-hotkey.log", "[$([DateTime]::Now.ToString('yyyy-MM-dd HH:mm:ss.fff'))] [ERROR GROK/xAI] $errMsg. Fallback cancelado.`n")
            if (Test-Path $antigravityExe) {

                Start-Process -FilePath $antigravityExe -ArgumentList "-GrokError `"$errMsg`"" -NoNewWindow

            }

        } catch {}

        return

    } else {

        $grokClient = $null

        $grokTempFiles = @()

        try {

            try { Add-Type -AssemblyName System.Net.Http -ErrorAction SilentlyContinue } catch {}

            try { [System.Net.ServicePointManager]::SecurityProtocol = [System.Net.SecurityProtocolType]::Tls12 } catch {}

            $knownGrokVoices = @(

                "iris", "eve", "ara", "luna", "carina", "celeste", "aurora", "liora", "ursa", "lumen", "lux",

                "leo", "rex", "sal", "altair", "atlas", "castor", "cosmo", "helios", "helix", "kepler",

                "naksh", "orion", "perseus", "rigel", "sirius", "zagan", "zenith"

            )

            $actualGrokVoice = $selectedGrokVoice

            if ($PSBoundParameters.ContainsKey('Voice') -and $Voice) {

                $matchedVoice = $knownGrokVoices | Where-Object { $_ -like "*$Voice*" } | Select-Object -First 1

                if ($matchedVoice) {

                    $actualGrokVoice = $matchedVoice

                }

            }

            $actualGrokModel = if ($selectedGrokModel) { $selectedGrokModel } else { "grok-tts" }

            $grokClient = [System.Net.Http.HttpClient]::new()

            $grokClient.Timeout = [System.TimeSpan]::FromSeconds(25)

            $grokClient.DefaultRequestHeaders.Add("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AntigravityTTS/1.0")

            function Invoke-GrokAsyncInner([string]$chunkText, [string]$outWav) {

                $sText = $chunkText.Trim()

                if (-not ($sText.EndsWith('.') -or $sText.EndsWith('!') -or $sText.EndsWith('?'))) {

                    $sText += "."

                }

                $body = @{

                    text = $sText

                    voice_id = $actualGrokVoice

                    language = "es"

                    output_format = @{

                        codec = "wav"

                        sample_rate = 24000

                    }

                } | ConvertTo-Json -Compress -Depth 4

                $request = [System.Net.Http.HttpRequestMessage]::new([System.Net.Http.HttpMethod]::Post, "https://api.x.ai/v1/tts")

                $request.Headers.Authorization = [System.Net.Http.Headers.AuthenticationHeaderValue]::new("Bearer", $selectedGrokKey)

                $request.Content = [System.Net.Http.StringContent]::new($body, [System.Text.Encoding]::UTF8, "application/json")

                $task = $grokClient.SendAsync($request)

                return [PSCustomObject]@{

                    Task = $task

                    OutWav = $outWav

                    Text = $sText

                }

            }

            function Complete-GrokTask($grokJob) {

                if (-not $grokJob -or -not $grokJob.Task) { return $false }

                try {

                    $grokJob.Task.Wait()

                    $resp = $grokJob.Task.Result

                    if ($resp.IsSuccessStatusCode) {

                        $bytes = $resp.Content.ReadAsByteArrayAsync().GetAwaiter().GetResult()

                        [System.IO.File]::WriteAllBytes($grokJob.OutWav, $bytes)
                        return (Test-Path $grokJob.OutWav)

                    } else {

                        $err = $resp.Content.ReadAsStringAsync().GetAwaiter().GetResult()

                        Write-Warning "Grok (xAI) TTS API devolvio HTTP $($resp.StatusCode): $err"

                        $errBrief = if ($err -match '(?i)(invalid_api_key|Incorrect API key)' -or $resp.StatusCode -eq 401) { "API Key Invalida (Debe iniciar con xai-...)" }

                                    elseif ($err -match '(?i)(insufficient_quota|credit|balance)' -or $resp.StatusCode -eq 402) { "Sin saldo/creditos xAI" }

                                    elseif ($resp.StatusCode -eq 429) { "Rate Limit Excedido" }

                                    else { "HTTP $($resp.StatusCode)" }

                        try {

                            [System.IO.File]::AppendAllText("D:\PROYECTOS IA\TEXTOaVoz\f9-hotkey.log", "[$([DateTime]::Now.ToString('yyyy-MM-dd HH:mm:ss.fff'))] [ERROR GROK/xAI] HTTP $($resp.StatusCode): $err. Fallback cancelado.`n")
                            if (Test-Path $antigravityExe) {

                                Start-Process -FilePath $antigravityExe -ArgumentList "-GrokError `"$errBrief`"" -NoNewWindow

                            }

                        } catch {}

                        return $false

                    }

                } catch {

                    Write-Warning "Error esperando respuesta de Grok (xAI) TTS: $_"

                    try {

                        if (Test-Path $antigravityExe) {

                            Start-Process -FilePath $antigravityExe -ArgumentList "-GrokError `"Error de conexion xAI`"" -NoNewWindow

                        }

                    } catch {}

                    return $false

                }

            }

            if ($chunks.Count -le 1) {

                $tempWav = Join-Path $env:TEMP "antigravity_grok_$([System.Guid]::NewGuid().ToString('N')).wav"

                $grokTempFiles += $tempWav

                $job = Invoke-GrokAsyncInner -chunkText $chunks[0].Text -outWav $tempWav

                if (Complete-GrokTask -grokJob $job) {

                    $tail = if ($hasIntroChunk) { [Math]::Max(0.5, [double]$selectedIntroPause) } else { 0.15 }

                    Add-WavPadding -filePath $tempWav -leadSec 0.05 -tailSec $tail

                    Apply-WavEQ -filePath $tempWav -preset $selectedEQPreset

                    Play-WavChunk -wavPath $tempWav

                    Start-Sleep -Milliseconds 150

                    Remove-Item $tempWav -Force -ErrorAction SilentlyContinue

                    $grokSucceeded = $true

                    try {

                        if (Test-Path $antigravityExe) {

                            Start-Process -FilePath $antigravityExe -ArgumentList "-GrokOk" -NoNewWindow

                        }

                    } catch {}

                    return

                }

            } else {

                for ($i = 0; $i -lt $chunks.Count; $i++) {

                    $grokTempFiles += (Join-Path $env:TEMP "antigravity_grok_stream_${i}_$([System.Guid]::NewGuid().ToString('N')).wav")

                }

                $jobs = New-Object "System.Object[]" $chunks.Count

                $jobs[0] = Invoke-GrokAsyncInner -chunkText $chunks[0].Text -outWav $grokTempFiles[0]

                if ($chunks.Count -gt 1) {

                    $jobs[1] = Invoke-GrokAsyncInner -chunkText $chunks[1].Text -outWav $grokTempFiles[1]

                }

                $anyPlayed = $false

                for ($i = 0; $i -lt $chunks.Count; $i++) {

                    $ok = Complete-GrokTask -grokJob $jobs[$i]

                    if (-not $ok) {

                        break

                    }

                    if ($i + 2 -lt $chunks.Count) {

                        $jobs[$i + 2] = Invoke-GrokAsyncInner -chunkText $chunks[$i + 2].Text -outWav $grokTempFiles[$i + 2]

                    }

                    if ($ok -and (Test-Path $grokTempFiles[$i])) {

                        $isFirst = ($i -eq 0)

                        $isLast = ($i -eq ($chunks.Count - 1))

                        $isIntro = ($i -eq 0 -and $hasIntroChunk)

                        $lead = if ($isFirst) { 0.05 } else { 0.01 }

                        $chunkPause = if ($null -ne $chunks[$i].PauseAfter) { [double]$chunks[$i].PauseAfter } else { $selectedLinePause }
                        $tail = if ($isLast) { 0.15 } elseif ($isIntro) { [Math]::Max(0.5, [double]$selectedIntroPause) } else { [Math]::Max(0.15, $chunkPause) }

                        Add-WavPadding -filePath $grokTempFiles[$i] -leadSec $lead -tailSec $tail

                        Apply-WavEQ -filePath $grokTempFiles[$i] -preset $selectedEQPreset

                        Play-WavChunk -wavPath $grokTempFiles[$i]

                        Remove-Item $grokTempFiles[$i] -Force -ErrorAction SilentlyContinue

                        $anyPlayed = $true

                    }

                }

                if ($anyPlayed) {

                    $grokSucceeded = $true

                    try {

                        if (Test-Path $antigravityExe) {

                            Start-Process -FilePath $antigravityExe -ArgumentList "-GrokOk" -NoNewWindow

                        }

                    } catch {}

                    return

                }

            }

            # Si no pudo reproducir ningún chunk, detenerse sin pasar al modelo local

            Write-Warning "Locución detenida: El motor Grok (xAI) no pudo sintetizar ningún fragmento de audio. No se pasa al modelo local."

            return

        } catch {

            Write-Warning "Fallo inesperado en motor Grok (xAI) TTS: $_. Fallback a modelo local cancelado por configuración."

            try {

                if (Test-Path $antigravityExe) {

                    Start-Process -FilePath $antigravityExe -ArgumentList "-GrokError `"Fallo inesperado en Grok`"" -NoNewWindow

                }

            } catch {}

            return

        } finally {

            if ($grokClient) {

                try { $grokClient.Dispose() } catch {}

            }

            foreach ($tf in $grokTempFiles) {

                if (Test-Path $tf) { Remove-Item $tf -Force -ErrorAction SilentlyContinue }

            }

        }

    }

}

# ==============================================================================

# RAMA 1: EJECUCIÓN CON MOTOR PIPER (SI ESTÁ SELECCIONADO Y DISPONIBLE)

# ==============================================================================

if ($selectedEngine -eq "piper" -and (Test-Path $piperExe)) {

    # Buscar el modelo ONNX correspondiente a la voz

    $modelFile = $null

    if (Test-Path $piperVoicesDir) {

        $found = Get-ChildItem -Path $piperVoicesDir -Filter "*$selectedVoiceName*.onnx" | Select-Object -First 1

        if ($found) {

            $modelFile = $found.FullName

        } else {

            # Primer modelo onnx disponible

            $first = Get-ChildItem -Path $piperVoicesDir -Filter "*.onnx" | Select-Object -First 1

            if ($first) { $modelFile = $first.FullName }

        }

    }

    if ($modelFile -and (Test-Path $modelFile)) {

        try {

            # En Piper, mayor length_scale = más lento. Invertimos el Rate (Rate 1.25 -> length_scale 0.8)

            $lengthScale = 1.0

            if ($selectedRate -gt 0) {

                $lengthScale = [Math]::Round(1.0 / $selectedRate, 2)

                $lengthScale = [Math]::Max(0.5, [Math]::Min(2.0, $lengthScale))

            }

            # Motor Piper con JSON streaming unificado y ReadLineAsync (Cero bloqueos, Cero colisiones)
            $piperJsonPsi = New-Object System.Diagnostics.ProcessStartInfo
            $piperJsonPsi.FileName = $piperExe
            $piperJsonPsi.Arguments = "-m `"$modelFile`" --espeak_data `"$espeakDir`" --length_scale $lengthScale --noise_w 0.4 --noise_scale 0.55 --sentence_silence $selectedSentenceSilence --json-input -d `"$env:TEMP`" -q"
            $piperJsonPsi.UseShellExecute = $false
            $piperJsonPsi.RedirectStandardInput = $true
            $piperJsonPsi.RedirectStandardOutput = $true
            $piperJsonPsi.CreateNoWindow = $true

            $piperProc = [System.Diagnostics.Process]::Start($piperJsonPsi)
            $utf8 = New-Object System.Text.UTF8Encoding($false)
            $piperWriter = New-Object System.IO.StreamWriter($piperProc.StandardInput.BaseStream, $utf8)

            function Send-PiperJsonChunk([string]$chunkText, [string]$outWav) {
                $sText = $chunkText.Trim()
                if (-not ($sText -match '[.!?:;]$')) {
                    $sText += "."
                }
                $req = @{ text = $sText; output_file = $outWav } | ConvertTo-Json -Compress
                $piperWriter.WriteLine($req)
                $piperWriter.Flush()
            }

            $tempFiles = @()
            for ($i = 0; $i -lt $chunks.Count; $i++) {
                $tempFiles += (Join-Path $env:TEMP "antigravity_piper_stream_${i}_$([System.Guid]::NewGuid().ToString('N')).wav")
            }

            try {
                # 1. Chunk 0 prioritario síncrono (confirmación directa de Piper cuando el archivo está cerrado)
                Send-PiperJsonChunk -chunkText $chunks[0].Text -outWav $tempFiles[0]
                $null = $piperProc.StandardOutput.ReadLine()

                $asyncTask = $null
                for ($i = 0; $i -lt $chunks.Count; $i++) {
                    # Si no es el primer chunk, asegurar que el archivo se haya terminado de escribir
                    if ($i -gt 0 -and $null -ne $asyncTask) {
                        $asyncTask.Wait()
                        $null = $asyncTask.Result
                    }

                    # Antes de reproducir chunk actual, solicitar el siguiente chunk en background
                    $next = $i + 1
                    if ($next -lt $chunks.Count) {
                        Send-PiperJsonChunk -chunkText $chunks[$next].Text -outWav $tempFiles[$next]
                        $asyncTask = $piperProc.StandardOutput.ReadLineAsync()
                    }

                    # Reproducir chunk actual (garantizado 100% escrito y cerrado en disco)
                    if (Test-Path $tempFiles[$i]) {
                        $isFirst = ($i -eq 0)
                        $isLast = ($i -eq ($chunks.Count - 1))
                        $isIntro = ($i -eq 0 -and $hasIntroChunk)

                        $lead = if ($isFirst) { 0.04 } else { 0.01 }
                        $chunkPause = if ($null -ne $chunks[$i].PauseAfter) { [double]$chunks[$i].PauseAfter } else { $selectedLinePause }
                        $effectiveTail = [Math]::Max(0.08, $chunkPause - ($selectedSentenceSilence * 0.5))
                        $tail = if ($isLast) { 0.12 } elseif ($isIntro) { [Math]::Max(0.25, [double]$selectedIntroPause) } else { $effectiveTail }

                        Add-WavPadding -filePath $tempFiles[$i] -leadSec $lead -tailSec $tail
                        Apply-WavEQ -filePath $tempFiles[$i] -preset $selectedEQPreset

                        Play-WavChunk -wavPath $tempFiles[$i]
                        Remove-Item $tempFiles[$i] -Force -ErrorAction SilentlyContinue
                    }
                }
                return
            } finally {
                try {
                    $piperWriter.Close()
                    $piperWriter.Dispose()
                    $piperProc.WaitForExit(500)
                    if (-not $piperProc.HasExited) { $piperProc.Kill() }
                    $piperProc.Dispose()
                } catch {}
                foreach ($tf in $tempFiles) {
                    if (Test-Path $tf) { Remove-Item $tf -Force -ErrorAction SilentlyContinue }
                }
            }

        } catch {

            Write-Warning "Piper fallo. Pasando a fallback Windows OneCore: $_"

        }

    }

}

# ==============================================================================

# RAMA 2: FALLBACK O MOTOR WINDOWS ONECORE

# ==============================================================================

# Auto-delegación a powershell.exe si estamos en PowerShell 7+

if ($PSVersionTable.PSEdition -ne 'Desktop') {

    $currentScript = $MyInvocation.MyCommand.Definition

    $params = @("-NoProfile", "-ExecutionPolicy", "Bypass", "-File", $currentScript, "-Text", $Text)

    if ($Voice) { $params += @("-Voice", $Voice) }

    if ($PSBoundParameters.ContainsKey('Rate')) { $params += @("-Rate", "$selectedRate") }

    if ($PSBoundParameters.ContainsKey('Volume')) { $params += @("-Volume", "$selectedVolume") }

    & "$env:SystemRoot\System32\WindowsPowerShell\v1.0\powershell.exe" @params

    exit $LASTEXITCODE

}

# Cargar tipos WinRT

Add-Type -AssemblyName System.Runtime.WindowsRuntime

$asTaskGeneric = ([System.WindowsRuntimeSystemExtensions].GetMethods() | Where-Object { 

    $_.Name -eq 'AsTask' -and $_.GetParameters().Count -eq 1 -and $_.GetParameters()[0].ParameterType.Name -eq 'IAsyncOperation`1' 

})[0]

function Await-WinRt($WinRtTask, $ResultType) {

    $asTask = $asTaskGeneric.MakeGenericMethod($ResultType)

    $netTask = $asTask.Invoke($null, @($WinRtTask))

    $netTask.Wait(-1) | Out-Null

    return $netTask.Result

}

[Windows.Media.SpeechSynthesis.SpeechSynthesizer, Windows.Media.SpeechSynthesis, ContentType = WindowsRuntime] | Out-Null
$availableVoices = [Windows.Media.SpeechSynthesis.SpeechSynthesizer]::AllVoices

$synth = New-Object Windows.Media.SpeechSynthesis.SpeechSynthesizer

$voiceObj = $availableVoices | Where-Object { 

    $_.DisplayName -like "*$selectedVoiceName*" -or $_.Id -like "*$selectedVoiceName*" 

} | Select-Object -First 1

if ($voiceObj) {

    $synth.Voice = $voiceObj

} else {

    $fallback = $availableVoices | Where-Object { $_.Language -like "es*" } | Select-Object -First 1

    if ($fallback) { $synth.Voice = $fallback }

}

$synth.Options.SpeakingRate = [Math]::Max(0.5, [Math]::Min(3.0, $selectedRate))

$synth.Options.AudioVolume = [Math]::Max(0.0, [Math]::Min(1.0, $selectedVolume))

try {

    $stream = Await-WinRt ($synth.SynthesizeTextToStreamAsync($Text)) ([Windows.Media.SpeechSynthesis.SpeechSynthesisStream])

    $memStream = New-Object System.IO.MemoryStream

    $netStream = [System.IO.WindowsRuntimeStreamExtensions]::AsStreamForRead($stream)

    $netStream.CopyTo($memStream)

    $memStream.Position = 0

    $antigravityExe = Join-Path $PSScriptRoot "AntigravityF9.exe"

    if (Test-Path $antigravityExe) {

        $tempOneCore = Join-Path $env:TEMP "antigravity_onecore_$([System.Guid]::NewGuid().ToString('N')).wav"

        [System.IO.File]::WriteAllBytes($tempOneCore, $memStream.ToArray())
        Start-Process -FilePath $antigravityExe -ArgumentList "-Play `"$tempOneCore`"" -Wait -NoNewWindow

        Remove-Item $tempOneCore -Force -ErrorAction SilentlyContinue

    } else {

        $player = New-Object System.Media.SoundPlayer $memStream

        $player.PlaySync()

    }

} catch {

    Write-Error "Error durante la sintesis de audio Windows: $_"

}

} finally {

    if ($script:firstChunkPlayed) {

        Send-F9Beep "finish"

    }

    if ($hasSpeakLock -and $speakMutex) {

        try {

            $speakMutex.ReleaseMutex()

            $speakMutex.Dispose()

        } catch {}

    }

}
