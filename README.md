# Antigravity TTS — Sistema de Lectura de Voz Local (Piper TTS)

Sistema autónomo de síntesis de voz neuronal local para Antigravity en Windows. Permite escuchar la última respuesta del chat (o historial de conversación) mediante una tecla de acceso directo global (**`F9`**) o mediante comandos de chat (`/speak`, `/leeme`), con latencia ultrabaja, streaming asíncrono y dicción nítida sin recortar palabras.

---

## 🚀 Características Principales

* **Teclas Globales de Acceso Rápido:**
  * **`F9` (Play / Stop Chat / Doble Pulsación para Autolectura):**
    * **1 Pulsación (Simple):** Lee la última respuesta del chat activo de Antigravity (emite **Bip 1** de inicio). Si se presiona mientras habla, detiene la locución inmediatamente (Toggle Play/Stop). No consume tokens.
    * **2 Pulsaciones Rápidas (Doble F9):** Alterna el modo **Autolectura** (`AutoSpeak` ON / OFF) en cualquier momento (incluso si está hablando en ese instante). Al desactivar mientras habla, cancela la voz de inmediato. Cuando está activo, Antigravity lee automáticamente en voz alta cada respuesta apenas termina su turno.
  * **`F8` (Play / Stop Selección en Windows con Traducción Automática):** Lee el **texto que tengas seleccionado con el ratón en cualquier aplicación de Windows** (navegadores, PDFs, documentos de Word, terminales, etc.).
    * **Extractor Híbrido:** Intenta primero obtener el texto vía la API nativa de Windows (`UI Automation`) sin tocar el portapapeles. Si la ventana no implementa accesibilidad estándar, usa de forma transparente el respaldo sintético (envía un `Ctrl+C` invisible, extrae el texto y **restaura de inmediato el contenido previo de tu portapapeles**).
    * Emite de inmediato **Bip 1** al capturar la selección. Si el texto seleccionado está en inglés u otro idioma extranjero, emite **Bip 2 (grave)**, lo traduce a español y lo habla fluidamente.
