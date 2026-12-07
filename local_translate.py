#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""
Traductor Local Offline MarianMT (Helsinki-NLP / Xenova opus-mt-en-es)
Ejecución pura en CPU con ONNX Runtime y Tokenizers.
Zero-Cloud, 100% privado y ultra-rápido.
Soporta modo Cliente CLI instantáneo y Servidor Residente en RAM (127.0.0.1:58291).
"""

import sys
import os
import argparse
import time
import json
import socket
import numpy as np
import onnxruntime as ort
from tokenizers import Tokenizer

SERVER_HOST = "127.0.0.1"
SERVER_PORT = 58291

# Forzar codificación UTF-8 en Windows para stdout/stderr/stdin
if sys.platform == "win32":
    try:
        sys.stdout.reconfigure(encoding='utf-8')
        sys.stderr.reconfigure(encoding='utf-8')
        sys.stdin.reconfigure(encoding='utf-8')
    except Exception:
        pass

# Rutas de modelos
BASE_DIR = os.path.dirname(os.path.abspath(__file__))
MODEL_DIR = os.path.join(BASE_DIR, "models", "opus-mt-en-es")
TOKENIZER_PATH = os.path.join(MODEL_DIR, "tokenizer.json")
ENCODER_PATH = os.path.join(MODEL_DIR, "encoder_model_quantized.onnx")
DECODER_PATH = os.path.join(MODEL_DIR, "decoder_model_merged_quantized.onnx")

_session_cache = {}

def get_sessions():
    if "encoder" in _session_cache:
        return _session_cache["encoder"], _session_cache["decoder"], _session_cache["tokenizer"]
    
    if not os.path.exists(TOKENIZER_PATH):
        raise FileNotFoundError(f"Tokenizer no encontrado en: {TOKENIZER_PATH}")
    if not os.path.exists(ENCODER_PATH):
        raise FileNotFoundError(f"Modelo encoder no encontrado en: {ENCODER_PATH}")
    if not os.path.exists(DECODER_PATH):
        raise FileNotFoundError(f"Modelo decoder no encontrado en: {DECODER_PATH}")

    # Configuración de rendimiento ONNX Runtime
    opts = ort.SessionOptions()
    opts.graph_optimization_level = ort.GraphOptimizationLevel.ORT_ENABLE_ALL
    opts.intra_op_num_threads = min(os.cpu_count() or 4, 8)
    opts.execution_mode = ort.ExecutionMode.ORT_SEQUENTIAL

    enc_sess = ort.InferenceSession(ENCODER_PATH, sess_options=opts, providers=['CPUExecutionProvider'])
    dec_sess = ort.InferenceSession(DECODER_PATH, sess_options=opts, providers=['CPUExecutionProvider'])
    tokenizer = Tokenizer.from_file(TOKENIZER_PATH)

    _session_cache["encoder"] = enc_sess
    _session_cache["decoder"] = dec_sess
    _session_cache["tokenizer"] = tokenizer

    return enc_sess, dec_sess, tokenizer

def translate_sentence(text: str, max_new_tokens: int = 120) -> str:
    text = text.strip()
    if not text:
        return ""

    enc_sess, dec_sess, tokenizer = get_sessions()

    encoded = tokenizer.encode(text)
    input_ids = np.array([encoded.ids], dtype=np.int64)
    attention_mask = np.array([encoded.attention_mask], dtype=np.int64)
    enc_len = input_ids.shape[1]

    # Paso 1: Encoder
    enc_out = enc_sess.run(None, {'input_ids': input_ids, 'attention_mask': attention_mask})
    last_hidden_state = enc_out[0]

    # Paso 2: Inicializar past_key_values
    batch_size = 1
    past_kv = {}
    for i in range(6):
        past_kv[f'past_key_values.{i}.decoder.key'] = np.zeros((batch_size, 8, 0, 64), dtype=np.float32)
        past_kv[f'past_key_values.{i}.decoder.value'] = np.zeros((batch_size, 8, 0, 64), dtype=np.float32)
        past_kv[f'past_key_values.{i}.encoder.key'] = np.zeros((batch_size, 8, enc_len, 64), dtype=np.float32)
        past_kv[f'past_key_values.{i}.encoder.value'] = np.zeros((batch_size, 8, enc_len, 64), dtype=np.float32)

    decoder_input_ids = np.array([[65000]], dtype=np.int64)  # decoder_start_token_id
    use_cache = np.array([False], dtype=bool)

    # Paso 3: Loop de generación autorregresiva (Greedy Search)
    tokens = []
    for step in range(max_new_tokens):
        inputs = {
            'input_ids': decoder_input_ids,
            'encoder_attention_mask': attention_mask,
            'encoder_hidden_states': last_hidden_state,
            'use_cache_branch': use_cache,
            **past_kv
        }
        outputs = dec_sess.run(None, inputs)
        logits = outputs[0]
        next_token = int(np.argmax(logits[:, -1, :], axis=-1)[0])

        if next_token == 0:  # eos_token_id
            break

        tokens.append(next_token)
        decoder_input_ids = np.array([[next_token]], dtype=np.int64)

        # En el primer paso (step 0), capturar claves/valores del encoder (estáticos)
        if step == 0:
            for i in range(6):
                past_kv[f'past_key_values.{i}.encoder.key'] = outputs[3 + i * 4]
                past_kv[f'past_key_values.{i}.encoder.value'] = outputs[4 + i * 4]
            use_cache = np.array([True], dtype=bool)

        # En cada paso, actualizar claves/valores acumulados del decodificador
        for i in range(6):
            past_kv[f'past_key_values.{i}.decoder.key'] = outputs[1 + i * 4]
            past_kv[f'past_key_values.{i}.decoder.value'] = outputs[2 + i * 4]

    return tokenizer.decode(tokens)

def translate(text: str) -> str:
    """Traduce texto respetando saltos de línea y párrafos"""
    lines = text.splitlines(keepends=True)
    translated_lines = []
    for line in lines:
        stripped = line.strip()
        if not stripped:
            translated_lines.append(line)
        else:
            translated_lines.append(translate_sentence(stripped))
            if line.endswith('\n'):
                translated_lines[-1] += '\n'
    return "".join(translated_lines)

def try_translate_via_server(text: str) -> str:
    """Intenta traducir a través del servidor residente en RAM (latencia ~300-500ms)"""
    try:
        s = socket.socket(socket.AF_INET, socket.SOCK_STREAM)
        s.settimeout(0.3)
        s.connect((SERVER_HOST, SERVER_PORT))
        s.settimeout(6.0)
        req = json.dumps({"text": text}, ensure_ascii=False) + "\n"
        s.sendall(req.encode('utf-8'))
        
        chunks = []
        while True:
            data = s.recv(4096)
            if not data:
                break
            chunks.append(data)
            if b"\n" in data:
                break
        s.close()
        
        raw_resp = b"".join(chunks).decode('utf-8').strip()
        res_obj = json.loads(raw_resp)
        return res_obj.get("translated", "")
    except Exception:
        return None

def run_server():
    """Servidor TCP local residente en RAM para inferencia de ultra-baja latencia"""
    # Pre-cargar modelos en RAM
    sys.stderr.write("[MarianMT Server] Pre-cargando modelos ONNX en RAM...\n")
    get_sessions()
    sys.stderr.write("[MarianMT Server] Modelos listos en RAM.\n")

    srv = socket.socket(socket.AF_INET, socket.SOCK_STREAM)
    srv.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1)
    try:
        srv.bind((SERVER_HOST, SERVER_PORT))
        srv.listen(5)
    except Exception as e:
        sys.stderr.write(f"[MarianMT Server] Ya existe otra instancia activa o puerto ocupado: {e}\n")
        return

    sys.stderr.write(f"[MarianMT Server] Servidor activo en {SERVER_HOST}:{SERVER_PORT}\n")
    sys.stderr.flush()

    while True:
        try:
            conn, _ = srv.accept()
            conn.settimeout(10.0)
            data_chunks = []
            while True:
                part = conn.recv(4096)
                if not part:
                    break
                data_chunks.append(part)
                if b"\n" in part:
                    break
            
            raw_req = b"".join(data_chunks).decode('utf-8-sig', errors='replace').strip()
            if raw_req:
                req_obj = json.loads(raw_req)
                input_text = req_obj.get("text", "")
                t0 = time.time()
                trans_text = translate(input_text)
                elapsed_ms = (time.time() - t0) * 1000
                sys.stderr.write(f"[MarianMT Server] Traducidos {len(input_text)} caracteres en {elapsed_ms:.1f} ms\n")
                resp = json.dumps({"translated": trans_text, "ms": elapsed_ms}, ensure_ascii=False) + "\n"
                conn.sendall(resp.encode('utf-8'))
            conn.close()
        except Exception as ex:
            sys.stderr.write(f"[MarianMT Server] Error en petición: {ex}\n")

def main():
    parser = argparse.ArgumentParser(description="Traductor local offline MarianMT EN->ES")
    parser.add_argument("--text", "-t", type=str, help="Texto en inglés a traducir")
    parser.add_argument("--file", "-f", type=str, help="Archivo con texto a traducir")
    parser.add_argument("--benchmark", action="store_true", help="Medir tiempo de inferencia")
    parser.add_argument("--serve", action="store_true", help="Iniciar servidor local residente en RAM")
    args = parser.parse_args()

    if args.serve:
        run_server()
        return

    content = ""
    if args.text:
        content = args.text
    elif args.file and os.path.exists(args.file):
        with open(args.file, "r", encoding="utf-8") as f:
            content = f.read()
    elif not sys.stdin.isatty():
        content = sys.stdin.read()

    if not content.strip():
        return

    t0 = time.time()

    # 1. Intentar traducir a través del servidor residente (ultra-rápido ~400ms)
    result = try_translate_via_server(content)

    # 2. Si el servidor no está corriendo, traducir en proceso localmente
    if result is None:
        result = translate(content)

    elapsed_ms = (time.time() - t0) * 1000

    if args.benchmark:
        sys.stderr.write(f"[MarianMT Local] {elapsed_ms:.1f} ms\n")

    sys.stdout.write(result)
    sys.stdout.flush()

if __name__ == "__main__":
    main()
