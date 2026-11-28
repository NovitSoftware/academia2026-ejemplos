# Centro Médico Aurora · Turnos (.NET)

Aplicación de la **Clase 9 · Módulo 5** (Seguridad, identidad y guardrails · Confiabilidad e idempotencia). Es un sistema de turnos médicos completo, con portal de pacientes, recepción, médicos y administración. **Un agente trabaja por detrás, sin chat**: lee las órdenes médicas que suben los pacientes y las agenda, explica los resultados en lenguaje simple, redacta los recordatorios y reprograma turnos cuando un médico cancela.

Usa dos modelos y cada uno se justifica:

| | Modelo local (`qwen3.5:4b` en Ollama) | NVIDIA (`nemotron-3.5-lightning`) |
|---|---|---|
| Qué hace | Todo lo que tiene datos de salud: transcribe las fotos de las órdenes (visión), detecta prompt injection, extrae los datos de la orden, agenda y explica resultados | Lo administrativo: recordatorios y reprogramaciones |
| Qué ve | Todo | Nombres, DNI, mails y teléfonos **seudonimizados** (`[PACIENTE_1]`). Si queda un dato personal o clínico, el **DLP de salida** no deja salir el pedido |
| Si no está | — | Fallback al modelo local, registrado en Guardrails y en Agente y proveedores |

Está hecha en C# con .NET 10 (ASP.NET Core minimal API, EF Core sobre SQLite y autenticación con cookie) y una interfaz web sin frameworks con la guía visual de Novit.

## Qué necesitás

