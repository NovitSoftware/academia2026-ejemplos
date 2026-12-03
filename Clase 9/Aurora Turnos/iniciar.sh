#!/usr/bin/env bash
# Arranca Aurora Turnos: el servidor de correo (Mailpit, en Docker) y la aplicación. Ctrl+C detiene la aplicación.
#   ./iniciar.sh                          puerto 5950
#   NVIDIA_API_KEY=nvapi-... ./iniciar.sh la clave de NVIDIA (si no, se lee de appsettings.Local.json)
#   OLLAMA_URL=http://otra:11434 ./iniciar.sh
set -euo pipefail
cd "$(dirname "$0")"

PUERTO="${PUERTO:-5950}"
OLLAMA="${OLLAMA_URL:-http://localhost:11434}"

command -v dotnet >/dev/null || { echo "✘ Falta el SDK de .NET 10: https://dotnet.microsoft.com/download"; exit 1; }
if ! curl -sf "$OLLAMA/api/tags" >/dev/null; then echo "✘ Ollama no responde en $OLLAMA. Inicialo con: ollama serve"; exit 1; fi
echo "▸ Ollama en $OLLAMA"

if command -v docker >/dev/null; then
  docker compose up -d mailpit >/dev/null && echo "▸ Mailpit: SMTP en el puerto 2525, bandeja en http://localhost:8026"
else
  echo "  ⚠ Sin Docker: los mails quedan en el outbox hasta que haya un servidor SMTP en localhost:2525"
fi

if [[ -n "${NVIDIA_API_KEY:-}" ]]; then echo "▸ Clave de NVIDIA: variable de entorno"
elif [[ -f appsettings.Local.json ]]; then echo "▸ Clave de NVIDIA: appsettings.Local.json"
else echo "  ⚠ Sin clave de NVIDIA: recordatorios y reprogramaciones los resuelve el modelo local (fallback, queda registrado)"; fi

echo "▸ Aurora Turnos en http://localhost:$PUERTO  (Ctrl+C para detener)"
exec dotnet run -c Release --urls "http://localhost:$PUERTO"