* **Traductor Neuronal Multilingüe en Tiempo Real (Doble Motor: Google Translate / Modelo IA Gemini Flash):**
  * **Doble Motor Seleccionable:**
    * **Google Translate (Ultra-rápido ~90 ms):** Ideal para lectura inmediata de selecciones o chats sin consumo de tokens.
    * **Modelo de IA (Gemini Flash):** Traducción de alta fidelidad, naturalidad fonética y preservación de jerga técnica asistida por el modelo de IA.
  * **Conmutación desde la Barra de Tareas (System Tray):** Submenú interactivo *"Motor de traducción activo"* para alternar entre Google Translate y el Modelo de IA con un solo clic.
  * **Bypass Instantáneo con Latencia Cero (0 ms Red):** Si la traducción está desactivada (`"AutoTranslate": false`), el sistema omite de raíz cualquier consulta a internet o análisis lingüístico, procediendo de inmediato a la síntesis sin demoras.
  * **Optimización Extrema de Latencia (Ecualizador Nativo en C#):** Se migró el motor de ecualización biquad PCM (`AgyEQ`) directamente al binario nativo `AntigravityF9.exe`, eliminando por completo el overhead de 1.2 segundos que provocaba `Add-Type` / `csc.exe` en cada pulsación.
  * **Detección Automática de Idioma:** Traduce fluidamente inglés, francés, alemán, italiano, portugués, ruso, japonés, etc., directo al español. Si el texto ya está en español, continúa sin alteración.
  * **Soporte de Textos Extensos:** Paginación automática por párrafos para textos superiores a 3.500 caracteres sin pérdida de formato.
  * **Conmutador en 1 Clic:** Se activa o desactiva con un clic desde el menú contextual del System Tray (*"Traducción automática a español (F8/F9)"*) o mediante `"AutoTranslate": true/false` en `speak-config.json`.
* **Sistema de Señalización Acústica Tetra-Estado (Feedback Auditivo F8 / F9 / Locución):**
  * **Bip 1 (Inicio / Captura):** *880 Hz (A5), 75 ms* — Suena inmediatamente al pulsar `F8` (selección capturada) o `F9` (lectura de chat iniciada) para confirmar que la orden fue recibida.
  * **Bip 2 (Traducción Requerida — Tono Grave):** *340 Hz, 140 ms* — Suena cuando el motor detecta texto extranjero y lo envía a traducir a Google. *(Se omite si el texto ya está en español).*
  * **Bip 3 (Audio Listo / Comienzo de Voz):** *660 Hz → 990 Hz, 90 ms (arpegio ascendente brillante)* — Suena en el milisegundo exacto en que el audio sintetizado está listo, justo antes de empezar a hablar.
  * **Bip 4 (Fin de Lectura / Locución Completada):** *784 Hz → 523 Hz, 110 ms (cadencia descendente suave)* — Suena automáticamente al terminar de leer cualquier texto por completo. Si se interrumpe la voz antes de tiempo con `F9` o `F8`, la locución se detiene sin sonar.
  * **Pureza Acústica:** Síntesis PCM nativa a 22.050 Hz con ventana Hann anti-pop en `WaveOutPlayer` para evitar chasquidos en audífonos o DACs.
* **Icono Dinámico de Estado en la Bandeja del Sistema (System Tray):**
  * Visible junto a la hora de Windows con marco perimetral negro de alto contraste para visibilidad nítida en cualquier tema de Windows (oscuro, claro o personalizado).
  * **Empaquetado Multi-Resolución Nativo (16x16, 20x20, 24x24, 32x32, 48x48, 64x64):** Previene cualquier tipo de desenfoque por escalado de DPI en Windows 10/11.
  * **Cambio de Color Dinámico en Tiempo Real:**
    * **Azul Marino Profundo (`#0F2D5A`):** Modo Manual (Autolectura desactivada).
    * **Verde Esmeralda Neón Radiante (`#00E659`):** Modo **Autolectura ACTIVA** (placa LED de alto impacto visual con parlante negro de máximo contraste para saber al instante si la voz leerá automáticamente).
  * **Confirmación Acústica:** Emite un chime armónico ascendente (C5 -> G5) al activar, y descendente (G5 -> C5) al desactivar.
  * **Menú Contextual:** Clic derecho sobre el icono para alternar Autolectura, **activar/desactivar Traducción automática a español**, conmutar anunciador de Proyecto y Chat, **seleccionar el Motor de voz al vuelo (`Piper`, `Grok API (xAI)`, `Windows OneCore`)**, cambiar de voz o modelo, cambiar dispositivo de salida de audio, abrir el Mezclador de Windows o probar sonido.
* **Autolectura 100% Autónoma en Segundo Plano (Transcript Watcher Nativo):**
  * Integrado directamente en `AntigravityF9.exe` con observadores de sistema de archivos (`FileSystemWatcher`) sobre `%USERPROFILE%\.gemini\antigravity\brain` y `%USERPROFILE%\.gemini\antigravity-ide\brain`.
  * **Totalmente Desacoplado de Hooks:** No depende de hooks de sesión, ni de configuraciones de consola `cmd.exe`, ni del workspace actual.
  * **Lectura Global en Segundo Plano:** Cuando cualquier chat de Antigravity o Antigravity IDE finaliza un turno (`PLANNER_RESPONSE` completo sin herramientas pendientes), el servicio residente lo detecta de inmediato y comienza la reproducción en tus audífonos o altavoces, incluso si estás en otra ventana, minimizado o en otra aplicación.
  * **Lectura de Preguntas Interactivas (`ask_question`):** Cuando el modelo hace una pregunta y se detiene a esperar tu respuesta, el watcher ya no la omite como herramienta intermedia; extrae el texto de la pregunta y sus opciones y te las lee de inmediato en voz alta.
  * **Prevención de Doble Lectura Concurrente:** Detección de comandos de lectura (`/leeme`, `/leer`, `/speak`) que inhibe la autolectura sobre las respuestas del propio comando, evitando que el residente hable por encima de la locución solicitada.
* **Comandos de Lectura de Turnos (`/leeme <N>` y `/leer <N>`):**
  * **Lectura de Turnos Completos:** Al indicar un número (ej. `/leer 1`, `/leeme 2`, `/leeme 3`), el lector lee en orden: *"Tu dijiste: [tu mensaje]"* y *"Respuesta: [lo que contestó Antigravity]"* por cada uno de los N turnos solicitados.
  * **Exclusión Inteligente del Comando:** El mensaje del propio comando (`/leer 2` o `/leeme 2`) queda automáticamente excluido del conteo para leer con exactitud los turnos conversacionales reales previos.
  * **Modo `/leeme todo` o `/leer todo`:** Lee la totalidad de la conversación alternando intervenciones de usuario y asistente.
* **Anuncio Previo de Contexto y Pausa Calibrada (Proyecto y Chat):**
  * Antes de comenzar a leer (tanto en autolectura como en invocación manual con `F9`), la voz anuncia con claridad: *"Leyendo proyecto <Proyecto>, chat <Título del Chat>."*
  * **Espacio de Tiempo de 1 Segundo (`"IntroPause": 1.0`):** Inyecta automáticamente 44.100 muestras de silencio digital PCM puro (1 segundo exacto a 22.050 Hz) inmediatamente tras el anuncio para separar con elegancia la introducción del inicio del mensaje.
  * **Resolución Multicapa en < 40 ms:** Consulta en orden de prioridad:
    1. Electron CDP (`http://127.0.0.1:<port>/json` vía `DevToolsActivePort`) para nombres exactos de pestañas y chats abiertos en la interfaz.
    2. Base de datos oficial SQLite (`conversation_summaries.db`) para recuperar el nombre del workspace/carpeta y título guardado.
    3. Archivos de anotaciones de Antigravity (`annotations\<id>.pbtxt`).
    4. Fallback a la primera solicitud del usuario en el transcript.
  * **Normalización Fonética Inteligente:** Descompone acrónimos y nombres camelCase (ej. `TEXTOaVoz` → `TEXTO a Voz`, `WisprMEMORIAx` → `Wispr MEMORIAx`) para que suenen 100% fluidos en español hablado.
  * **Control Total:** Puedes activar o desactivar este anuncio con un solo clic desde el menú contextual de la barra de tareas (*"Anunciar Proyecto y Chat al leer"*), o mediante `"AnnounceOnAuto"` y `"AnnounceOnManual"` en `speak-config.json`.
* **Streaming Asíncrono con Doble Pre-Búfer en Paralelo (Cero Latencia entre Oraciones):**
  * **Síntesis Concurrente Inicial:** En lugar de esperar a que termine cada bloque para mandar a sintetizar el siguiente, el sistema sintetiza los bloques iniciales (Chunk 0 y Chunk 1) en paralelo desde el primer milisegundo.
  * **Lookahead de 2 Bloques:** Mientras un bloque se reproduce en los audífonos o altavoces, el siguiente ya está completamente listo en disco y el subsiguiente se sintetiza en paralelo.
  * **Eliminación de Vacíos entre Oraciones:** Se erradicaron las pausas artificiales de ~2 segundos tras los puntos, retirando puntos redundantes y calibrando la pausa inter-oracional (`SentenceSilence`) a un valor natural de **0.18 segundos**.
  * **Segmentación Balanceada:** Agrupa oraciones en bloques balanceados de hasta 28 palabras (`Split-TextIntoChunks`), evitando micro-fragmentos que provoquen esperas acústicas.
* **Filtro Exhaustivo de Lectura Natural (`Sanitize-ForSpeech`):**
  * **Supresión de Ruido Alfanumérico:** Filtra códigos de color hexadecimales (`#00E659`), direcciones de memoria (`0x80070002`), números de proceso (`PID 18884`), hashes git y UUIDs de 36 caracteres que volvían la locución ininteligible.
  * **Conversión Humana de Claves y JSON:** Convierte estructuras de configuración con explicación entre paréntesis (ej. `"AutoSpeak": true (Autolectura activada)`) en lenguaje natural directo: *Autolectura activada.*
  * **Simplificación de Rutas y Variables:** Convierte rutas largas de Windows (`%USERPROFILE%\.gemini\...`, `file:///d:/...`) en referencias habladas claras (ej. *la base de datos de resúmenes*, *el archivo de anotaciones*).
  * **Limpieza Tipográfica y Comodines:** Retira corchetes, llaves, listas de dimensiones repetitivas (`16x16, 24x24...`) y reemplaza guiones bajos intra-palabra por espacios para eliminar la repetición molesta de *"guión bajo"*. Preserva comodines como `<Chat>` y `<Proyecto>` transformándolos a palabras audibles.
* **Corrección Acústica y Estabilización Fonética:**
  * **Padding PCM de Silencio:** Inyecta 50-80 ms de silencio inicial en el archivo WAV para permitir que el hardware de audio (DAC) despierte antes del primer fonema sin comerse la primera consonante. Al final inyecta un buffer suave de 50-150 ms (o 1.0s en el anuncio).
  * **Estabilización de Consonantes:** Calibración con `--noise_w 0.4` y `--noise_scale 0.55` para evitar que a velocidades altas el predictor de duración de Piper comprima o atropelle fonemas iniciales.
* **Detección Inteligente del Chat Activo en Pantalla (CDP):**
  * Al presionar **`F9`**, el sistema no se limita a buscar qué carpeta cambió recientemente en el disco.
  * Consulta el puerto interno de depuración de Antigravity (`DevToolsActivePort`) y detecta la URL de la **pestaña que tienes abierta en pantalla** (`/c/<conversation_id>`).
  * Si estás viendo un chat antiguo, leerá ese chat antiguo. Si estás en una conversación nueva, leerá esa conversación nueva. Nunca se confundirá con procesos en segundo plano.
* **Limpieza Inteligente de Texto:**
  * Omite bloques técnicos de depuración (como cabeceras `[CHEQUEO LIN-MJO]`, bloques `PROJECT_MEMORY.DIFF`, etc.).
  * Omite bloques de código multilínea, rutas de archivo complejas y caracteres markdown.
  * Convierte viñetas y listas en pausas naturales para evitar que el fonematizador diga "punto" o "guión".
* **Integración Completa con el Mezclador de Volumen de Windows (Enrutamiento por Dispositivo):**
  * **Presencia Continua en Windows:** Mantiene una sesión de audio WASAPI (`AudioSessionControl`) registrada bajo el nombre **`Antigravity Voz`** y su icono PE. Aparece listada de forma continua en el **Mezclador de volumen de Windows** (`Configuración > Sonido > Mezclador de volumen` o `ms-settings:apps-volume`).
  * **Modificación de Salida por Dispositivo:** Puedes cambiar libremente su salida a **Audífonos**, **Altavoces**, **Interfaz USB** o **Cables Virtuales** directamente desde el Mezclador de Windows.
  * **Submenú Rápido en el Tray Icon:** Clic derecho sobre el parlantito junto a la hora para cambiar al instante el dispositivo de salida entre *Predeterminado de Windows*, *Audífonos* o *Altavoces*, sin tener que abrir la configuración de Windows.
  * **Herramientas de Configuración y Prueba:**
    * *Abrir Mezclador de volumen de Windows...*: Acceso directo con un solo clic.
    * *Probar sonido / Activar en Mezclador*: Reproduce un tono armónico de confirmación en el dispositivo seleccionado y levanta el vúmetro del sistema.
* **Inicio Automático con Windows:**
  * Configurado en `%APPDATA%\Microsoft\Windows\Start Menu\Programs\Startup\AntigravityF9.lnk` para iniciar en segundo plano al encender el equipo sin consolas abiertas.

---

## 🔬 Hallazgos de Investigación y Ajustes Clave (Documentación de Creadores)

Durante el desarrollo e investigación profunda de los repositorios y fuentes oficiales de los creadores (**Michael Hansen / Rhasspy** para Piper TTS, y **Ken / `ken107`** para Read Aloud y Piper Browser Extension), se descubrieron los siguientes factores técnicos críticos que permitieron pasar de una lectura defectuosa a una calidad profesional:

### 1. El Secreto de "Read Aloud" (`ken107/read-aloud`):
* **Auditoría de código:** Al inspeccionar los archivos internos de la extensión de Chrome (`hdhinadidafjejdhmfkjgnolgimiaplp`), descubrimos que no almacena modelos propietarios locales, sino que se enlaza a `https://piper.ttstool.com/` (desarrollado por el mismo autor de Read Aloud) cargando los modelos ONNX estándar de Hugging Face.
* **La Regla de Oro (`tts-engines.js`, línea 1133):**
  ```javascript
  externalPlayback: options.rate && options.rate != 1
  ```
  * **Problema revelado:** Cuando a una red neuronal VITS (como Piper) se le fuerza a sintetizar a velocidades altas mediante `--length_scale < 0.75`, el modelo de duración comprime los formantes a niveles destructivos, provocando la sensación de "letras atropelladas o arrastradas" al inicio de las palabras.
  * **Solución adoptada:** Read Aloud preserva la pureza de la inferencia fonética y delega la aceleración al reproductor de audio, o estabiliza la varianza de duración de los fonemas.

### 2. Hiperparámetros de Piper TTS (Michael Hansen / Rhasspy):
En la documentación y código fuente C++ de Piper, descubrimos dos parámetros vitales no documentados en las guías básicas:
* **`--noise_w` (Phoneme Width Noise / Ruido de Duración de Fonemas):**
  * *Por defecto: `0.8`*. Con velocidades altas, la alta varianza estocástica de este parámetro hace que el predictor de duración colapse aleatoriamente consonantes oclusivas y grupos consonánticos (*p, t, k, b, tr, pr, cl, es*) a menos de 10-15 ms.
  * *Ajuste aplicado: `0.4`*. Al fijarlo en `0.4`, las duraciones de los fonemas se vuelven altamente estables y predecibles, eliminando por completo la mezcla de letras al iniciar las palabras y permitiendo velocidades de `1.4` a `1.58` con dicción cristalina.
* **`--noise_scale` (Generator Noise / Ruido del Generador):**
  * *Por defecto: `0.667`*. Se ajustó a `0.55` para compactar la síntesis del vocoder HiFi-GAN, reduciendo el siseo y mejorando la inteligibilidad a ritmos acelerados.
* **`--json-input` con `--output_dir`:**
  * Descubrimos en el repositorio de Piper que puede procesar lotes de oraciones en streaming sin recargar el modelo ONNX en RAM, lo cual sirvió de base para nuestro motor de *Pipelining*.

### 3. Física Acústica del Hardware de Windows (DAC y Buffers):
* **Por qué se comía la primera letra:** El chip conversor digital-analógico (DAC) y el mixer WASAPI de Windows tardan entre 30 y 60 ms en inicializar y desmutear el stream de audio cuando se reproduce un archivo WAV desde el milisegundo cero. La primera consonante de la frase salía silenciada por el propio hardware.
  * *Solución:* Inyectar programáticamente **80 ms de silencio PCM (`0x00`) en la cabecera del WAV** (`Add-WavPadding`). El hardware despierta en silencio y la primera letra suena al 100% de volumen.
* **Por qué cortaba el final de las frases:** `SoundPlayer.PlaySync()` devolvía el control antes de que el buffer físico de los altavoces terminara de vaciar las últimas muestras acústicas.
  * *Solución:* Inyectar **250 ms de silencio final PCM**, garantizando que la última sílaba termine de sonar completa antes de liberar el proceso.

### 4. Detección Interna de Antigravity (CDP & `DevToolsActivePort`):
* Investigando los archivos de estado en `%APPDATA%\Antigravity`, descubrimos el archivo `DevToolsActivePort`, donde Electron registra su puerto activo de depuración Chromium.
* Consultando `http://127.0.0.1:<port>/json` en 15 milisegundos, extraemos la URL de la pestaña activa (`https://127.0.0.1:.../c/<conversation_id>`).
* Esto permitió que `F9` detecte con exactitud matemática el chat que estás mirando en pantalla, sin depender de fechas de modificación en disco.

### 5. Integración con el Mezclador de Volumen de Windows (WASAPI Session & Enrutamiento):
* **El Problema Original de los Scripts:** Los scripts de PowerShell o utilidades de consola que reproducen audio mediante `System.Media.SoundPlayer` sufren dos limitaciones graves en Windows 10/11:
  1. El audio se reproduce bajo el proceso temporal `powershell.exe`, no con el nombre ni icono de la aplicación.
  2. Como el proceso termina inmediatamente al terminar la frase (o dura 1-2 segundos), desaparece al instante del Mezclador de volumen de Windows, imposibilitando que el usuario pueda abrir la configuración y reasignar su salida.
* **Sesión Continua WASAPI:** `AntigravityF9.exe` inicializa un cliente de audio WASAPI (`IAudioClient`) en modo compartido y registra la sesión con `IAudioSessionControl::SetDisplayName("Antigravity Voz")` y `SetIconPath("speaker.ico")`. Esto mantiene la aplicación registrada permanentemente en `HKCU\Software\Microsoft\Internet Explorer\LowRegistry\Audio\PolicyConfig\PropertyStore`, haciéndola visible en todo momento dentro del **Mezclador de volumen de Windows** (`ms-settings:apps-volume`).
* **Enrutamiento Per-App de Windows (`DefaultEndpoint`):**
  * Cuando el usuario asigna un dispositivo de salida en el Mezclador de Windows (ej. **Audífonos** en lugar de **Altavoces**), Windows guarda esa preferencia bajo `HKCU\Software\Microsoft\Multimedia\Audio\DefaultEndpoint`.
  * Al reproducir cualquier fragmento de voz (`AntigravityF9.exe -Play`), el motor inspecciona automáticamente dicha clave de registro y el archivo `speak-config.json`, resolviendo el ID exacto del hardware (`waveOutOpen`) para direccionar los paquetes PCM de forma transparente hacia el dispositivo preferido por el usuario.

### 6. Lectura de Preguntas Interactivas, Conteo de Turnos y Prevención de Concurrencia:
* **Lectura de Preguntas Interactivas (`ask_question`):**
  * *El problema:* Cuando el modelo invoca herramientas interactivas como `ask_question`, Antigravity detiene la generación para esperar la selección del usuario. Históricamente, el watcher de `AntigravityF9` descartaba cualquier step con `tool_calls` para no interrumpir herramientas intermedias en ejecución, provocando que las preguntas nunca fueran leídas.
  * *La solución:* Se programó una excepción explícita para `ask_question`: `AntigravityF9` no la descarta y `read-last.ps1` extrae tanto el texto introductorio del modelo como las preguntas y sus opciones (gestionando tanto JSON serializado como colecciones nativas), permitiendo que la voz las lea de inmediato.
* **Prevención de Doble Lectura Concurrente (`IsTriggeredBySpeakCommand`):**
  * *El problema:* Al pedir `/leer 2`, el modelo invocaba `read-last.ps1 -Mode "2"` y respondía en el chat *"Iniciando la lectura..."*. Al publicarse esa respuesta final, el watcher de `AntigravityF9` detectaba un fin de turno y disparaba de forma autónoma una segunda lectura (`-Mode "last" -Auto`), produciendo dos voces simultáneas solapadas.
  * *La solución:* `IsTriggeredBySpeakCommand` inspecciona un búfer amplio de 256 KB en busca de comandos `/leer`, `/leeme`, `/speak` o invocaciones de `read-last.ps1`. Si el turno responde a un comando de voz, la autolectura se inhibe silenciosamente para no pisar la locución en marcha.
* **Conteo Estricto de Turnos Conversacionales Reales (`Mode <N>`):**
  * *El problema:* El mensaje del propio comando (`/leer 2` o `/leeme 2`) quedaba registrado como el último turno en el transcript. Al solicitar los últimos 2 turnos, el cálculo tomaba el comando vacío y 1 turno anterior, leyendo solo la mitad de lo pedido. Además, `/leeme 1` caía por error en la lógica de `last` (solo asistente).
  * *La solución:* `Test-IsSpeakCommand` aísla y excluye el turno del comando actual. Cualquier valor numérico `<N>` toma con exactitud matemática los últimos N turnos conversacionales reales y lee en orden: *"Tu dijiste: [pregunta]"* seguido de *"Respuesta: [asistente]"* por cada uno de ellos.

### 7. Notificaciones Nativas Unificadas (Erradicación de Notificación Duplicada de PowerShell):
* *El problema:* Al arrancar el equipo o iniciar `AntigravityF9`, Windows desplegaba dos notificaciones casi idénticas sobre el estado de MEMORIAx v3.0: una de **AntigravityF9** y otra de **PowerShell**, creando confusión sobre la existencia de scripts residuales en segundo plano.
* *La causa raíz:* `AntigravityF9.cs` ejecutaba internamente dos mecanismos a la vez: `_trayIcon.ShowBalloonTip` (nativo C#) y luego lanzaba `powershell.exe` para invocar un script `notify.ps1` con el AppID de PowerShell.
* *La solución:* Se eliminó la invocación externa de PowerShell. Todas las notificaciones del servicio se emiten de forma 100% nativa desde el tray icon de `AntigravityF9.exe`, logrando cero procesos secundarios y una única notificación visual limpia.

---

## 📁 Estructura del Proyecto

```text
D:\PROYECTOS IA\TEXTOaVoz\
├── AntigravityF9.exe         # Proceso ligero en C# residente en Windows (escucha F9 y F8)
├── AntigravityF9.cs          # Código fuente C# del servicio residente
├── speaker.ico               # Icono Win32 PE y de bandeja en modo Manual (azul marino con recuadro negro)
├── speaker_auto.ico          # Icono de bandeja en modo Autolectura Activa (placa verde radiante de alto contraste)
├── speaker_auto.png          # Vista previa PNG del icono de autolectura (verde esmeralda radiante)
├── speaker_dark.png          # Vista previa PNG del icono manual (azul marino)
├── speaker.png               # Vista previa del icono original de referencia
├── run-hook.ps1              # Despachador limpio desacoplado para cmd.exe en el hook 'Stop' de Antigravity
├── speak-hook.ps1            # Receptor del hook 'Stop' de Antigravity para autolectura automática
├── speak.ps1                 # Motor rector de síntesis, streaming y reproducción de audio
├── read-last.ps1             # Lector y sanitizador autónomo del transcript en vivo
├── speak-config.json         # Configuración central (Voz, Velocidad, Pausas, Volumen)
├── reiniciar-f9.bat          # Script de un solo clic para reiniciar el lector en segundo plano
├── AGENTS.md                 # Regla de invariante para el asistente Antigravity
├── README.md                 # Esta documentación
└── piper\
    ├── piper.exe             # Binario portable de Piper TTS v1.2.0 (x64)
    ├── espeak-ng-data\       # Diccionario fonético eSpeak-NG
    └── voices\               # Modelos neuronales ONNX descargados
        ├── es_MX-claude-high.onnx (y .json)      # Voz principal (México, calidad High)
        ├── es_MX-ald-medium.onnx (y .json)       # Voz secundaria (México, calidad Medium)
        ├── es_ES-davefx-medium.onnx (y .json)    # Voz secundaria (España, calidad Medium)
        └── es_ES-sharvard-medium.onnx (y .json)  # Voz secundaria (España, calidad Medium)
```

---

## ⚙️ Configuración (`speak-config.json`)

Los parámetros del sintetizador se ajustan en `D:\PROYECTOS IA\TEXTOaVoz\speak-config.json`:

```json
{
  "Engine": "piper",
  "Voice": "es_MX-claude-high",
  "Rate": 1.58,
  "SentenceSilence": 0.18,
  "Volume": 1.0,
  "AutoSpeak": true,
  "AnnounceOnAuto": true,
  "AnnounceOnManual": true,
  "IntroPause": 1.0,
  "OutputDevice": "default",
  "EQPreset": "clear",
  "GrokApiKey": "xai-...",
  "GrokModel": "grok-voice",
  "GrokVoice": "iris",
  "AutoTranslate": true,
  "TranslateEngine": "google",
  "AnnounceTranslation": false
}
```

* **`Engine`**: Motor de síntesis a utilizar:
  * `"piper"`: Motor neuronal local ONNX de alta fidelidad (predeterminado, 100% offline).
  * `"grok"`: Motor cloud multilingüe oficial de xAI (`https://api.x.ai/v1/tts`) con soporte de 28 voces realistas encabezadas por `iris`. Sin saltos a modelos locales si falla la clave.
  * `"windows"`: Motor nativo Windows OneCore.
* **`AutoTranslate`**: Conmutador de traducción automática neuronal (`true` / `false`). Si el texto detectado (en `F8` o `F9`) no está en español, se traduce automáticamente a español fluido en <100ms antes de hablarlo.
* **`TranslateEngine`**: Motor de traducción (`"google"` predeterminado vía Google GTX ultra-rápido, sin coste ni API key).
* **`AnnounceTranslation`**: Si se fija en `true`, anuncia antes de leer la procedencia (ej. *"Traducido del inglés."*). Si es `false` (recomendado), lee directamente el contenido traducido sin preámbulos.
* **`GrokApiKey`**: Clave de API de xAI (ej. `xai-...`). Si está ausente o falla el saldo, el tray icon destellará en rojo alertando al usuario sin hacer fallback silencioso.
* **`GrokModel`**: Modelo de Grok (`"grok-voice"` o `"grok-tts"`).
* **`GrokVoice`**: Voz para Grok (`"iris"`, `"eve"`, `"ara"`, `"luna"`, `"carina"`, `"celeste"`, `"aurora"`, `"liora"`, `"ursa"`, `"lumen"`, etc.).
* **`Voice`**: Nombre del modelo ONNX de Piper a cargar (sin extensión). Opciones disponibles:
  * `"es_MX-claude-high"` (Voz nítida y natural de Claude, México).
  * `"es_MX-ald-medium"` (Voz masculina alternativa, México).
  * `"es_ES-davefx-medium"` (Voz masculina con consonantes muy marcadas, España).
  * `"es_ES-sharvard-medium"` (Voz masculina de estilo académico, España).
* **`Rate`**: Multiplicador de velocidad de habla (ej. `1.18` para velocidad moderada; `1.4` a `1.58` para velocidad alta con dicción estabilizada).
* **`SentenceSilence`**: Pausa en segundos tras cada punto o fin de oración dentro del mensaje (calibrado en `0.18` para un ritmo fluido y natural sin vacíos).
* **`Volume`**: Volumen de reproducción (`0.0` a `1.0`).
* **`AutoSpeak`**: Conmutador de autolectura global (`true` / `false`), alternable al vuelo con doble pulsación de `F9`.
* **`AnnounceOnAuto`**: Activa o desactiva la frase introductoria de contexto (*"Leyendo proyecto [X], chat [Y]"*) cuando la locución se dispara automáticamente al terminar un turno.
* **`AnnounceOnManual`**: Activa o desactiva la frase introductoria de contexto cuando la locución se dispara manualmente con la tecla `F9`.
* **`IntroPause`**: Espacio de silencio en segundos (fijado en `1.0`) inmediatamente tras pronunciar el proyecto y chat, antes de comenzar el cuerpo del mensaje.
* **`OutputDevice`**: Dispositivo de salida preferido (`"default"` para respetar el Mezclador de Windows o el predeterminado del sistema; o el nombre exacto del hardware como `"Audifonos"` o `"Altavoces"`). Se actualiza automáticamente al cambiarlo desde el menú de la bandeja del sistema.
* **`EQPreset`**: Preset del ecualizador automático PCM en tiempo real (`"clear"`, `"warm"`, `"natural"`, `"off"`).

---

## 🎮 Modos de Uso

### 1. Vía Teclado Global

#### A. Leer Chat de Antigravity (`F9`):
* En cualquier momento mientras usas Antigravity o cualquier otra aplicación, presiona **`F9`**.
* **Secuencia Acústica y de Traducción:**
  1. Suena **Bip 1 (Inicio)** confirmando la orden.
  2. Si la respuesta contiene texto en otro idioma, suena **Bip 2 (Grave)** y se traduce automáticamente a español.
  3. Suena **Bip 3 (Comienzo)** en el instante previo a escuchar la voz.
  4. Suena **Bip 4 (Fin de lectura)** cuando termina de leer por completo.
* Presionar **`F9`** mientras habla **detiene la lectura inmediatamente** (Toggle Play/Stop sin emitir bip final).

#### B. Leer Texto Seleccionado en Windows con Traducción (`F8`):
* Selecciona con el ratón cualquier texto en pantalla en cualquier ventana (navegador web, PDF en inglés, documentación técnica, Word, bloc de notas, etc.).
* Presiona **`F8`**.
* El servicio ejecuta el **Extractor Híbrido** y la **Secuencia Acústica**:
  1. Captura la selección y emite de inmediato **Bip 1 (Captura)**.
  2. Si el texto seleccionado está en inglés o cualquier otro idioma, emite **Bip 2 (Grave)** y lo traduce de inmediato a español fluido.
  3. Al quedar listo el audio, emite **Bip 3 (Comienzo)** y arranca la locución en español.
  4. Al concluir la lectura del texto, emite **Bip 4 (Fin de lectura)**.
* Presionar **`F8`** mientras habla **detiene la lectura inmediatamente** (Toggle Play/Stop).

### 2. Vía Chat de Antigravity (Comandos)
* `/speak` o `/leeme`: Lee la última respuesta del turno actual.
* `/leeme 2` (o cualquier número `N`): Lee los últimos `N` turnos conversacionales ("Tú dijiste: ... / Respuesta: ...").
* `/leeme todo`: Lee toda la conversación desde el inicio.

> [!IMPORTANT]
> **Invariante Crítico (`INV: ¬Pass.Text.Argument`):**
> El asistente de Antigravity tiene prohibido por regla (`AGENTS.md`) enviar texto manual mediante el parámetro `-Text` al invocar `/speak` o `/leeme`. Siempre debe delegar en `read-last.ps1`, el cual extrae el contenido fidedigno y limpio directamente del archivo `transcript.jsonl`.

### 3. Vía Consola / Scripts Manuales
```powershell
# Leer la última respuesta
powershell -ExecutionPolicy Bypass -File "D:\PROYECTOS IA\TEXTOaVoz\read-last.ps1" -Mode "last"

# Leer un texto arbitrario de prueba
powershell -ExecutionPolicy Bypass -File "D:\PROYECTOS IA\TEXTOaVoz\speak.ps1" -Text "Hola mundo, prueba de voz."

# Listar las voces disponibles en el sistema
powershell -ExecutionPolicy Bypass -File "D:\PROYECTOS IA\TEXTOaVoz\speak.ps1" -ListVoices
```

### 4. Selección del Dispositivo de Salida (Mezclador de Windows y Tray Menu)

Existen dos formas totalmente sincronizadas para cambiar por dónde suena la voz:

#### Método A: Desde el Mezclador de Volumen de Windows
1. Haz clic derecho en el icono de volumen de Windows (junto a la hora) y selecciona **Abrir mezclador de volumen** (o presiona `Win + R` y escribe `ms-settings:apps-volume`).
2. En la lista de **Aplicaciones**, ubica **Antigravity Voz** (o presiona previamente *"Probar sonido / Activar en Mezclador"* desde el tray icon para localizarla al instante).
3. Despliega la aplicación y en el menú **Dispositivo de salida**, cambia de *"Predeterminado"* a tu dispositivo favorito (ej. **Audífonos**, **Altavoces**, etc.).
4. A partir de ese momento, Windows enruta automáticamente todas las locuciones hacia esa salida.

#### Método B: Directo desde el Menú del Icono (Tray Icon)
1. Haz clic derecho sobre el icono del parlantito con ondas junto al reloj de Windows.
2. Posa el cursor sobre **`Dispositivo de salida de audio`**.
3. Selecciona directamente **`Audífonos`**, **`Altavoces`** o **`Predeterminado de Windows`**.
4. El sistema guardará tu preferencia en `speak-config.json` y reproducirá un breve tono de confirmación en el dispositivo elegido.

---

## 🔄 Gestión y Reinicio del Lector (`AntigravityF9.exe`)

* **Reinicio en 1 Clic:** Haz doble clic sobre [`reiniciar-f9.bat`](file:///D:/PROYECTOS%20IA/TEXTOaVoz/reiniciar-f9.bat). Cierra cualquier proceso colgado y levanta la nueva instancia en segundo plano.
* **Bandeja del Sistema:** En el área de notificaciones (flechita `^` al lado del reloj de Windows), haz clic derecho en el icono de **Antigravity Voz** y selecciona **"Salir"**.
* **Log de Eventos:** Puedes auditar cuándo se presiona la tecla y los PID de ejecución en [`f9-hotkey.log`](file:///D:/PROYECTOS%20IA/TEXTOaVoz/f9-hotkey.log).
