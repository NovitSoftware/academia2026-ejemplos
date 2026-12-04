#!/usr/bin/env bash
# Arranca Vidriera: la telemetría (grafana/otel-lgtm en Docker) y la aplicación. Ctrl+C detiene la aplicación.
#   ./iniciar.sh                          puerto 5960
#   NVIDIA_API_KEY=nvapi-... ./iniciar.sh la clave de NVIDIA (si no, se lee de appsettings.Local.json)
#   OLLAMA_URL=http://otra:11434 ./iniciar.sh
set -euo pipefail
cd "$(dirname "$0")"

PUERTO="${PUERTO:-5960}"
OLLAMA="${OLLAMA_URL:-http://localhost:11434}"

command -v dotnet >/dev/null || { echo "✘ Falta el SDK de .NET 10: https://dotnet.microsoft.com/download"; exit 1; }
if ! curl -sf "$OLLAMA/api/tags" >/dev/null; then echo "✘ Ollama no responde en $OLLAMA. Inicialo con: ollama serve"; exit 1; fi
echo "▸ Ollama en $OLLAMA"
modelos=$(curl -sf "$OLLAMA/api/tags")
for m in qwen3.5:4b bge-m3 qwen3.5:9b; do
  grep -q "\"$m" <<<"$modelos" || echo "  ⚠ Falta $m en Ollama: ollama pull $m"
done

if command -v docker >/dev/null; then
  docker compose up -d otel-lgtm >/dev/null && echo "▸ Grafana en http://localhost:3020 (trazas, métricas y logs; tarda unos 20 s la primera vez)"
else
  echo "  ⚠ Sin Docker: la aplicación funciona igual, pero no hay trazas ni tablero en Grafana"
fi

if [[ -n "${NVIDIA_API_KEY:-}" ]]; then echo "▸ Clave de NVIDIA: variable de entorno"
elif [[ -f appsettings.Local.json ]]; then echo "▸ Clave de NVIDIA: appsettings.Local.json"
else echo "  ⚠ Sin clave de NVIDIA: las versiones 2.x responden con el fallback local (queda registrado en cada traza)"; fi

echo "▸ Vidriera en http://localhost:$PUERTO  (Ctrl+C para detener)"
exec dotnet run -c Release --urls "http://localhost:$PUERTO"
