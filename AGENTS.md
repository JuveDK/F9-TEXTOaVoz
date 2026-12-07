# REGLAS DEL PROYECTO TEXTO A VOZ (PIPER TTS)

## Invariante de Lectura (/speak, /leeme y /leer)
- Cuando el usuario solicite `/speak`, `/leeme`, `/leer`, `/leeme <N>`, `/leer <N>`, o `/leeme todo`, el agente **NUNCA DEBE enviar el texto como parámetro (`-Text`)**.
- El script rector es `D:\PROYECTOS IA\TEXTOaVoz\read-last.ps1`.
- `read-last.ps1` se encarga de manera autónoma de leer el transcript en vivo de la conversación (`transcript.jsonl`), limpiar bloques de código, tablas y formato técnico, y reproducir exactamente lo registrado.
- La ejecución debe limitarse estrictamente a invocar `read-last.ps1 -Mode "last"` (o `"todo"` / `"<N>"`).
- Para `<N>` (ej. 1, 2, 3), se leen exactamente los últimos N turnos conversacionales completos (Usuario y Antigravity), omitiendo el comando actual.
- Al ejecutar `read-last.ps1`, el agente debe emitir únicamente una confirmación mínima para evitar ruido en el chat.
- La configuración de motor (`piper`), voz (`es_MX-claude-high`), velocidad y volumen se administra exclusivamente desde `D:\PROYECTOS IA\TEXTOaVoz\speak-config.json`.
