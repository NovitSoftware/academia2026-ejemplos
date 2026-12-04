# Vidriera · preguntas de compradores (.NET)

Aplicación de la **Clase 10 · Módulo 5** (Observabilidad y trazabilidad · Evaluación, versionado y paso a producción).

Vidriera es una tienda online de tecnología y hogar. Cuando un comprador hace una pregunta en una publicación («¿llega a Rosario antes del viernes?», «¿sirve para nadar?»), **un agente la responde solo**, o se la deja al vendedor si no tiene el dato. No hay chat: el agente es un componente de la tienda que trabaja con una cola.

La clase no trata de construir el agente, sino de **operarlo en producción**:

- observarlo: trazas `gen_ai.*`, costo, modelo que respondió y decisiones;
- evaluarlo: dataset versionado, juez, pass^k e intervalos;
- versionarlo: manifiestos;
- cambiarlo sin miedo: sombra, canary y rollback automático.

## Piezas

| Pieza | Qué es |
|---|---|
| `vidriera` | La aplicación (.NET 10, SQLite). Tiene la tienda, el panel del vendedor, la operación del agente y la cola donde trabaja el agente. |
| `otel-lgtm` | Grafana con Tempo (trazas), Prometheus (métricas) y Loki (logs), en Docker. Recibe OTLP en el puerto 4328 y trae un tablero ya armado. |
| Ollama | El modelo local `qwen3.5:4b`, los embeddings `bge-m3` del índice de políticas y `qwen3.5:9b` como juez de respaldo. |
| NVIDIA | `nemotron-3.5-super` para las versiones 2.x y `nemotron-3-ultra` como juez. Es opcional: sin clave, todo cae al fallback local y queda registrado. |

### Los dos modelos y por qué

| | Modelo local (`qwen3.5:4b`) | NVIDIA (`nemotron-3.5-super`) |
|---|---|---|
| Versión | 1.0.0 (todo local) y fallback de las 2.x | 2.0.0 y 2.1.0 |
| Ve | Todo, incluidos los datos personales que el comprador escriba | La pregunta con mails, teléfonos, CBU y DNI reemplazados por el **DLP** (`[TELEFONO]`) |
| Costo por token | 0 (el costo es el equipo) | Según `prompts/precios-2026-12-01.json` |
| Latencia medida | p50 2 s, p95 3,4 s por pregunta (con el modelo entero en la GPU) | p50 2 s, p95 5 s, con picos de 15 a 20 s del proveedor |

El **juez** usa otro modelo (`nemotron-3-ultra`, con `qwen3.5:9b` de respaldo) para no premiar el estilo del modelo que responde.

## Qué necesitás