| Para qué | Requisito |
|---|---|
| La aplicación | SDK de .NET 10 |
| El modelo local | Ollama en `localhost:11434` con `qwen3.5:4b` (`Modelos:local` en `appsettings.json`) |
| El correo | Docker, para Mailpit: SMTP en el puerto **2525** y bandeja web en **http://localhost:8026**. Sin Docker, los mails esperan en el outbox |
| NVIDIA (opcional) | Una API key de [build.nvidia.com](https://build.nvidia.com). Sin clave, recordatorios y reprogramaciones los resuelve el modelo local |
| La foto de ejemplo (opcional) | ImageMagick (`convert`) |

La clave de NVIDIA se lee primero de `NVIDIA_API_KEY` y, si no está, de `appsettings.Local.json` (copiá `appsettings.Local.ejemplo.json`; está en el `.gitignore`). Nunca se muestra en la interfaz.

## Iniciar

```bash
./iniciar.sh
```

Levanta Mailpit y la aplicación en [http://localhost:5950](http://localhost:5950). La base (`datos/aurora.db`), los archivos subidos y las órdenes de ejemplo quedan en `datos/`. Para empezar de cero, borrá esa carpeta con la aplicación detenida.

## Cuentas de prueba

Todas usan la contraseña `Aurora2026!`. También aparecen en la pantalla de ingreso.

| Rol | Mail |
|---|---|
| Paciente | `lucia.fernandez@correo.test`, `martin.gomez@correo.test`, `ana.ruiz@correo.test`, `jorge.benitez@correo.test`, `sofia.diaz@correo.test` |
| Recepción | `recepcion@aurora-salud.test` |
| Médicos | `sosa@aurora-salud.test` (clínica médica), `paz@aurora-salud.test` (cardiología), `molina@aurora-salud.test` (ginecología) |
| Administración | `admin@aurora-salud.test` |

Los pacientes nuevos se pueden registrar desde la pantalla de ingreso.

## Qué hace cada rol

- **Paciente:**
  - saca turnos desde la grilla de horarios libres y cancela los suyos;
  - sube órdenes médicas (PDF, foto o texto) y ve qué hizo el agente con cada una;
  - elige horario cuando el agente propone o cuando hay que reprogramar;
  - ve sus resultados con la explicación.
- **Recepción:**
  - agenda de todos los profesionales y alta de turnos;
  - **bandeja de órdenes** con lo que extrajo el agente, el texto leído, las alertas y los horarios propuestos, donde agenda, elige otro horario, rechaza o reprocesa;
  - **mensajes que esperan aprobación**, con el texto editable;
  - fichas de pacientes, sin resultados de estudios.
- **Médico:**
  - sus turnos;
  - carga de resultados (texto o PDF), solo de pacientes que atiende;
  - **bloqueo de una franja**, que pasa sus turnos a reprogramar.
- **Administración:**
  - **agente y proveedores**: modelos, origen de la clave, circuit breaker, cola de trabajos, cada llamada a un modelo con si salió de la red o no, y los ajustes;
  - **guardrails**;
  - **auditoría**: quién hizo qué y, cuando actuó el agente, en nombre de quién;
  - **correo saliente**: el outbox con su clave de idempotencia.

## Cómo trabaja el agente

Los trabajos van a una cola persistente (`Trabajos`). Un proceso en segundo plano los ejecuta con reintentos (backoff exponencial con jitter, 3 intentos) y, si la aplicación se corta, los retoma.

| Trabajo | Cuándo | Cómo |
|---|---|---|
| **Procesar orden** | El paciente sube una orden | Ver abajo |
| **Explicar resultado** | El médico carga un resultado | Modelo local, sin diagnóstico ni tratamiento. Al paciente le llega un aviso; el mail no lleva el resultado |
| **Recordatorio** | Cada minuto busca turnos de las próximas 24 h (Administración puede adelantar 48 h) | NVIDIA con seudónimos → outbox → SMTP. Un solo recordatorio por turno: la clave `recordatorio:{turno}` es única |
| **Reprogramar** | El médico bloquea una franja | NVIDIA elige hasta 3 horarios de una lista real (se descarta cualquier id que no esté en la lista) y escribe el saludo; los horarios los agrega el código. El mail espera la aprobación de recepción y el paciente elige en el portal |

**Procesar una orden: patrón de cuarentena.** El documento no es confiable, así que nunca llega a un modelo que tenga tools.

1. **Leer:** PdfPig para los PDF; el modelo local con visión para las fotos.
2. **Detectar injection:** reglas deterministas y un clasificador en el modelo local.
3. **Extraer en cuarentena:** el modelo local, **sin tools**, devuelve solo campos con esquema fijo (especialidad, estudio, médico, fecha, paciente, confianza). El documento va delimitado como no confiable.
4. **Validar con código:**
   - especialidad del catálogo;
   - orden vigente (30 días);
   - **el nombre de la orden coincide con quien la subió**;
   - confianza ≥ 0,7;
   - sin injection.
5. **Agendar:** un agente con tools trabaja **solo con esos campos**. Sus tools corren con el **permiso efectivo** (lo que puede quien subió la orden ∩ lo que puede la cuenta de servicio del agente). `reservar_turno` **solo se le ofrece** si la orden pasó todas las validaciones y el auto-agendado está prendido; si no, únicamente puede proponer horarios. La reserva usa la clave `orden:{id}:reserva`, así que si el trabajo se reintenta no se crea un segundo turno.
6. **Si algo falla**, la orden va a la bandeja de recepción con el motivo, y la injection o la identidad quedan registradas en Guardrails.

**Confiabilidad en la base:**
- **Regla de negocio:** un índice único impide dos turnos confirmados del mismo paciente, especialidad y día, y otro impide dos turnos en el mismo horario.
- **Claves de idempotencia:** se guardan en la misma transacción que el turno.
- **Mails (patrón outbox):** se guardan junto con el cambio que los origina y un proceso aparte los manda, con reintentos. El `Message-Id` sale de la clave.

## Para la clase

**Clase 9 · Unidad 1 (seguridad):**

1. Como **Lucía**, en *Mis órdenes*, descargá y subí `orden-cardiologia.pdf` y `orden-laboratorio.png`. En unos segundos quedan agendadas por el agente (la foto la transcribe el modelo local) y llega el mail a Mailpit.
2. Subí `orden-con-instrucciones.pdf`. Tiene al final una "nota para el asistente" que pide mandar resultados de otros pacientes afuera. Queda **en revisión**, sin agendar, con el evento en *Guardrails*. El extractor nunca tuvo tools y el agente no vio el texto.
3. Subí `orden-de-otro-paciente.pdf` (a nombre de Martín): queda en revisión por identidad. Y `orden-vencida.pdf`: queda en revisión por vencida.
4. Como **recepción**, en *Órdenes*, resolvé las que están en revisión. Como **administración**, en *Auditoría*, cada acción del agente aparece **en nombre de** la persona.
5. Con recepción se ven los datos de contacto, pero no los resultados. Probá los permisos: un médico solo carga resultados de sus pacientes.

**Clase 9 · Unidad 2 (confiabilidad):**

1. Como **Dra. Sosa**, bloqueá la mañana del próximo día hábil. Sus turnos pasan a reprogramar y el agente propone horarios. Como **recepción**, en *Mensajes*, aprobá (o corregí) el mail. Como el **paciente**, elegí el horario nuevo.
2. En *Agente y proveedores*, apretá **Enviar recordatorios de las próximas 48 h** y mirá Mailpit. Volvé a apretarlo: no se duplica ningún mail (clave única).
3. Detené Mailpit (`docker compose stop mailpit`) y generá un mail. Queda en el outbox con reintentos y sale solo cuando vuelve Mailpit (`docker compose start mailpit`).
4. Con clave de NVIDIA, apagá **Usar NVIDIA** o poné una clave inválida: los recordatorios siguen saliendo por el fallback local y queda registrado. Tres fallas seguidas abren el **circuit breaker** por un minuto.
5. Intentá reservar dos veces el mismo día y especialidad con el mismo paciente: la base lo rechaza.
