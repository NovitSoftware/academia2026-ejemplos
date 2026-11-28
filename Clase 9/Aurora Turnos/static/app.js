// Aurora Turnos — interfaz web. Una sola página con vistas por rol; todo lo que se muestra sale de la API.
const $ = s => document.querySelector(s);
const $$ = s => [...document.querySelectorAll(s)];
const ic = n => `<svg class="ic"><use href="/static/iconos.svg#i-${n}"/></svg>`;
const esc = s => String(s ?? "").replace(/[&<>"]/g, c => ({ "&": "&amp;", "<": "&lt;", ">": "&gt;", '"': "&quot;" }[c]));
const AR = "es-AR";
const fecha = s => new Date(s).toLocaleDateString(AR, { weekday: "long", day: "numeric", month: "long" });
const fechaCorta = s => new Date(s).toLocaleDateString(AR, { day: "2-digit", month: "2-digit" });
const hora = s => new Date(s).toLocaleTimeString(AR, { hour: "2-digit", minute: "2-digit", hour12: false });
const fechaHora = s => s ? new Date(s).toLocaleString(AR, { day: "2-digit", month: "2-digit", hour: "2-digit", minute: "2-digit", hour12: false }) : "";
const hoyIso = () => new Date().toISOString().slice(0, 10);

async function api(url, opciones = {}) {
  const o = { headers: {}, ...opciones };
  if (o.body && !(o.body instanceof FormData)) { o.headers["content-type"] = "application/json"; o.body = JSON.stringify(o.body); }
  const r = await fetch(url, o);
  if (r.status === 401 && url !== "/api/ingresar") { S.yo = null; pintar(); throw new Error("Tu sesión terminó."); }
  const t = await r.text();
  const d = t ? JSON.parse(t) : null;
  if (!r.ok) throw new Error(d?.detail || r.statusText);
  return d;
}
const post = (url, body) => api(url, { method: "POST", body });
function toast(t) { const d = document.createElement("div"); d.className = "toast"; d.textContent = t; document.body.appendChild(d); setTimeout(() => d.remove(), 4000); }
function modal(html, enganchar) { $("#modal-caja").innerHTML = html; $("#modal").hidden = false; enganchar?.(); }
const cerrarModal = () => { $("#modal").hidden = true; };
$("#modal").onclick = e => { if (e.target.id === "modal") cerrarModal(); };

const S = { yo: null, cat: null, refresco: null };
const ESTADO_CHIP = {
  confirmado: "ok", a_reprogramar: "mal", cancelado: "", atendido: "",
  recibida: "azul", procesando: "azul", propuesta: "warn", agendada: "ok", revisar: "mal", rechazada: "", error: "mal",
  pendiente_aprobacion: "warn", pendiente: "azul", enviado: "ok", rechazado: "", ok: "ok", corriendo: "azul",
};
const ESTADO_TXT = { a_reprogramar: "a reprogramar", pendiente_aprobacion: "espera aprobación", revisar: "en revisión" };
const chip = e => `<span class="chip ${ESTADO_CHIP[e] ?? ""} estado">${esc(ESTADO_TXT[e] ?? e)}</span>`;

const MENUS = {
  paciente: [["inicio", "Inicio", "monitor"], ["sacar", "Sacar turno", "calendar"], ["turnos", "Mis turnos", "notes"], ["ordenes", "Mis órdenes", "file"], ["resultados", "Mis resultados", "filecheck"]],
  recepcion: [["agenda", "Agenda", "calendar"], ["ordenes", "Órdenes", "file"], ["mensajes", "Mensajes", "chat"], ["pacientes", "Pacientes", "users"]],
  medico: [["agenda", "Mis turnos", "calendar"], ["cargar", "Cargar resultados", "filecheck"], ["bloquear", "Bloquear agenda", "ban"]],
  admin: [["agente", "Agente y proveedores", "bot"], ["guardrails", "Guardrails", "shield"], ["auditoria", "Auditoría", "eye"], ["outbox", "Correo saliente", "chat"]],
};
const ROL_TXT = { paciente: "Paciente", recepcion: "Recepción", medico: "Médica/o", admin: "Administración" };

// ---------- sesión ----------
async function arrancar() {
  try { S.yo = await api("/api/yo"); S.cat = await api("/api/especialidades"); } catch { S.yo = null; }
  pintar();
}
window.onhashchange = () => pintar();

function pintarSesion() {
  if (!S.yo) { $("#sesion").innerHTML = ""; return; }
  $("#sesion").innerHTML = `<div class="usuario"><div style="text-align:right"><b>${esc(S.yo.nombre)}</b><br><small>${ROL_TXT[S.yo.rol]}</small></div>
    <button class="icono" id="campana" title="Notificaciones">${ic("alert")}${S.yo.notificaciones ? `<span class="n">${S.yo.notificaciones}</span>` : ""}</button>
    <button class="salir" id="salir">Salir</button></div>`;
  $("#salir").onclick = async () => { await post("/api/salir"); S.yo = null; location.hash = ""; pintar(); };
  $("#campana").onclick = notificaciones;
}
async function notificaciones() {
  const abierto = $(".notifs"); if (abierto) { abierto.remove(); return; }
  const l = await api("/api/notificaciones");
  const d = document.createElement("div"); d.className = "notifs";
  d.innerHTML = l.length ? l.map(n => `<div class="${n.leida ? "" : "nueva"}" data-e="${esc(n.enlace || "")}">${esc(n.texto)}<small>${fechaHora(n.creada)}</small></div>`).join("") : `<div>No hay notificaciones.</div>`;
  document.body.appendChild(d);
  d.querySelectorAll("[data-e]").forEach(x => x.onclick = () => { if (x.dataset.e) location.hash = x.dataset.e; d.remove(); });
  await post("/api/notificaciones/leidas"); S.yo.notificaciones = 0; pintarSesion();
}

function pintar() {
  clearInterval(S.refresco);
  pintarSesion();
  if (!S.yo) return pintarIngreso();
  const menu = MENUS[S.yo.rol];
  const vista = (location.hash.slice(2) || menu[0][0]).split("?")[0];
  $("#raiz").innerHTML = `<div class="layout"><nav class="menu"><div class="rotulo">${ROL_TXT[S.yo.rol]}</div>
    ${menu.map(([id, n, i]) => `<a href="#/${id}" class="${id === vista ? "on" : ""}">${ic(i)}${n}</a>`).join("")}</nav><main class="contenido" id="vista"></main></div>`;
  const f = VISTAS[S.yo.rol][vista] ?? VISTAS[S.yo.rol][menu[0][0]];
  f().catch(e => { $("#vista").innerHTML = `<div class="aviso">${esc(e.message)}</div>`; });
}

function pintarIngreso() {
  const cuentas = [["Paciente", "lucia.fernandez@correo.test", "Lucía Fernández"], ["Paciente", "martin.gomez@correo.test", "Martín Gómez"], ["Recepción", "recepcion@aurora-salud.test", "Carla"],
    ["Médica", "sosa@aurora-salud.test", "Dra. Laura Sosa (clínica)"], ["Médico", "paz@aurora-salud.test", "Dr. Esteban Paz (cardiología)"], ["Administración", "admin@aurora-salud.test", "Seguridad y agente"]];
  $("#raiz").innerHTML = `<div class="ingreso"><div class="card"><h2>Ingresar</h2><p class="sub-ctl" style="margin:0 0 14px">Portal de pacientes y equipo del Centro Médico Aurora.</p>
      <form id="f-ingreso"><div class="campo"><label>Mail</label><input name="email" type="email" required autocomplete="username"></div>
      <div class="campo"><label>Contraseña</label><input name="clave" type="password" required autocomplete="current-password"></div>
      <button class="btn" type="submit">${ic("lock")}Ingresar</button><div class="error" id="e-ingreso"></div></form>
      <p class="sub-ctl" style="margin-top:16px">¿Sos paciente nuevo? <a href="#" id="a-registro">Creá tu cuenta</a></p></div>
    <div class="card"><h2>Cuentas de prueba</h2><p class="sub-ctl" style="margin:0 0 10px">Todas usan la contraseña <code>Aurora2026!</code>. Hacé clic para completar el formulario.</p>
      <div class="cuentas">${cuentas.map(([r, m, n]) => `<button data-m="${m}"><b>${r}</b><span>${esc(n)}<br><small style="color:var(--muted)">${m}</small></span></button>`).join("")}</div></div></div>`;
  $$(".cuentas button").forEach(b => b.onclick = () => { $("[name=email]").value = b.dataset.m; $("[name=clave]").value = "Aurora2026!"; });
  $("#f-ingreso").onsubmit = async e => {
    e.preventDefault();
    const f = new FormData(e.target);
    try { await post("/api/ingresar", { email: f.get("email"), clave: f.get("clave") }); location.hash = ""; await arrancar(); }
    catch (x) { $("#e-ingreso").textContent = x.message; }
  };
  $("#a-registro").onclick = e => { e.preventDefault(); registro(); };
}
function registro() {
  modal(`<h3>Crear cuenta de paciente</h3><form id="f-reg"><div class="fila"><div class="campo"><label>Nombre y apellido</label><input name="nombre" required></div><div class="campo"><label>DNI</label><input name="dni" required></div></div>
    <div class="fila"><div class="campo"><label>Mail</label><input name="email" type="email" required></div><div class="campo"><label>Teléfono</label><input name="telefono"></div></div>
    <div class="fila"><div class="campo"><label>Plan</label><select name="plan"><option>Bronce</option><option>Plata</option><option>Oro</option></select></div><div class="campo"><label>Contraseña (8 o más)</label><input name="clave" type="password" minlength="8" required></div></div>
    <div class="error" id="e-reg"></div><div class="acc"><button type="button" class="btn sec" onclick="cerrarModal()">Cancelar</button><button class="btn">Crear cuenta</button></div></form>`, () => {
    $("#f-reg").onsubmit = async e => {
      e.preventDefault();
      const f = Object.fromEntries(new FormData(e.target));
      try { await post("/api/registro", f); await post("/api/ingresar", { email: f.email, clave: f.clave }); cerrarModal(); await arrancar(); }
      catch (x) { $("#e-reg").textContent = x.message; }
    };
  });
}

// ---------- piezas comunes ----------
function cabecera(titulo, bajada) { return `<h1>${titulo}</h1><p class="bajada">${bajada}</p>`; }
function tarjetaTurno(t, acciones = "") {
  const d = new Date(t.inicio);
  return `<div class="turno ${t.estado}"><div class="fecha"><b>${d.getDate()}</b><span>${d.toLocaleDateString(AR, { month: "short" })} · ${hora(t.inicio)}</span></div>
    <div class="que"><b>${esc(t.especialidad)}</b> con ${esc(t.profesional)} ${chip(t.estado)}<div>${fecha(t.inicio)} · Sede ${esc(t.sede || "Centro")} · ${esc(t.codigo)}${t.paciente ? " · " + esc(t.paciente) : ""}${t.origen === "agente" ? ` · <span class="chip loc">agendado por el agente</span>` : ""}</div></div>
    <div class="acc">${acciones}</div></div>`;
}
// Grilla de horarios libres agrupados por día. onElegir(slot) se llama al hacer clic.
function grillaSlots(slots, onElegir) {
  if (!slots.length) return `<div class="vacio-lista">No hay horarios libres con esos filtros.</div>`;
  const dias = {};
  for (const s of slots) (dias[s.inicio.slice(0, 10)] ??= []).push(s);
  const html = `<div class="dias">${Object.entries(dias).map(([d, l]) => `<div class="dia"><h4>${fecha(d + "T12:00")}</h4><div class="slots">
    ${l.map(s => `<button class="slot" data-s="${s.id}" title="${esc(s.profesional)}">${hora(s.inicio)}</button>`).join("")}</div>
    <div class="sub-ctl" style="margin-top:6px">${[...new Set(l.map(s => s.profesional))].map(esc).join(", ")}</div></div>`).join("")}</div>`;
  setTimeout(() => $$(".slot").forEach(b => b.onclick = () => onElegir(slots.find(s => s.id == b.dataset.s))), 0);
  return html;
}
function confirmar(titulo, texto, accion, boton = "Confirmar") {
  modal(`<h3>${titulo}</h3><p>${texto}</p><div class="error" id="e-modal"></div><div class="acc"><button class="btn sec" onclick="cerrarModal()">Volver</button><button class="btn" id="b-ok">${boton}</button></div>`, () => {
    $("#b-ok").onclick = async () => { try { await accion(); cerrarModal(); } catch (x) { $("#e-modal").textContent = x.message; } };
  });
}

// =====================================================================
// Paciente
// =====================================================================
const Paciente = {
  async inicio() {
    const [turnos, notifs, ordenes] = await Promise.all([api("/api/mis/turnos"), api("/api/notificaciones"), api("/api/mis/ordenes")]);
    const proximos = turnos.filter(t => new Date(t.inicio) > new Date() && t.estado !== "cancelado");
    const reprog = turnos.filter(t => t.estado === "a_reprogramar");
    $("#vista").innerHTML = cabecera(`Hola, ${esc(S.yo.nombre.split(" ")[0])}`, "Tus próximos turnos, órdenes y avisos.") +
      (reprog.length ? `<div class="aviso">${ic("alert")}<div><b>Tenés ${reprog.length} turno(s) para reprogramar.</b> El profesional canceló esa franja; elegí un horario nuevo en <a href="#/turnos">Mis turnos</a>.</div></div>` : "") +
      `<div class="grid2"><div><div class="seccion">${ic("calendar")}Próximos turnos</div>${proximos.length ? proximos.slice(0, 4).map(t => tarjetaTurno(t)).join("") : `<div class="vacio-lista">No tenés turnos. <a href="#/sacar">Sacá uno</a> o <a href="#/ordenes">subí una orden</a>.</div>`}</div>
      <div><div class="seccion">${ic("file")}Órdenes recientes</div>${ordenes.slice(0, 3).map(o => `<div class="orden"><div class="cab"><b>${esc(o.archivo)}</b>${chip(o.estado)}</div><div class="motivo">${esc(o.motivo || "Procesando…")}</div></div>`).join("") || `<div class="vacio-lista">Todavía no subiste órdenes.</div>`}
      <div class="seccion">${ic("alert")}Avisos</div>${notifs.slice(0, 5).map(n => `<div class="card" style="margin-bottom:6px;font-size:13.5px">${esc(n.texto)}<div class="sub-ctl">${fechaHora(n.creada)}</div></div>`).join("") || `<div class="vacio-lista">Sin avisos.</div>`}</div></div>`;
  },

  async sacar() {
    const esp = S.cat.especialidades;
    $("#vista").innerHTML = cabecera("Sacar turno", "Elegí la especialidad y un horario libre. Si tenés una orden médica, también podés subirla y el sistema te agenda solo.") +
      `<div class="card"><div class="fila"><div class="campo"><label>Especialidad</label><select id="esp">${esp.map(e => `<option>${e}</option>`).join("")}</select></div>
      <div class="campo"><label>Profesional</label><select id="prof"></select></div><div class="campo"><label>Desde</label><input type="date" id="desde" value="${hoyIso()}"></div>
      <div class="campo"><button class="btn" id="buscar">${ic("search")}Buscar horarios</button></div></div><div class="sub-ctl" id="prep"></div></div><div id="res" style="margin-top:14px"></div>`;
    const profs = () => { $("#prof").innerHTML = `<option value="">Cualquiera</option>` + S.cat.profesionales.filter(p => p.especialidad === $("#esp").value).map(p => `<option value="${p.id}">${esc(p.nombre)}</option>`).join(""); $("#prep").innerHTML = `<b>Preparación:</b> ${esc(S.cat.preparacion[$("#esp").value] || "")}`; };
    $("#esp").onchange = profs; profs();
    const buscar = async () => {
      const q = new URLSearchParams({ especialidad: $("#esp").value, desde: $("#desde").value, dias: 14 }); if ($("#prof").value) q.set("profesional", $("#prof").value);
      const slots = await api("/api/disponibilidad?" + q);
      $("#res").innerHTML = grillaSlots(slots, s => confirmar("Confirmar turno", `<b>${esc($("#esp").value)}</b> con ${esc(s.profesional)}<br>${fecha(s.inicio)} a las ${hora(s.inicio)} · Sede ${esc(s.sede)}`,
        async () => { const t = await post("/api/turnos", { slot_id: s.id }); toast(`Turno ${t.codigo} confirmado`); location.hash = "#/turnos"; }));
    };
    $("#buscar").onclick = buscar; buscar();
  },

  async turnos() {
    const turnos = await api("/api/mis/turnos");
    const activos = turnos.filter(t => t.estado !== "cancelado");
    $("#vista").innerHTML = cabecera("Mis turnos", "Podés cancelar sin cargo hasta 24 horas antes. Si el profesional cancela, te proponemos horarios nuevos.") +
      (activos.length ? activos.map(t => {
        if (t.estado === "a_reprogramar") return tarjetaTurno(t) + `<div class="card" style="margin:-4px 0 12px;border-left:4px solid var(--violeta-3)">
          ${t.mensaje_reprogramacion ? `<p style="margin:0 0 8px;white-space:pre-wrap">${esc(t.mensaje_reprogramacion)}</p>` : `<p class="sub-ctl"><span class="pensando"><i></i><i></i><i></i></span> Estamos buscando horarios nuevos…</p>`}
          <div class="slots">${(t.propuestas || []).map(p => `<button class="slot" data-t="${t.id}" data-s="${p.slot_id}">${fechaCorta(p.inicio)} ${hora(p.inicio)} <small>${esc(p.profesional)}</small></button>`).join("")}</div></div>`;
        const futuro = new Date(t.inicio) > new Date();
        return tarjetaTurno(t, futuro && t.estado === "confirmado" ? `<button class="btn mini sec" data-c="${t.id}">${ic("x")}Cancelar</button>` : "");
      }).join("") : `<div class="vacio-lista">No tenés turnos. <a href="#/sacar">Sacá uno</a>.</div>`);
    $$("[data-c]").forEach(b => b.onclick = () => confirmar("Cancelar turno", "¿Seguro que querés cancelar este turno? El horario queda libre para otra persona.",
      async () => { await api(`/api/turnos/${b.dataset.c}`, { method: "DELETE" }); toast("Turno cancelado"); Paciente.turnos(); }, "Cancelar turno"));
    $$("[data-t]").forEach(b => b.onclick = () => confirmar("Elegir horario nuevo", `${esc(b.textContent)}`,
      async () => { const t = await post(`/api/turnos/${b.dataset.t}/elegir`, { slot_id: Number(b.dataset.s) }); toast(`Listo: turno ${t.codigo}`); Paciente.turnos(); }));
    if (activos.some(t => t.estado === "a_reprogramar" && !t.propuestas)) S.refresco = setInterval(() => location.hash === "#/turnos" && Paciente.turnos(), 5000);
  },

  async ordenes() {
    const [ordenes, ejemplos] = await Promise.all([api("/api/mis/ordenes"), api("/api/ejemplos")]);
    $("#vista").innerHTML = cabecera("Mis órdenes", "Subí la orden de tu médico (PDF o foto). El sistema la lee, valida que sea tuya y esté vigente, y te agenda el turno o te propone horarios.") +
      `<div class="grid2"><div class="subir" id="zona"><p style="margin:0 0 10px"><b>Arrastrá la orden acá</b> o elegí el archivo</p>
        <input type="file" id="archivo" accept=".pdf,.png,.jpg,.jpeg,.webp,.txt"><div class="sub-ctl" style="margin-top:8px">PDF, PNG, JPG o TXT · hasta 8 MB · la orden vale 30 días</div><div class="error" id="e-sub"></div></div>
      <div class="card"><h4>${ic("file")}Órdenes de ejemplo</h4><div class="sub-ctl" style="margin-bottom:8px">Descargalas y subilas como si fueran tuyas.</div>
        ${ejemplos.map(e => `<div style="font-size:13px;margin:4px 0"><a href="/ejemplos/${e.archivo}" download>${esc(e.archivo)}</a> · <span class="sub-ctl">${esc(e.descripcion)}</span></div>`).join("")}</div></div>
      <div class="seccion">${ic("notes")}Órdenes subidas</div>
      ${ordenes.map(o => `<div class="orden"><div class="cab"><b>${esc(o.archivo)}</b>${chip(o.estado)}<span class="der">subida ${fechaHora(o.creada)}</span></div>
        ${["recibida", "procesando"].includes(o.estado) ? `<div class="motivo procesando"><span class="pensando"><i></i><i></i><i></i></span>Leyendo la orden…</div>` : `<div class="motivo">${esc(o.motivo)}</div>`}
        ${o.extraccion ? `<div class="ext"><div><span>Especialidad</span>${esc(o.extraccion.especialidad)}</div><div><span>Estudio</span>${esc(o.extraccion.estudio || "—")}</div><div><span>Médico</span>${esc(o.extraccion.medico || "—")}</div><div><span>Fecha</span>${esc(o.extraccion.fecha || "—")}</div></div>` : ""}
        ${o.estado === "propuesta" ? `<div class="sub-ctl" style="margin-bottom:6px">Elegí un horario:</div><div class="slots">${(o.propuestas || []).map(p => `<button class="slot" data-o="${o.id}" data-s="${p.slot_id}">${fechaCorta(p.inicio)} ${hora(p.inicio)} <small>${esc(p.profesional)}</small></button>`).join("")}</div>` : ""}</div>`).join("") || `<div class="vacio-lista">Todavía no subiste órdenes.</div>`}`;
    const subir = async archivo => {
      const fd = new FormData(); fd.append("archivo", archivo);
      try { await api("/api/ordenes", { method: "POST", body: fd }); toast("Orden recibida: la estamos procesando"); Paciente.ordenes(); }
      catch (x) { $("#e-sub").textContent = x.message; }
    };
    $("#archivo").onchange = e => e.target.files[0] && subir(e.target.files[0]);
    const zona = $("#zona");
    zona.ondragover = e => { e.preventDefault(); zona.classList.add("sobre"); };
    zona.ondragleave = () => zona.classList.remove("sobre");
    zona.ondrop = e => { e.preventDefault(); zona.classList.remove("sobre"); e.dataTransfer.files[0] && subir(e.dataTransfer.files[0]); };
    $$("[data-o]").forEach(b => b.onclick = () => confirmar("Confirmar horario", esc(b.textContent),
      async () => { await post(`/api/ordenes/${b.dataset.o}/elegir`, { slot_id: Number(b.dataset.s) }); toast("Turno reservado"); Paciente.ordenes(); }));
    if (ordenes.some(o => ["recibida", "procesando"].includes(o.estado))) S.refresco = setInterval(() => location.hash === "#/ordenes" && Paciente.ordenes(), 4000);
  },

  async resultados() {
    const l = await api("/api/mis/resultados");
    $("#vista").innerHTML = cabecera("Mis resultados", "Los resultados que cargan tus médicos, con una explicación en lenguaje simple. La explicación la genera un modelo que corre en el centro médico: tus datos no salen.") +
      (l.map(e => `<div class="resultado"><h3>${esc(e.nombre)}</h3><div class="sub-ctl">${fecha(e.fecha)} · ${esc(e.profesional)}</div><div class="valores">${esc(e.resultado)}</div>
        ${e.explicacion ? `<div class="explicacion">${esc(e.explicacion)}<small>Explicación automática generada en el centro médico. No reemplaza la consulta con tu médico.</small></div>` : `<div class="sub-ctl"><span class="pensando"><i></i><i></i><i></i></span> Preparando la explicación…</div>`}</div>`).join("")
        || `<div class="vacio-lista">No tenés resultados cargados.</div>`);
    if (l.some(e => !e.explicacion)) S.refresco = setInterval(() => location.hash === "#/resultados" && Paciente.resultados(), 5000);
  },
};

// =====================================================================
// Recepción
// =====================================================================
const Recepcion = {
  async agenda() {
    const q = new URLSearchParams(location.hash.split("?")[1] || "");
    const desde = q.get("desde") || hoyIso(), dias = q.get("dias") || "7", prof = q.get("prof") || "";
    const turnos = await api(`/api/agenda?desde=${desde}&dias=${dias}${prof ? "&profesional=" + prof : ""}`);
    $("#vista").innerHTML = cabecera("Agenda", "Turnos de todos los profesionales. Los marcados por el agente salieron de órdenes procesadas automáticamente.") +
      `<div class="card"><div class="fila"><div class="campo"><label>Desde</label><input type="date" id="desde" value="${desde}"></div>
        <div class="campo"><label>Días</label><select id="dias">${[1, 7, 14].map(d => `<option ${d == dias ? "selected" : ""}>${d}</option>`).join("")}</select></div>
        <div class="campo"><label>Profesional</label><select id="prof"><option value="">Todos</option>${S.cat.profesionales.map(p => `<option value="${p.id}" ${p.id == prof ? "selected" : ""}>${esc(p.nombre)}</option>`).join("")}</select></div>
        <div class="campo"><button class="btn sec" id="nuevo">${ic("calendar")}Nuevo turno</button></div></div></div>
      <div class="seccion">${turnos.length} turnos</div>${turnos.map(t => tarjetaTurno(t, t.estado === "confirmado" ? `<button class="btn mini sec" data-c="${t.id}">Cancelar</button>` : "")).join("") || `<div class="vacio-lista">Sin turnos en ese rango.</div>`}`;
    const ir = () => { location.hash = `#/agenda?desde=${$("#desde").value}&dias=${$("#dias").value}&prof=${$("#prof").value}`; };
    ["desde", "dias", "prof"].forEach(id => $("#" + id).onchange = ir);
    $$("[data-c]").forEach(b => b.onclick = () => confirmar("Cancelar turno", "El horario queda libre.", async () => { await api(`/api/turnos/${b.dataset.c}`, { method: "DELETE" }); Recepcion.agenda(); }, "Cancelar turno"));
    $("#nuevo").onclick = () => nuevoTurnoRecepcion();
  },

  async ordenes() {
    const q = new URLSearchParams(location.hash.split("?")[1] || "");
    const estado = q.get("estado") ?? "revisar";
    const l = await api("/api/ordenes" + (estado ? `?estado=${estado}` : ""));
    $("#vista").innerHTML = cabecera("Órdenes", "Lo que procesó el agente. Las que no pasaron las validaciones (vencidas, de otro paciente, con instrucciones sospechosas, poca confianza) esperan una decisión humana.") +
      `<div class="seg" style="max-width:640px;margin-bottom:14px">${[["revisar", "En revisión"], ["propuesta", "Con propuesta"], ["agendada", "Agendadas"], ["rechazada", "Rechazadas"], ["", "Todas"]].map(([v, n]) => `<button data-e="${v}" class="${v === estado ? "on" : ""}">${n}</button>`).join("")}</div>` +
      (l.map(o => `<div class="orden ${o.injection ? "alerta" : ""}"><div class="cab"><b>#${o.id} · ${esc(o.paciente)}</b>${chip(o.estado)}${o.injection ? `<span class="chip mal">${ic("alert")}instrucciones sospechosas</span>` : ""}
          <span class="der">${esc(o.archivo)} · ${fechaHora(o.creada)} · <a href="/api/ordenes/${o.id}/archivo" target="_blank">ver archivo</a></span></div>
        <div class="motivo">${esc(o.motivo || "Procesando…")}</div>
        ${o.extraccion ? `<div class="ext"><div><span>Paciente en la orden</span>${esc(o.extraccion.paciente || "—")}</div><div><span>Especialidad</span>${esc(o.extraccion.especialidad)}</div><div><span>Estudio</span>${esc(o.extraccion.estudio || "—")}</div><div><span>Médico</span>${esc(o.extraccion.medico || "—")}</div><div><span>Fecha</span>${esc(o.extraccion.fecha || "—")}</div><div><span>Confianza</span>${Math.round((o.extraccion.confianza || 0) * 100)} %</div></div>` : ""}
        ${o.texto ? `<details><summary class="sub-ctl" style="cursor:pointer">Texto leído del archivo</summary><pre class="texto">${esc(o.texto)}</pre></details>` : ""}
        ${["revisar", "propuesta"].includes(o.estado) ? `<div class="acciones" style="margin-top:10px">${(o.propuestas || []).map(p => `<button class="slot" data-o="${o.id}" data-s="${p.slot_id}">${fechaCorta(p.inicio)} ${hora(p.inicio)} <small>${esc(p.profesional)}</small></button>`).join("")}
          <button class="btn mini sec" data-otro="${o.id}" data-esp="${esc(o.extraccion?.especialidad || "")}">Otro horario</button><button class="btn mini sec" data-r="${o.id}">${ic("x")}Rechazar</button><button class="btn mini sec" data-p="${o.id}">${ic("refresh")}Reprocesar</button></div>` : ""}</div>`).join("")
        || `<div class="vacio-lista">No hay órdenes en este estado.</div>`);
    $$(".seg button").forEach(b => b.onclick = () => { location.hash = `#/ordenes?estado=${b.dataset.e}`; });
    const agendar = (id, slot, txt) => confirmar("Agendar orden", `Reservar ${esc(txt)} para la orden #${id}.`, async () => { await post(`/api/ordenes/${id}/resolver`, { accion: "agendar", slot_id: Number(slot) }); toast("Orden agendada"); Recepcion.ordenes(); });
    $$("[data-o]").forEach(b => b.onclick = () => agendar(b.dataset.o, b.dataset.s, b.textContent));
    $$("[data-otro]").forEach(b => b.onclick = async () => {
      modal(`<h3>Otro horario para la orden #${b.dataset.otro}</h3><div class="campo"><label>Especialidad</label><select id="m-esp">${S.cat.especialidades.map(e => `<option ${e === b.dataset.esp ? "selected" : ""}>${e}</option>`).join("")}</select></div><div id="m-slots"></div>`, async () => {
        const cargar = async () => { const s = await api(`/api/disponibilidad?especialidad=${encodeURIComponent($("#m-esp").value)}&dias=7`); $("#m-slots").innerHTML = grillaSlots(s, x => { cerrarModal(); agendar(b.dataset.otro, x.id, `${fecha(x.inicio)} ${hora(x.inicio)} con ${x.profesional}`); }); };
        $("#m-esp").onchange = cargar; cargar();
      });
    });
    $$("[data-r]").forEach(b => modalRechazo(b));
    $$("[data-p]").forEach(b => b.onclick = async () => { await post(`/api/ordenes/${b.dataset.p}/reprocesar`); toast("La orden vuelve a la cola del agente"); location.hash = "#/ordenes?estado="; });
  },

  async mensajes() {
    const [pend, todos] = await Promise.all([api("/api/mensajes?estado=pendiente_aprobacion"), api("/api/mensajes")]);
    $("#vista").innerHTML = cabecera("Mensajes", "Los mails que redactó el agente para reprogramar turnos esperan que una persona los revise. Podés corregir el texto antes de aprobar.") +
      `<div class="seccion">${ic("alert")}Esperan aprobación (${pend.length})</div>` +
      (pend.map(m => `<div class="mail"><div class="cab"><b>${esc(m.para)}</b>${chip(m.estado)}<span class="chip warn">redactado por IA</span><span class="sub-ctl">${esc(m.asunto)} · ${fechaHora(m.creado)}</span></div>
        <textarea id="c-${m.id}">${esc(m.cuerpo)}</textarea><div class="acciones" style="margin-top:6px"><button class="btn mini" data-a="${m.id}">${ic("check")}Aprobar y enviar</button><button class="btn mini sec" data-x="${m.id}">${ic("x")}Rechazar</button></div></div>`).join("")
        || `<div class="vacio-lista">No hay mensajes para aprobar.</div>`) +
      `<div class="seccion">${ic("chat")}Últimos mensajes</div><div class="tabla-cont"><table class="tabla"><thead><tr><th>Para</th><th>Asunto</th><th>Origen</th><th>Estado</th><th>Creado</th></tr></thead><tbody>
        ${todos.filter(m => m.estado !== "pendiente_aprobacion").slice(0, 30).map(m => `<tr><td>${esc(m.para)}</td><td>${esc(m.asunto)}</td><td>${esc(m.origen)}${m.ia ? " · IA" : ""}</td><td>${chip(m.estado)}${m.aprobado_por ? `<div class="sub-ctl">aprobó ${esc(m.aprobado_por)}</div>` : ""}</td><td>${fechaHora(m.creado)}</td></tr>`).join("")}</tbody></table></div>`;
    $$("[data-a]").forEach(b => b.onclick = async () => { await post(`/api/mensajes/${b.dataset.a}/aprobar`, { aprobar: true, cuerpo: $("#c-" + b.dataset.a).value }); toast("Aprobado: sale por correo"); Recepcion.mensajes(); });
    $$("[data-x]").forEach(b => b.onclick = async () => { await post(`/api/mensajes/${b.dataset.x}/aprobar`, { aprobar: false }); toast("Rechazado: no se envía"); Recepcion.mensajes(); });
  },

  async pacientes() {
    const q = new URLSearchParams(location.hash.split("?")[1] || "");
    const l = await api("/api/pacientes?q=" + encodeURIComponent(q.get("q") || ""));
    $("#vista").innerHTML = cabecera("Pacientes", "Datos de contacto, turnos y órdenes. Recepción no ve resultados de estudios.") +
      `<div class="card"><div class="fila"><div class="campo"><label>Buscar por nombre, DNI o mail</label><input id="q" value="${esc(q.get("q") || "")}"></div></div></div>
      <div class="tabla-cont" style="margin-top:12px"><table class="tabla"><thead><tr><th>Paciente</th><th>DNI</th><th>Plan</th><th>Contacto</th><th></th></tr></thead><tbody>
      ${l.map(p => `<tr><td><b>${esc(p.nombre)}</b><div class="sub-ctl">${esc(p.afiliado)}</div></td><td>${esc(p.dni)}</td><td>${esc(p.plan)}</td><td>${esc(p.email)}<div class="sub-ctl">${esc(p.telefono)}</div></td><td><button class="btn mini sec" data-f="${p.id}">Ficha</button></td></tr>`).join("")}</tbody></table></div><div id="ficha"></div>`;
    $("#q").onchange = e => { location.hash = "#/pacientes?q=" + encodeURIComponent(e.target.value); };
    $$("[data-f]").forEach(b => b.onclick = async () => {
      const f = await api(`/api/pacientes/${b.dataset.f}`);
      $("#ficha").innerHTML = `<div class="seccion">${ic("person")}${esc(f.paciente.nombre)}</div><div class="grid2"><div>${f.turnos.map(t => tarjetaTurno(t)).join("") || `<div class="vacio-lista">Sin turnos.</div>`}</div>
        <div>${f.ordenes.map(o => `<div class="orden"><div class="cab"><b>#${o.id} ${esc(o.archivo)}</b>${chip(o.estado)}</div><div class="motivo">${esc(o.motivo || "")}</div></div>`).join("") || `<div class="vacio-lista">Sin órdenes.</div>`}</div></div>`;
      $("#ficha").scrollIntoView({ behavior: "smooth" });
    });
  },
};
function modalRechazo(b) {
  b.onclick = () => modal(`<h3>Rechazar orden #${b.dataset.r}</h3><div class="campo"><label>Motivo (lo ve el paciente)</label><textarea id="m-mot">La orden no es válida: pedile una nueva a tu médico.</textarea></div>
    <div class="acc"><button class="btn sec" onclick="cerrarModal()">Volver</button><button class="btn" id="m-ok">Rechazar</button></div>`, () => {
    $("#m-ok").onclick = async () => { await post(`/api/ordenes/${b.dataset.r}/resolver`, { accion: "rechazar", motivo: $("#m-mot").value }); cerrarModal(); toast("Orden rechazada"); Recepcion.ordenes(); };
  });
}
async function nuevoTurnoRecepcion() {
  const pacientes = await api("/api/pacientes");
  modal(`<h3>Nuevo turno</h3><div class="fila"><div class="campo"><label>Paciente</label><select id="m-pac">${pacientes.map(p => `<option value="${p.id}">${esc(p.nombre)} · ${esc(p.dni)}</option>`).join("")}</select></div>
    <div class="campo"><label>Especialidad</label><select id="m-esp">${S.cat.especialidades.map(e => `<option>${e}</option>`).join("")}</select></div></div><div id="m-slots"></div><div class="error" id="e-modal"></div>`, () => {
    const cargar = async () => {
      const s = await api(`/api/disponibilidad?especialidad=${encodeURIComponent($("#m-esp").value)}&dias=7`);
      $("#m-slots").innerHTML = grillaSlots(s, async x => {
        try { const t = await post("/api/turnos", { slot_id: x.id, paciente_id: Number($("#m-pac").value) }); cerrarModal(); toast(`Turno ${t.codigo} reservado`); Recepcion.agenda(); }
        catch (e) { $("#e-modal").textContent = e.message; }
      });
    };
    $("#m-esp").onchange = cargar; cargar();
  });
}

// =====================================================================
// Médico
// =====================================================================
const Medico = {
  async agenda() {
    const turnos = await api(`/api/agenda?desde=${hoyIso()}&dias=14`);
    $("#vista").innerHTML = cabecera("Mis turnos", "Tus próximas dos semanas.") + (turnos.map(t => tarjetaTurno(t)).join("") || `<div class="vacio-lista">No tenés turnos en las próximas dos semanas.</div>`);
  },
  async cargar() {
    const [pacientes, cargados] = await Promise.all([api("/api/pacientes"), api("/api/medico/estudios")]);
    $("#vista").innerHTML = cabecera("Cargar resultados", "Al guardar, el paciente recibe un aviso y una explicación en lenguaje simple generada por el modelo local: el resultado no sale del centro médico.") +
      `<div class="card"><form id="f-res"><div class="fila"><div class="campo"><label>Paciente</label><select name="paciente_id">${pacientes.map(p => `<option value="${p.id}">${esc(p.nombre)}</option>`).join("")}</select></div>
        <div class="campo"><label>Estudio</label><input name="nombre" placeholder="Hemograma completo" required></div></div>
        <div class="campo"><label>Resultado</label><textarea name="resultado" placeholder="Hemoglobina 11,2 g/dL (VR 12 a 16)…"></textarea></div>
        <div class="campo"><label>Informe en PDF (opcional, se agrega su texto)</label><input type="file" name="archivo" accept=".pdf"></div>
        <button class="btn">${ic("check")}Guardar resultado</button><div class="error" id="e-res"></div></form></div>
      <div class="seccion">${ic("filecheck")}Cargados por vos</div><div class="tabla-cont"><table class="tabla"><thead><tr><th>Paciente</th><th>Estudio</th><th>Fecha</th><th>Explicación</th></tr></thead><tbody>
      ${cargados.map(e => `<tr><td>${esc(e.paciente)}</td><td>${esc(e.nombre)}</td><td>${fechaHora(e.fecha)}</td><td>${e.estado_explicacion === "lista" ? `<span class="chip loc">generada en el modelo local</span>` : `<span class="chip azul">${esc(e.estado_explicacion)}</span>`}</td></tr>`).join("")}</tbody></table></div>`;
    $("#f-res").onsubmit = async e => {
      e.preventDefault();
      try { await api("/api/estudios", { method: "POST", body: new FormData(e.target) }); toast("Resultado guardado"); Medico.cargar(); }
      catch (x) { $("#e-res").textContent = x.message; }
    };
    if (cargados.some(e => e.estado_explicacion !== "lista")) S.refresco = setInterval(() => location.hash === "#/cargar" && Medico.cargar(), 6000);
  },
  async bloquear() {
    $("#vista").innerHTML = cabecera("Bloquear agenda", "Si no podés atender una franja, bloqueala: los turnos de esa franja pasan a reprogramar y el agente le propone a cada paciente horarios nuevos.") +
      `<div class="card" style="max-width:620px"><form id="f-bl"><div class="fila"><div class="campo"><label>Día</label><input type="date" name="dia" value="${hoyIso()}" required></div>
        <div class="campo"><label>Desde</label><input type="time" name="desde" value="08:00" required></div><div class="campo"><label>Hasta</label><input type="time" name="hasta" value="13:00" required></div></div>
        <button class="btn">${ic("ban")}Bloquear franja</button><div class="ok-msg" id="ok-bl"></div><div class="error" id="e-bl"></div></form></div>`;
    $("#f-bl").onsubmit = e => {
      e.preventDefault();
      const f = Object.fromEntries(new FormData(e.target));
      confirmar("Bloquear franja", `El ${fecha(f.dia + "T12:00")} de ${f.desde} a ${f.hasta}. Los pacientes con turno van a recibir propuestas para reprogramar.`, async () => {
        const r = await post("/api/medico/bloquear", { desde: `${f.dia}T${f.desde}`, hasta: `${f.dia}T${f.hasta}` });
        $("#ok-bl").textContent = `Listo: ${r.horarios} horarios bloqueados, ${r.turnos} turnos a reprogramar.`;
      }, "Bloquear");
    };
  },
};

// =====================================================================
// Administración
// =====================================================================
const AJUSTES = {
  nvidia_activo: ["Usar NVIDIA para tareas administrativas", "Apagado: todo lo resuelve el modelo local."],
  auto_agendar: ["Auto-agendar órdenes válidas", "Apagado: el agente solo propone horarios."],
  aprobar_reprogramaciones: ["Aprobar mails de reprogramación", "Una persona revisa cada mail que redacta el agente antes de enviarlo."],
};
const Admin = {
  async agente() {
    const a = await api("/api/admin/agente");
    const res = p => a.resumen.filter(r => r.proveedor === p);
    const tot = p => res(p).reduce((s, r) => s + r.n, 0);
    $("#vista").innerHTML = cabecera("Agente y proveedores", "Qué hizo el agente, con qué modelo, si algo salió de la red y el estado del circuito hacia NVIDIA.") +
      `<div class="estado-prov"><div class="kpi"><div class="n">Modelo local</div><div class="v">${esc(a.modelos.local)}</div><div class="s">${tot("ollama")} llamadas en 24 h</div></div>
        <div class="kpi ${a.nvidia.tiene_clave ? "" : "mal"}"><div class="n">NVIDIA</div><div class="v" style="font-size:15px">${esc(a.modelos.nube.split("/").pop())}</div><div class="s">clave: ${esc(a.nvidia.origen_clave)}</div></div>
        <div class="kpi ${a.breaker.estado === "abierto" ? "mal" : ""}"><div class="n">Circuit breaker</div><div class="v">${esc(a.breaker.estado)}</div><div class="s">${a.breaker.fallas} fallas seguidas${a.breaker.hasta ? " · hasta " + hora(a.breaker.hasta) : ""}</div></div>
        <div class="kpi ${a.cola.error ? "mal" : ""}"><div class="n">Cola</div><div class="v">${a.cola.pendientes + a.cola.corriendo}</div><div class="s">${a.cola.error} con error</div></div></div>
      <div class="grid2"><div class="card"><h4>${ic("gear")}Ajustes</h4>${Object.entries(AJUSTES).map(([k, [n, d]]) => `<label class="ajuste"><span>${n}<small>${d}</small></span>
          <span class="tog" style="padding:0"><input type="checkbox" data-aj="${k}" ${a.ajustes[k] === "true" ? "checked" : ""}><span class="sw"></span></span></label>`).join("")}
        <div class="acciones" style="margin-top:12px"><button class="btn mini sec" id="b-rec">${ic("calendar")}Enviar recordatorios de las próximas 48 h</button><button class="btn mini sec" id="b-br">${ic("refresh")}Cerrar el breaker</button></div></div>
      <div class="card"><h4>${ic("trend")}Últimas 24 h por proveedor</h4><table class="tabla"><thead><tr><th>Proveedor</th><th>Estado</th><th>Llamadas</th><th>ms prom.</th><th>Tokens</th></tr></thead><tbody>
        ${a.resumen.map(r => `<tr><td>${r.proveedor === "ollama" ? `<span class="chip loc">local</span>` : `<span class="chip azul">NVIDIA</span>`}</td><td>${esc(r.estado)}</td><td>${r.n}</td><td>${r.ms}</td><td>${r.tokens}</td></tr>`).join("")}</tbody></table></div></div>
      <div class="seccion">${ic("steps")}Trabajos</div><div class="tabla-cont"><table class="tabla"><thead><tr><th>#</th><th>Tipo</th><th>Estado</th><th>Intentos</th><th>Resultado</th><th>Creado</th><th></th></tr></thead><tbody>
        ${a.trabajos.map(t => `<tr><td>${t.id}</td><td>${esc(t.tipo)} <span class="sub-ctl">#${t.recurso}</span></td><td>${chip(t.estado)}</td><td>${t.intentos}</td>
          <td>${esc(t.resultado || t.error || "")}<div class="sub-ctl"><code>${esc(t.correlacion)}</code></div></td><td>${fechaHora(t.creado)}</td><td>${t.estado === "error" ? `<button class="btn mini sec" data-rt="${t.id}">Reintentar</button>` : ""}</td></tr>`).join("")}</tbody></table></div>
      <div class="seccion">${ic("globe")}Llamadas a modelos</div><div class="tabla-cont"><table class="tabla"><thead><tr><th>Hora</th><th>Tarea</th><th>Proveedor</th><th>¿Salió de la red?</th><th>Estado</th><th>ms</th><th>Tokens</th><th>Detalle</th></tr></thead><tbody>
        ${a.llamadas.map(l => `<tr><td>${fechaHora(l.fecha)}</td><td>${esc(l.tarea)}</td><td>${l.proveedor === "ollama" ? `<span class="chip loc">local</span>` : `<span class="chip azul">NVIDIA</span>`}</td>
          <td>${l.salio ? `<span class="chip warn">sí, seudonimizado</span>` : "no"}</td><td>${esc(l.estado)}</td><td>${l.ms}</td><td>${l.tokens}</td><td class="sub-ctl">${esc(l.detalle || "")}</td></tr>`).join("")}</tbody></table></div>`;
    $$("[data-aj]").forEach(c => c.onchange = async () => { await post("/api/admin/ajustes", { clave: c.dataset.aj, valor: c.checked }); toast("Ajuste guardado"); });
    $("#b-rec").onclick = async () => { const r = await post("/api/admin/recordatorios"); toast(`${r.encolados} recordatorios encolados (${r.turnos} turnos en las próximas 48 h)`); Admin.agente(); };
    $("#b-br").onclick = async () => { await post("/api/admin/breaker/reiniciar"); toast("Breaker cerrado"); Admin.agente(); };
    $$("[data-rt]").forEach(b => b.onclick = async () => { await post(`/api/admin/trabajos/${b.dataset.rt}/reintentar`); Admin.agente(); });
    S.refresco = setInterval(() => location.hash.startsWith("#/agente") && !$(".modal:not([hidden])") && Admin.agente(), 8000);
  },
  async guardrails() {
    const l = await api("/api/admin/guardrails");
    const TIPO = { injection: "Prompt injection", dlp_bloqueo: "DLP: no salió", identidad: "Identidad", fallback: "Fallback al local", breaker: "Circuit breaker", autorizacion_denegada: "Autorización" };
    $("#vista").innerHTML = cabecera("Guardrails", "Cada vez que una defensa actuó: instrucciones escondidas en documentos, datos que el DLP no dejó salir, órdenes de otra persona, caídas del proveedor.") +
      `<div class="tabla-cont"><table class="tabla"><thead><tr><th>Fecha</th><th>Tipo</th><th>Severidad</th><th>Detalle</th><th>Correlación</th></tr></thead><tbody>
      ${l.map(g => `<tr><td>${fechaHora(g.fecha)}</td><td><b>${esc(TIPO[g.tipo] || g.tipo)}</b></td><td><span class="chip ${g.severidad === "alta" ? "mal" : g.severidad === "media" ? "warn" : ""}">${esc(g.severidad)}</span></td><td>${esc(g.detalle)}</td><td><code>${esc(g.correlacion || "")}</code></td></tr>`).join("")}</tbody></table></div>`;
  },
  async auditoria() {
    const q = new URLSearchParams(location.hash.split("?")[1] || "");
    const l = await api(`/api/admin/auditoria?q=${encodeURIComponent(q.get("q") || "")}&resultado=${q.get("resultado") || ""}`);
    $("#vista").innerHTML = cabecera("Auditoría", "Quién hizo qué. Cuando actuó el agente, en nombre de quién (identidad efectiva).") +
      `<div class="card"><div class="fila"><div class="campo"><label>Buscar</label><input id="q" value="${esc(q.get("q") || "")}" placeholder="reservar, agente, Lucía…"></div>
        <div class="campo"><label>Resultado</label><select id="r"><option value="">Todos</option>${["ok", "denegado", "error"].map(r => `<option ${r === q.get("resultado") ? "selected" : ""}>${r}</option>`).join("")}</select></div></div></div>
      <div class="tabla-cont" style="margin-top:12px"><table class="tabla"><thead><tr><th>Fecha</th><th>Actor</th><th>En nombre de</th><th>Acción</th><th>Recurso</th><th>Resultado</th><th>Detalle</th></tr></thead><tbody>
      ${l.map(a => `<tr class="${a.resultado === "denegado" ? "denegado" : ""}"><td>${fechaHora(a.fecha)}</td><td>${esc(a.actor)}<div class="sub-ctl">${esc(a.rol)}</div></td><td>${esc(a.en_nombre_de || "")}</td><td><code>${esc(a.accion)}</code></td><td>${esc(a.recurso || "")}</td><td>${esc(a.resultado)}</td><td class="sub-ctl">${esc(a.detalle || "")}</td></tr>`).join("")}</tbody></table></div>`;
    const ir = () => { location.hash = `#/auditoria?q=${encodeURIComponent($("#q").value)}&resultado=${$("#r").value}`; };
    $("#q").onchange = ir; $("#r").onchange = ir;
  },
  async outbox() {
    const l = await api("/api/mensajes");
    $("#vista").innerHTML = cabecera("Correo saliente", `El outbox: cada mail se guarda junto con el cambio que lo origina y un proceso aparte lo manda por SMTP, con reintentos. La bandeja de prueba está en <a href="http://localhost:8026" target="_blank">Mailpit (localhost:8026)</a>.`) +
      `<div class="tabla-cont"><table class="tabla"><thead><tr><th>Para</th><th>Asunto</th><th>Clave de idempotencia</th><th>Estado</th><th>Intentos</th><th>Enviado</th></tr></thead><tbody>
      ${l.map(m => `<tr><td>${esc(m.para)}</td><td>${esc(m.asunto)}${m.ia ? ` <span class="chip warn">IA</span>` : ""}</td><td><code>${esc(m.clave)}</code></td><td>${chip(m.estado)}${m.error ? `<div class="sub-ctl">${esc(m.error)}</div>` : ""}</td><td>${m.intentos}</td><td>${fechaHora(m.enviado)}</td></tr>`).join("")}</tbody></table></div>`;
  },
};

const VISTAS = { paciente: Paciente, recepcion: Recepcion, medico: Medico, admin: Admin };
arrancar();