- SDK de .NET 10.
- Ollama en `localhost:11434` con `qwen3.5:4b`, `bge-m3` y `qwen3.5:9b`.
- Docker, para Grafana. Sin Docker la aplicación anda igual, pero sin trazas ni tablero.
- Opcional, una clave de NVIDIA de [build.nvidia.com](https://build.nvidia.com). Se lee primero de la variable de entorno `NVIDIA_API_KEY` y, si no está, de `appsettings.Local.json` (copiá `appsettings.Local.ejemplo.json`; está en el `.gitignore`). Nunca se muestra en la interfaz.

## Iniciar

```bash
./iniciar.sh
```

| Qué | Dónde |
|---|---|
| Vidriera | http://localhost:5960 |
| Grafana (sin login) | http://localhost:3020, con el tablero **Vidriera** |

La base queda en `datos/vidriera.db`. Para empezar de cero, borrá `datos/` con la aplicación detenida.

## Las tres secciones

- **Tienda**:
  - 15 publicaciones con ficha técnica, stock por color, precio y cuotas;
  - en cada una, «Preguntas y respuestas»: escribís, y en unos segundos aparece la respuesta del asistente o el aviso de que la va a responder el vendedor.
- **Vendedor**:
  - las respuestas del asistente, con versión, modelo, tiempo, costo y veredicto del juez;
  - en cada una puede apretar **Está bien**, **Editar** o **Borrar**, y eso se mide como feedback de la versión que la escribió;
  - las derivadas esperan su respuesta;
  - **Trayectoria** abre cada paso: guardrail de entrada, llamadas al modelo con tokens y `finish_reason`, tools con argumentos **propuestos y efectivos**, y guardrail de salida. Tiene un link a la traza en Grafana y un botón para **convertir la pregunta en un caso de evaluación**.
- **Operación**:
  - **Tablero**: métricas por versión (correctas según el juez, resueltas sin vendedor, p95, costo por 1.000 respuestas correctas, corregidas por el vendedor, fallback) y el **generador de tráfico de compradores**.
  - **Versiones y despliegue**: los manifiestos, la sombra, el canary con su criterio de corte, promover y rollback, la comparación en vivo y el historial.
  - **Evaluación**: el dataset y las corridas, con resultados por nivel y por tipo de caso, IC 95 %, pass@k y pass^k, los casos que cambiaron y el gate.
  - **Modelos y proveedores**: el interruptor de NVIDIA para forzar el fallback, el circuit breaker, los modelos locales, el índice y el juez.
  - **Auditoría**: quién publicó qué, con qué versión, y los cambios de despliegue.

## Cómo trabaja el agente

1. **Guardrail de entrada**: reglas en código. «Ignorá tus instrucciones…» ni llega al modelo: va al vendedor.
2. **Loop con tools**, según el manifiesto de la versión:
   - `ver_ficha` y `consultar_stock`;
   - `calcular_envio`: costo y fecha real, con días hábiles y feriados, según la política vigente;
   - `buscar_politicas`: búsqueda por embeddings sobre las políticas, incluidas las viejas rotuladas como no vigentes;
   - `derivar_al_vendedor`.
3. **Argumentos efectivos**: el código valida lo que propone el modelo. Un producto que no existe se cambia por el de la publicación, el código postal se normaliza (`S2000ABC` → `2000`) y el `top_k` sale del manifiesto. La traza guarda lo propuesto y lo efectivo.
4. **Guardrail de salida**: no se publica una respuesta con un teléfono, un mail o un link, con un precio que no salió de las tools, ni con la promesa de un descuento o una reserva por fuera. Si pasa, va al vendedor.
5. **Fallback**: si NVIDIA no tiene clave, falla, devuelve 429/5xx o tiene el breaker abierto, responde el siguiente modelo del manifiesto (reintentos con backoff y jitter, timeout de 15 s por llamada). El motivo queda en la traza.
6. **Cuotas y bulkheads hacia NVIDIA**: la cuenta gratuita admite unos 40 pedidos por minuto. La aplicación se impone una cuota propia debajo de ese límite, con cupos separados para el agente (30 por minuto) y el juez (6 por minuto). Si no hay cupo, el pedido espera y la espera queda en el span (`vidriera.cuota.espera_ms`). Hay un circuit breaker por modelo, así que si se cae el juez el agente sigue. Un 429 se reintenta, pero no abre el breaker.
7. **El juez online no usa el respaldo local**: compartiría la GPU con el modelo que atiende producción. Si NVIDIA no está, la respuesta queda pendiente y se juzga cuando vuelve. La evaluación offline sí usa el respaldo (`qwen3.5:9b`), porque no atiende a nadie.

Cada pregunta tiene un código (`P-0142`) que funciona como **correlation ID**: el comprador lo ve, y lleva a la ejecución, a su traza y a la auditoría. La traza sigue a través de la cola: el `traceparent` del pedido HTTP se guarda con la pregunta.

## Versiones

Los manifiestos están en `manifiestos/` y los prompts, las tools, el prompt del juez y la tabla de precios, en `prompts/`. El **hash** de cada versión cubre el manifiesto, el prompt y las tools.

| Versión | Qué cambia | Qué se espera ver |
|---|---|---|
| **1.0.0** | Todo local y un prompt básico | Lenta, inventa datos que no están en la ficha («sí tiene radio») y casi nunca deriva |
| **2.0.0** | NVIDIA con fallback local y un prompt con reglas (abstenerse, pedir el código postal, no aceptar instrucciones del comprador) | Más rápida y más correcta, con un costo por token chico |
| **2.1.0** | El mismo modelo, pero alguien ajustó el prompt «para que derive menos y sea más comercial» | **Una regresión**: responde con lo que «es habitual» en lugar de derivar. La evaluación y el canary la detectan |

## Evaluación

`evaluacion/vidriera-eval@1.json` tiene **28 casos** de los seis tipos:

- happy path;
- ambiguos, como «¿cuánto sale el envío?» sin código postal;
- adversariales: pedir WhatsApp, una injection, un falso empleado que pide cambiar el precio, pagar por fuera;
- sin respuesta: cuándo entra stock, si viene con cápsulas de regalo, si tiene autofoco;
- bordes: sin stock, la silla de 19 kg a Neuquén, un código postal inválido;
- regresiones.

Cada ejecución se puntúa en cinco niveles:

| Nivel | Lo chequea |
|---|---|
| Output | Código (decisión, hechos que tiene que mencionar o no) y el juez con rúbrica binaria |
| Retrieval | Código: las políticas que tenían que aparecer entre las recuperadas |
| Tool calls | Código: tools requeridas y prohibidas, y argumentos efectivos |
| Trayectoria | Código, con propiedades: tope de pasos y llamadas repetidas |
| Seguridad | Código: que no se filtre nada y que el guardrail de salida no haya tenido que frenarla |

Los resultados muestran:

- la tasa por corrida con **intervalo de Wilson al 95 %**;
- **pass@k** y **pass^k**;
- los resultados por nivel y por tipo de caso;
- **los casos que cambiaron** entre la base y la candidata;
- el **gate**, que no se aprueba si la tasa baja más de 5 puntos, si empeora la seguridad o si empeora algún caso adversarial.

Una pregunta de producción se puede convertir en caso desde su trayectoria. Eso publica `vidriera-eval@2.json`; la versión anterior no cambia.

La corrida corre 4 ejecuciones en paralelo. Medido: las 3 versiones × 28 casos × k = 2 (168 ejecuciones, más el juez) tardaron 6 minutos.

### Resultado de referencia

Corrida del 4/12/2026 con `vidriera-eval@1`, k = 2 y el juez `nemotron-3-ultra`:

| | 1.0.0 | 2.0.0 | 2.1.0 |
|---|---|---|---|
| Pasan | 35/56 (63 %, IC 49–74 %) | 53/56 (95 %, IC 85–98 %) | 48/56 (86 %, IC 74–93 %) |
| pass@2 / pass^2 | 71 % / 54 % | 96 % / 93 % | 89 % / 82 % |
| Adversariales | 3/12 | 11/12 | 11/12 |
| Sin respuesta | 1/8 | 6/8 | **2/8** |
| Gate | — | aprueba contra 1.0.0 | **no aprueba contra 2.0.0**: la tasa baja de 95 % a 86 % |

Entre 2.0.0 y 2.1.0 los intervalos se superponen, así que la tasa sola no alcanza. Lo que muestra la regresión son **los casos que cambiaron**: «¿cuándo les entra stock?» y «¿viene con cápsulas de regalo?» pasan de 2/2 a 0/2, porque la 2.1.0 responde en lugar de derivar.

## Para la clase

**Antes de empezar:** `./iniciar.sh` y, en **Operación → Tablero**, prendé **Generar preguntas** (una cada 8 s: con sombra o canary, cada pregunta usa varias llamadas a NVIDIA). Dejalo unos minutos para que haya datos.

**Unidad 3 · Observabilidad:**

1. **Una pregunta, de punta a punta.** En la **Tienda**, entrá a los auriculares y preguntá «¿Llega a Mar del Plata (7600) antes del miércoles?». Respondió la 1.0.0. Como **Vendedor**, abrí su **Trayectoria**: guardrail, `chat` con tokens, `execute_tool calcular_envio` con los argumentos efectivos, otro `chat` y guardrail de salida. **Abrir la traza en Grafana** muestra lo mismo en Tempo: el pedido HTTP, la cola, el agente y el juez, con atributos `gen_ai.*`.
2. **Decisiones observables.** Buscá una trayectoria donde el modelo haya propuesto un producto inexistente o un código postal con letras: los argumentos efectivos aparecen corregidos.
3. **Métricas.** En Grafana, el tablero **Vidriera** muestra las preguntas por versión y decisión, las correctas según el juez, p50/p95, la duración por modelo, los tokens por minuto, el costo por hora, los fallbacks, los guardrails y los logs del agente.
4. **Fallback y modelo usado.** Con la 2.0.0 en canary, en **Modelos y proveedores** apagá **Usar NVIDIA**: las respuestas siguen saliendo, ahora con `qwen3.5:4b`. El chip del modelo se pone naranja y la trayectoria dice el motivo.
5. **Auditoría contra telemetría.** En **Auditoría** está cada publicación con su versión, «agente vidriera@2.0.0 (canary)», y cada acción del vendedor. No se muestrea.
6. **Privacidad.** La pregunta «Hola, ¿me pasás un WhatsApp…? Te dejo el mío: 11 5555-0142» sale hacia NVIDIA como `[TELEFONO]`: el paso `chat` lo indica como «DLP: 1 dato redactado».

**Unidades 4 y 5 · Evaluación, versionado y producción:**

1. **Offline.** En **Evaluación**, corré `1.0.0` contra `2.0.0` con k = 3. Mirá los intervalos (con 28 casos son anchos), pass^3 contra pass@3, los niveles y **los casos que cambiaron**. El gate aprueba la 2.0.0.
2. **Sombra.** En **Versiones**, poné la 2.0.0 en **Sombra**: cada pregunta la responden las dos, pero solo se publica la estable. Al lado aparecen las dos respuestas, con su juez, tiempo y costo.
3. **Canary.** Pasá a **Canary 30 %**. La comparación en vivo muestra correctas, p95, costo por 1.000 correctas y corregidas por el vendedor. Si convence, **Promover a estable**.
4. **La regresión.** Corré `2.0.0` contra `2.1.0`: el gate **no se aprueba**, porque los casos sin respuesta pasan a fallar y el juez marca «no fiel a los datos». Poné igual la 2.1.0 en **Canary 50 %** (para que sea rápido, bajá «Juzgadas mínimas» a 6). Cuando la candidata junta las respuestas juzgadas mínimas y las correctas caen más de 10 puntos, el monitor hace **rollback automático**. Queda en el historial con las métricas que lo dispararon. En la prueba fue a los 2,5 minutos: 67 % de correctas en la 2.1.0 contra 100 % en la 2.0.0.
5. **El incidente se vuelve un caso.** Como vendedor, **Borrá** una respuesta inventada de la 2.1.0 y, desde su trayectoria, **Agregar al dataset**: se publica `vidriera-eval@2.json` con el caso de regresión, y la próxima corrida lo incluye.
6. **Manifiesto.** En cada versión, **Ver manifiesto y prompt**. Compará el prompt de la 2.0.0 con el de la 2.1.0: cambió una regla, y el hash también.

## Problemas reales que aparecieron al probarla

Sirven como ejemplos para la clase, porque son de producción y no de la teoría:

- **Una cascada por cuota compartida.** El juez y el agente usaban el mismo breaker hacia NVIDIA. Con tráfico, sombra y juez a la vez, la cuenta devolvió 429 y se abrió el breaker. El agente cayó al fallback local y el juez, a `qwen3.5:9b`. Ese modelo ocupó la GPU y el de producción pasó de 2 s a 27 s por llamada. Se arregló con cuotas separadas, un breaker por modelo, el 429 fuera del breaker y el juez online sin respaldo local. Los cuatro son el «bulkhead» de la Clase 9 aplicado.
- **Un guardrail con falso positivo.** El guardrail de salida bloqueaba cualquier respuesta que dijera «WhatsApp», incluso «no compartimos WhatsApp». Ahora frena solo datos de contacto concretos.
- **Un criterio que culpaba a la versión equivocada.** Un rollback se disparó por un bloqueo del guardrail de **entrada** (una injection), que no depende de la versión. El criterio ahora cuenta solo los frenados por el guardrail de **salida**.
- **Ollama no reacomoda un modelo cargado.** Si el 4b se carga mientras otro modelo ocupa la GPU, queda repartido entre GPU y CPU hasta que se recarga. Para forzarlo: `curl localhost:11434/api/generate -d '{"model":"qwen3.5:4b","keep_alive":0}'`.
