// Vidriera — interfaz web. Tres secciones: la tienda (compradores), el vendedor y la operación del agente. Todo sale de la API.
const $ = s => document.querySelector(s);
const $$ = s => [...document.querySelectorAll(s)];
const ic = n => `<svg class="ic"><use href="/static/iconos.svg#i-${n}"/></svg>`;
const esc = s => String(s ?? "").replace(/[&<>"]/g, c => ({ "&": "&amp;", "<": "&lt;", ">": "&gt;", '"': "&quot;" }[c]));
const AR = "es-AR";
const pesos = n => "$ " + Number(n).toLocaleString(AR, { maximumFractionDigits: 0 });
const hora = s => s ? new Date(s).toLocaleTimeString(AR, { hour: "2-digit", minute: "2-digit", second: "2-digit", hour12: false }) : "";
const fechaHora = s => s ? new Date(s).toLocaleString(AR, { day: "2-digit", month: "2-digit", hour: "2-digit", minute: "2-digit", hour12: false }) : "";
const hace = s => { const d = (Date.now() - new Date(s)) / 1000; return d < 60 ? "hace instantes" : d < 3600 ? `hace ${Math.round(d / 60)} min` : `hace ${Math.round(d / 3600)} h`; };
const pct = (x, d = 0) => x == null ? "—" : `${Number(x).toLocaleString(AR, { maximumFractionDigits: d })} %`;
const frac = (x, d = 0) => x == null ? "—" : pct(x * 100, d);
const seg = x => x == null ? "—" : `${Number(x).toLocaleString(AR, { maximumFractionDigits: 1 })} s`;
const ms = x => x == null ? "—" : x < 1000 ? `${x} ms` : `${(x / 1000).toLocaleString(AR, { maximumFractionDigits: 1 })} s`;
const usd = x => x == null ? "—" : x === 0 ? "USD 0" : "USD " + Number(x).toLocaleString(AR, { maximumSignificantDigits: 2 });
const usdMil = x => x == null ? "—" : x === 0 ? "USD 0" : "USD " + Number(x * 1000).toLocaleString(AR, { maximumFractionDigits: 2, minimumFractionDigits: 2 });
const num = (x, d = 0) => x == null ? "—" : Number(x).toLocaleString(AR, { maximumFractionDigits: d });

async function api(url, opciones = {}) {
  const o = { headers: {}, ...opciones };
  if (o.body) { o.headers["content-type"] = "application/json"; o.body = JSON.stringify(o.body); }
  const r = await fetch(url, o);
  const t = await r.text();
  const d = t ? JSON.parse(t) : null;
  if (!r.ok) throw new Error(d?.detail || r.statusText);
  return d;
}
const post = (url, body = {}) => api(url, { method: "POST", body });
function toast(t) { const d = document.createElement("div"); d.className = "toast"; d.textContent = t; document.body.appendChild(d); setTimeout(() => d.remove(), 4200); }
function modal(html, enganchar) { $("#modal-caja").innerHTML = html; $("#modal").hidden = false; enganchar?.(); }
const cerrarModal = () => { $("#modal").hidden = true; };
$("#modal").onclick = e => { if (e.target.id === "modal") cerrarModal(); };
document.addEventListener("keydown", e => { if (e.key === "Escape") cerrarModal(); });

const S = { cfg: {}, refresco: null, mias: new Set(JSON.parse(localStorage.getItem("mias") || "[]")) };
const ICONO_CAT = { audio: "audio", cocina: "cocina", oficina: "oficina", computacion: "computacion", hogar: "hogar", accesorios: "accesorios", tecnologia: "tecnologia" };
const DECISION = { respondida: ["ok", "respondida"], derivada: ["warn", "derivada"], bloqueada: ["mal", "bloqueada"], error: ["mal", "error"] };
const chipDecision = d => { const [c, t] = DECISION[d] ?? ["", d]; return `<span class="chip ${c}">${esc(t)}</span>`; };
const chipJuez = (ok, estado) => ok === true ? `<span class="chip ok" title="El juez online la marcó como correcta">${ic("check")}juez</span>`
  : ok === false ? `<span class="chip mal" title="El juez online la marcó como incorrecta">${ic("x")}juez</span>`
  : estado === "pendiente" ? `<span class="chip" title="Esperando al juez">${ic("clock")}juez</span>` : "";
const chipModelo = (m, fb) => m ? `<span class="chip ${fb ? "warn" : m.startsWith("nvidia/") ? "azul" : "loc"}" title="${fb ? "Respondió el modelo de fallback" : ""}">${fb ? ic("route") : ""}${esc(m.replace("nvidia/", ""))}</span>` : "";

// ---------- navegación ----------
window.onhashchange = () => pintar();
async function arrancar() {
  try { S.cfg = await api("/api/config"); } catch { }
  pintar();
  setInterval(contarDerivadas, 6000); contarDerivadas();
}
async function contarDerivadas() {
  try {
    const d = await api("/api/vendedor/preguntas?filtro=derivadas");
    const n = d.conteo.derivada || 0;
    $("#n-derivadas").hidden = !n; $("#n-derivadas").textContent = n;
  } catch { }
}
function pintar() {
  clearInterval(S.refresco);
  cerrarModal();
  const partes = (location.hash.slice(2) || "tienda").split("/");
  $$("#secciones a").forEach(a => a.classList.toggle("on", a.dataset.s === partes[0]));
  const f = { tienda: () => partes[1] ? vistaProducto(partes[1]) : vistaTienda(), vendedor: vistaVendedor, operacion: () => vistaOperacion(partes[1] || "tablero", partes[2]) }[partes[0]] ?? vistaTienda;
  Promise.resolve(f()).catch(e => { $("#raiz").innerHTML = `<div class="pagina"><div class="aviso">${ic("alert")}${esc(e.message)}</div></div>`; });
}
function refrescar(f, cada) { clearInterval(S.refresco); S.refresco = setInterval(() => f().catch(() => { }), cada); }

// =====================================================================
// TIENDA
// =====================================================================
async function vistaTienda() {
  const ps = await api("/api/tienda/productos");
  $("#raiz").innerHTML = `<div class="pagina"><h1>Tecnología y hogar</h1>
    <p class="bajada">Entrá a una publicación y hacé una pregunta: la responde el asistente de la tienda en unos segundos, o se la deja al vendedor si no tiene el dato.</p>
    <div class="grilla">${ps.map(p => `<a class="prod" href="#/tienda/${p.id}">
      <div class="foto">${ic(ICONO_CAT[p.categoria] || "store")}</div>
      <div class="datos"><div class="t">${esc(p.titulo)}</div>
        <div class="precio">${pesos(p.precio)}</div>
        <div class="cuotas">6 cuotas sin interés de ${pesos(p.cuota)}</div>
        ${p.stock === 0 ? `<div class="sinstock">Sin stock</div>` : p.envio_gratis ? `<div class="gratis">Envío gratis</div>` : ""}
        <div class="pie">${ic("ask")} ${p.preguntas} ${p.preguntas === 1 ? "pregunta respondida" : "preguntas respondidas"}</div></div></a>`).join("")}</div></div>`;
}

const SUGERIDAS = ["¿Llega a Córdoba (5000) antes del viernes?", "¿Cuántas cuotas sin interés tienen?", "¿Viene con funda?", "¿Puedo devolverlo si no me gusta?"];

async function vistaProducto(id) {
  const p = await api(`/api/tienda/productos/${id}`);
  const variantes = Object.entries(p.variantes || {});
  $("#raiz").innerHTML = `<div class="pagina">
    <p class="bajada"><a class="ext" href="#/tienda">← Tecnología y hogar</a> · ${esc(p.marca)} · ${esc(p.id)}</p>
    <div class="publicacion">
      <div>
        <div class="foto">${ic(ICONO_CAT[p.categoria] || "store")}</div>
        <div class="ficha"><h2>Características</h2><p class="bajada" style="margin-bottom:10px">${esc(p.descripcion)}</p>
          <table>${Object.entries(p.ficha).map(([k, v]) => `<tr><td>${esc(k)}</td><td>${esc(v)}</td></tr>`).join("")}
          <tr><td>Garantía</td><td>${p.garantia_meses} meses</td></tr><tr><td>Peso</td><td>${num(p.peso_kg, 2)} kg</td></tr></table></div>
        <div class="qa"><h2>Preguntas y respuestas</h2>
          <form class="preguntar" id="form-preg">
            <input id="quien" placeholder="Tu nombre" value="${esc(localStorage.getItem("quien") || "")}" maxlength="40">
            <input id="texto" placeholder="Escribí tu pregunta…" maxlength="400" required>
            <button class="btn" type="submit">${ic("ask")}Preguntar</button>
          </form>
          <div class="sugeridas">${SUGERIDAS.map(s => `<button type="button">${esc(s)}</button>`).join("")}</div>
          <div id="preguntas"></div>
        </div>
      </div>
      <div class="compra">
        <span class="chip azul">${p.stock > 0 ? `Nuevo · ${p.stock} disponibles` : "Sin stock"}</span>
        <h1>${esc(p.titulo)}</h1>
        <div class="precio">${pesos(p.precio)}</div>
        <div class="cuotas">en 6 cuotas sin interés de ${pesos(p.cuota)} · 10 % off por transferencia</div>
        ${variantes.length ? `<div class="variantes">${variantes.map(([c, n]) => `<span class="${n ? "" : "agotada"}" title="${n} en stock">${esc(c)}</span>`).join("")}</div>` : ""}
        <div class="lineas">
          <div>${ic("truck")}${p.envio_gratis ? "<b>Envío gratis</b> a todo el país" : "Envío a todo el país · calculalo con tu código postal"}</div>
          <div>${ic("store")}Retiro sin cargo en el local de Palermo</div>
          <div>${ic("shield")}Garantía de ${p.garantia_meses} meses · 30 días para devolverlo</div>
        </div>
        <button class="btn grande" ${p.stock ? "" : "disabled"}>${ic("cart")}Comprar</button>
        <p class="ayuda">Es una tienda de demostración: el botón no compra nada.</p>
      </div>
    </div></div>`;
  $$(".sugeridas button").forEach(b => b.onclick = () => { $("#texto").value = b.textContent; $("#texto").focus(); });
  $("#form-preg").onsubmit = async e => {
    e.preventDefault();
    const quien = $("#quien").value.trim(); localStorage.setItem("quien", quien);
    try {
      const r = await post(`/api/tienda/productos/${id}/preguntas`, { comprador: quien, texto: $("#texto").value });
      S.mias.add(r.id); localStorage.setItem("mias", JSON.stringify([...S.mias].slice(-50)));
      $("#texto").value = "";
      await pintarPreguntas(id, r.id);
    } catch (err) { toast(err.message); }
  };
  pintarPreguntas(id, null, p.preguntas);
  refrescar(() => pintarPreguntas(id), 1500);
}

async function pintarPreguntas(id, nueva, lista) {
  const preguntas = lista ?? (await api(`/api/tienda/productos/${id}`)).preguntas;
  const caja = $("#preguntas"); if (!caja) return;
  caja.innerHTML = preguntas.length ? preguntas.map(q => {
    const mia = S.mias.has(q.id);
    let a;
    if (q.estado === "esperando") a = `<div class="a espera"><span class="pensando"><i></i><i></i><i></i></span>El asistente está buscando la respuesta…</div>`;
    else if (q.estado === "derivada") a = `<div class="a espera">${mia ? "Le pasamos tu pregunta al vendedor: te va a responder en este mismo lugar." : "El vendedor va a responder pronto."}</div>`;
    else a = `<div class="a">${esc(q.respuesta)}<small>${q.respondida_por === "vendedor" ? "Respondió el vendedor" : "Respondió el asistente de la tienda"} · ${hace(q.respondida)} · ${q.codigo}</small></div>`;
    return `<div class="preg ${q.id === nueva ? "nueva" : ""}"><div class="q">${esc(q.texto)}<small>${esc(q.comprador)}${mia ? " (vos)" : ""} · ${hace(q.creada)}</small></div>${a}</div>`;
  }).join("") : `<p class="bajada">Todavía nadie preguntó. ¡Sé la primera persona!</p>`;
}

// =====================================================================
// VENDEDOR
// =====================================================================
const FILTROS = [["todas", "Todas"], ["derivadas", "Para responder"], ["asistente", "Respondidas por el asistente"], ["pendientes", "En cola"]];
async function vistaVendedor() {
  S.filtro ??= "todas";
  $("#raiz").innerHTML = `<div class="pagina"><h1>Preguntas de los compradores</h1>
    <p class="bajada">El asistente publica sus respuestas solo. Lo que hagas con cada una (aceptarla, editarla o borrarla) se mide como feedback de la versión que la escribió. Las que no pudo responder quedan para vos.</p>
    <div class="filtros" id="filtros"></div><div id="lista"></div></div>`;
  const cargar = async () => {
    if (document.activeElement?.tagName === "TEXTAREA") return;  // no pisar lo que se está escribiendo
    const d = await api(`/api/vendedor/preguntas?filtro=${S.filtro}`);
    const c = d.conteo;
    const n = { todas: Object.entries(c).filter(([k]) => k !== "borrada").reduce((a, [, v]) => a + v, 0), derivadas: c.derivada || 0, asistente: null, pendientes: (c.pendiente || 0) + (c.procesando || 0) };
    $("#filtros").innerHTML = FILTROS.map(([k, t]) => `<button data-f="${k}" class="${S.filtro === k ? "on" : ""}">${t}${n[k] != null ? `<span class="n">${n[k]}</span>` : ""}</button>`).join("");
    $$("#filtros button").forEach(b => b.onclick = () => { S.filtro = b.dataset.f; cargar(); });
    $("#lista").innerHTML = d.preguntas.length ? d.preguntas.map(itemVendedor).join("") : `<div class="vacio-lista">No hay preguntas en esta bandeja.</div>`;
    engancharItems();
  };
  await cargar();
  refrescar(cargar, 4000);
}

function itemVendedor(p) {
  const a = p.agente;
  const meta = a ? `<div class="meta"><span class="chip ${p.version?.startsWith("1") ? "" : "grad"} version-chip">vidriera@${esc(p.version)}</span>${chipModelo(a.modelo, a.fallback)}
    <span class="chip">${ic("clock")}${ms(a.ms)}</span><span class="chip">${a.pasos} pasos</span><span class="chip">${usd(a.costo_usd)}</span>${chipJuez(a.juez, a.juez_estado)}
    ${p.feedback ? `<span class="chip ${p.feedback === "aceptada" ? "ok" : "mal"}">${esc(p.feedback)} por vos</span>` : ""}
    <button class="btn sec mini" data-tray="${p.ejecucion_id}">${ic("steps")}Trayectoria</button></div>` : "";
  let cuerpo = "";
  if (p.estado === "derivada") cuerpo = `<div class="motivo"><b>El asistente la derivó:</b> ${esc(p.motivo_derivacion)}</div>
    <textarea data-texto="${p.id}" placeholder="Tu respuesta al comprador…"></textarea><div class="acc"><button class="btn mini" data-acc="responder" data-id="${p.id}">${ic("check")}Responder</button>
    <button class="btn sec mini" data-acc="borrar" data-id="${p.id}">${ic("trash")}Descartar</button></div>`;
  else if (p.estado === "respondida" || p.estado === "borrada") cuerpo = `<div class="resp">${esc(p.respuesta)}</div>` +
    (p.respondida_por === "asistente" && p.estado === "respondida" && !p.feedback ? `<div class="acc"><button class="btn mini" data-acc="aceptar" data-id="${p.id}">${ic("check")}Está bien</button>
      <button class="btn sec mini" data-editar="${p.id}">${ic("pen")}Editar</button><button class="btn sec mini" data-acc="borrar" data-id="${p.id}">${ic("trash")}Borrar</button></div>` : "");
  else cuerpo = `<div class="resp"><span class="pensando"><i></i><i></i><i></i></span> ${p.estado === "procesando" ? "El asistente la está respondiendo…" : "En la cola."}</div>`;
  return `<div class="item ${p.estado}" id="item-${p.id}"><div class="cab"><b>${p.codigo}</b><span>${esc(p.producto)}</span><span>· ${esc(p.comprador)}${p.origen === "trafico" ? " (tráfico)" : ""}</span>
    <span class="der">${hace(p.creada)}${p.respondida_por === "vendedor" ? " · respondió el vendedor" : ""}${p.estado === "borrada" ? " · borrada" : ""}</span></div>
    <div class="q">${esc(p.texto)}</div>${cuerpo}${meta}</div>`;
}

function engancharItems() {
  $$("[data-tray]").forEach(b => b.onclick = () => abrirEjecucion(b.dataset.tray));
  $$("[data-acc]").forEach(b => b.onclick = async () => {
    const id = b.dataset.id, acc = b.dataset.acc;
    const texto = $(`[data-texto="${id}"]`)?.value;
    try { await post(`/api/vendedor/preguntas/${id}/${acc}`, { texto }); toast({ aceptar: "Marcada como correcta", borrar: "Borrada", responder: "Respuesta publicada", editar: "Respuesta editada" }[acc]); vistaVendedor(); }
    catch (e) { toast(e.message); }
  });
  $$("[data-editar]").forEach(b => b.onclick = () => {
    const id = b.dataset.editar, item = $(`#item-${id}`), resp = item.querySelector(".resp");
    resp.outerHTML = `<textarea data-texto="${id}">${esc(resp.textContent)}</textarea>`;
    item.querySelector(".acc").innerHTML = `<button class="btn mini" data-acc="editar" data-id="${id}">${ic("check")}Guardar</button><button class="btn sec mini" onclick="vistaVendedor()">Cancelar</button>`;
    item.querySelector("textarea").focus();
    engancharItems();
  });
}

// ---------- trayectoria de una ejecución ----------
const ICONO_PASO = { chat: "bot", tool: "gear", guardrail: "shield" };
async function abrirEjecucion(id) {
  const e = await api(`/api/ejecuciones/${id}`);
  const total = Math.max(1, e.ms);
  let t = 0;
  const pasos = e.pasos.map(p => {
    const ini = t; t += p.ms || 0;
    const mal = (p.resultado || "").startsWith("bloqueada") || p.error;
    let det = "";
    if (p.tipo === "chat") det = `${esc(p.proveedor)} · in ${num(p.tokens_entrada)}${p.tokens_cache ? ` (caché ${num(p.tokens_cache)})` : ""} · out ${num(p.tokens_salida)} · finish_reason <code>${esc(p.finish_reason)}</code> · ${usd(p.costo_usd)}${p.fallback ? " · <b>fallback</b>" : ""}${p.dlp ? ` · DLP: ${p.dlp} dato(s) redactado(s)` : ""}<br>${esc(p.resultado)}`;
    else if (p.tipo === "tool") {
      const corr = (p.correcciones || []).length > 0;
      det = `<div class="args">propuestos ${esc(JSON.stringify(p.propuestos))}</div><div class="args ${corr ? "corregido" : "efectivo"}">efectivos&nbsp; ${esc(JSON.stringify(p.efectivos))}${corr ? ` · ${esc(p.correcciones.join("; "))}` : ""}</div><div class="det">→ ${esc(p.resultado)}</div>`;
    } else det = `${esc(p.version)} · ${esc(p.resultado)}`;
    return `<div class="paso"><div class="ico ${p.tipo} ${mal ? "mal" : ""}">${ic(ICONO_PASO[p.tipo] || "steps")}</div>
      <div><b>${p.tipo === "chat" ? "chat" : p.tipo === "tool" ? "execute_tool" : "guardrail"}</b> ${esc(p.nombre)}<div class="det">${det}</div>
        ${p.ms ? `<div class="cascada"><i style="left:${ini / total * 100}%;width:${Math.max(0.6, p.ms / total * 100)}%"></i></div>` : ""}</div>
      <div class="ms">${p.ms ? ms(p.ms) : ""}</div></div>`;
  }).join("");
  const j = e.juez?.chequeo ? e.juez.juez : e.juez;
  const chequeo = e.juez?.chequeo;
  const juez = j && !j.error ? `<div class="juez ${j.correcta ? "" : "mal"}"><b>Juez (${esc(j.modelo?.replace("nvidia/", ""))}, ${esc(j.prompt)}):</b> ${j.correcta ? "correcta" : "incorrecta"} ·
      contesta lo preguntado ${j.contesta_lo_preguntado ? "✓" : "✗"} · fiel a los datos ${j.fiel_a_los_datos ? "✓" : "✗"} · rúbrica ${j.cumple_rubrica ? "✓" : "✗"}<br>${esc(j.motivo)}</div>`
    : e.juez_estado === "pendiente" ? `<div class="juez">El juez todavía no la evaluó.</div>` : "";
  const niveles = chequeo ? `<div class="card"><h4>${ic("filecheck")}Chequeo del caso <span class="tipo">${esc(e.caso_id)}</span><span class="der">${chequeo.ok ? "pasa" : "no pasa"}</span></h4>
      ${Object.entries(chequeo.niveles).map(([n, v]) => `<div class="det">${v == null ? `<span class="chip">n/a</span>` : v.ok ? `<span class="chip ok">ok</span>` : `<span class="chip mal">falla</span>`} <b>${n}</b> ${v && !v.ok ? esc(v.fallas.join(" · ")) : ""}</div>`).join("")}</div>` : "";
  modal(`<div class="cab-modal"><span class="icb">${ic("steps")}</span><h3>Trayectoria ${e.pregunta ? e.pregunta.codigo : e.caso_id ? `${e.caso_id} #${e.repeticion}` : ""}</h3><button class="cerrar" onclick="cerrarModal()">×</button></div>
    <div class="meta" style="display:flex;gap:6px;flex-wrap:wrap"><span class="chip grad">vidriera@${esc(e.version)}</span><span class="chip">${{ produccion: "producción", sombra: "sombra", evaluacion: "evaluación" }[e.rol] ?? esc(e.rol)}</span>${chipDecision(e.decision)}${chipModelo(e.modelo, e.fallback)}
      ${e.trace_id ? `<a class="ext" href="${e.traza_url}" target="_blank">${ic("link")}Abrir la traza en Grafana</a>` : ""}</div>
    <p style="margin:12px 0 4px"><b>Pregunta:</b> ${esc(e.texto)} <span class="mono">(${esc(e.producto_id)})</span></p>
    ${e.respuesta ? `<p style="margin:4px 0"><b>Respuesta:</b> ${esc(e.respuesta)}</p>` : ""}
    ${e.motivo ? `<div class="aviso">${ic("alert")}<div>${esc(e.motivo)}</div></div>` : ""}
    ${e.fallback ? `<div class="aviso info">${ic("route")}<div>Respondió el modelo de fallback. Motivo: ${esc(e.motivo_fallback)}</div></div>` : ""}
    <div class="resumen-ej"><div><span>Duración</span><b>${ms(e.ms)}</b></div><div><span>Costo</span><b>${usd(e.costo_usd)}</b></div>
      <div><span>Tokens</span><b>${num(e.tokens_entrada)} / ${num(e.tokens_salida)}</b></div><div><span>Pasos</span><b>${e.llamadas_modelo} chat · ${e.llamadas_tools} tools</b></div></div>
    ${juez}${niveles}
    <div class="rotulo">Pasos</div>${pasos}
    <p class="ayuda">trace_id <span class="mono">${esc(e.trace_id)}</span>. Los argumentos <b>efectivos</b> son los que se ejecutaron después de que el código validó lo que propuso el modelo.</p>
    ${e.rol !== "evaluacion" ? `<div class="rotulo">Convertir en caso de evaluación</div>
      <div class="controles"><div class="campo"><label>Lo correcto era</label><select id="caso-dec"><option value="responder">responder</option><option value="derivar">derivar al vendedor</option></select></div>
      <div class="campo" style="flex:1"><label>Rúbrica para el juez</label><input id="caso-rub" style="width:100%" placeholder="Qué tiene que decir una buena respuesta"></div>
      <button class="btn sec" id="caso-crear">${ic("flask")}Agregar al dataset</button></div>
      <p class="ayuda">Publica una versión nueva del dataset con este caso de regresión. La anterior no cambia.</p>` : ""}`, () => {
    const b = $("#caso-crear");
    if (b) b.onclick = async () => {
      try { const r = await post(`/api/ejecuciones/${e.id}/caso`, { decision: $("#caso-dec").value, rubrica: $("#caso-rub").value }); toast(`Caso ${r.caso} agregado: ${r.dataset}`); cerrarModal(); }
      catch (err) { toast(err.message); }
    };
  });
}

// =====================================================================
// OPERACIÓN
// =====================================================================
const MENU_OP = [["tablero", "Tablero", "trend"], ["versiones", "Versiones y despliegue", "rocket"], ["evaluacion", "Evaluación", "flask"], ["proveedores", "Modelos y proveedores", "bot"], ["auditoria", "Auditoría", "eye"]];
async function vistaOperacion(sub, id) {
  $("#raiz").innerHTML = `<div class="layout"><nav class="menu"><div class="rotulo">Operación del agente</div>
    ${MENU_OP.map(([k, t, i]) => `<a href="#/operacion/${k}" class="${k === sub ? "on" : ""}">${ic(i)}${t}</a>`).join("")}
    <div class="rotulo" style="margin-top:22px">Grafana</div>
    <a href="${S.cfg.tablero_grafana || "#"}" target="_blank">${ic("graph")}Tablero del agente</a>
    <a href="${S.cfg.grafana || "#"}/explore" target="_blank">${ic("search")}Explorar trazas y logs</a></nav><main id="vista"></main></div>`;
  await ({ tablero: opTablero, versiones: opVersiones, evaluacion: () => id ? opCorrida(id) : opEvaluacion(), proveedores: opProveedores, auditoria: opAuditoria }[sub] ?? opTablero)();
}

// ---------- tablero ----------
const COLOR_V = ["#1B4BB9", "#85067B", "#3DB0E4", "#510371"];
async function opTablero() {
  S.minutos ??= 60;
  $("#vista").innerHTML = `<h1>Tablero</h1><p class="bajada">Métricas de producción por versión del agente. Las correctas las marca el juez online (todas durante un canary o una sombra, una muestra del 25 % el resto del tiempo).</p>
    <div class="fila2" style="margin-bottom:14px">
      <div class="card"><h4>${ic("users")}Tráfico de compradores<span class="der" id="tr-enviadas"></span></h4>
        <div class="controles"><label class="tog" style="gap:10px"><input type="checkbox" id="tr-activo"><span class="sw"></span><span>Generar preguntas</span></label>
        <div class="campo"><label>Una cada</label><select id="tr-int">${[3, 4, 6, 8, 12, 20].map(s => `<option value="${s}">${s} s</option>`).join("")}</select></div></div>
        <p class="ayuda">Manda preguntas reales del banco (plazos, compatibilidad, datos que no están en la ficha, pedidos de contacto y algún intento de manipulación) a publicaciones al azar.</p></div>
      <div class="card"><h4>${ic("rocket")}Despliegue<span class="der"><a class="ext" href="#/operacion/versiones">Versiones →</a></span></h4><div id="dep"></div></div>
    </div>
    <div class="controles" style="margin-bottom:10px"><div class="filtros" id="ventana" style="margin:0">${[[15, "15 min"], [60, "1 h"], [240, "4 h"], [1440, "24 h"]].map(([m, t]) => `<button data-m="${m}" class="${S.minutos == m ? "on" : ""}">${t}</button>`).join("")}</div></div>
    <div id="tablero"></div>`;
  $$("#ventana button").forEach(b => b.onclick = () => { S.minutos = +b.dataset.m; $$("#ventana button").forEach(x => x.classList.toggle("on", x === b)); cargar(); });
  const guardarTr = async () => { await post("/api/operacion/trafico", { activo: $("#tr-activo").checked, intervalo_s: +$("#tr-int").value }); toast($("#tr-activo").checked ? "Tráfico de compradores encendido" : "Tráfico apagado"); };
  $("#tr-activo").onchange = guardarTr; $("#tr-int").onchange = guardarTr;
  let primera = true;
  const cargar = async () => {
    const d = await api(`/api/operacion/tablero?minutos=${S.minutos}`);
    if (primera) { $("#tr-activo").checked = d.trafico.activo; $("#tr-int").value = d.trafico.intervalo_s; primera = false; }
    $("#tr-enviadas").textContent = `${d.trafico.enviadas} enviadas desde que arrancó · cola: ${d.cola}`;
    $("#dep").innerHTML = resumenDespliegue(d.despliegue);
    const versiones = d.por_version.map(v => v.version);
    const color = v => COLOR_V[versiones.indexOf(v) % COLOR_V.length];
    const max = Math.max(1, ...d.serie.map(s => s.n));
    const totales = d.por_version.reduce((a, v) => ({ n: a.n + v.preguntas, c: a.c + (v.costo_usd || 0) }), { n: 0, c: 0 });
    const est = d.por_version.find(v => v.rol === "estable") || d.por_version[0];
    $("#tablero").innerHTML = `
      <div class="kpis k6">
        <div class="kpi"><div class="n">Preguntas</div><div class="v">${num(totales.n)}</div><div class="s">${d.derivadas_sin_responder} esperan al vendedor</div></div>
        <div class="kpi"><div class="n">Resueltas por el asistente</div><div class="v">${pct(est?.pct_respondidas)}</div><div class="s">estable · el resto se deriva</div></div>
        <div class="kpi ${est?.pct_correctas != null && est.pct_correctas < 75 ? "mal" : "bien"}"><div class="n">Correctas (juez)</div><div class="v">${pct(est?.pct_correctas)}</div><div class="s">${est?.juzgadas ?? 0} juzgadas · ${d.juez_pendientes} en cola</div></div>
        <div class="kpi"><div class="n">p95 por pregunta</div><div class="v">${seg(est?.p95_s)}</div><div class="s">p50 ${seg(est?.p50_s)}</div></div>
        <div class="kpi"><div class="n">Costo por 1.000 correctas</div><div class="v" style="font-size:21px">${usdMil(est?.costo_por_correcta)}</div><div class="s">por 1.000 preguntas: ${usdMil(est?.costo_por_pregunta)}</div></div>
        <div class="kpi ${est?.pct_corregidas > 20 ? "mal" : ""}"><div class="n">Corregidas por el vendedor</div><div class="v">${pct(est?.pct_corregidas)}</div><div class="s">${est?.editadas ?? 0} editadas · ${est?.borradas ?? 0} borradas</div></div>
      </div>
      <div class="card"><h4>${ic("trend")}Preguntas por minuto y versión</h4>
        <div class="serie">${d.serie.map(s => `<div title="${hora(s.t)} · ${s.n}">${Object.entries(s.por_version).map(([v, n]) => `<i style="height:${n / max * 64}px;background:${color(v)}"></i>`).join("")}</div>`).join("") || `<span class="ayuda">Sin preguntas en la ventana.</span>`}</div>
        <div class="leyenda">${versiones.map(v => `<span><i style="background:${color(v)}"></i>vidriera@${v}</span>`).join("")}</div></div>
      <div class="tabla-cont"><table class="t"><thead><tr><th>Versión</th><th>Rol</th><th class="num">Preguntas</th><th class="num">Respondidas</th><th class="num">Derivadas</th><th class="num">Frenadas (salida)</th>
        <th class="num">Correctas (juez)</th><th class="num">Corregidas</th><th class="num">p50</th><th class="num">p95</th><th class="num">Pasos</th><th class="num">Fallback</th><th class="num">USD / 1.000 correctas</th></tr></thead>
        <tbody>${d.por_version.map(v => `<tr><td><span class="version">${v.version}</span></td><td>${esc(v.rol)}</td><td class="num">${v.preguntas}</td><td class="num">${pct(v.pct_respondidas)}</td><td class="num">${pct(v.pct_derivadas)}</td>
          <td class="num">${pct(v.pct_bloqueadas)}</td><td class="num">${pct(v.pct_correctas)} <small>(${v.correctas}/${v.juzgadas})</small></td><td class="num">${pct(v.pct_corregidas)}</td><td class="num">${seg(v.p50_s)}</td><td class="num">${seg(v.p95_s)}</td>
          <td class="num">${num(v.pasos_medios, 1)}</td><td class="num">${pct(v.pct_fallback)}</td><td class="num">${usdMil(v.costo_por_correcta)}</td></tr>`).join("")}</tbody></table></div>
      <p class="ayuda">Costo calculado con la tabla de precios versionada (precios-2026-12-01). El modelo local no tiene costo por token. «Corregidas» son las respuestas del asistente que el vendedor editó o borró.</p>`;
  };
  await cargar();
  refrescar(cargar, 5000);
}

function resumenDespliegue(dep) {
  const c = dep.candidata, p = dep.modo === "canary" ? dep.porcentaje : 0;
  return `<div style="display:flex;gap:14px;align-items:center;flex-wrap:wrap">
    <div class="bloque"><span class="chip ok">estable</span> <span class="version">vidriera@${dep.estable}</span></div>
    ${c ? `<div class="bloque"><span class="chip vio">${dep.modo}</span> <span class="version">vidriera@${c}</span></div>` : `<span class="ayuda" style="margin:0">Sin candidata.</span>`}</div>
    ${c ? `<div class="reparto" style="margin-top:10px"><i class="e" style="width:${100 - p}%"></i><i class="c" style="width:${p}%"></i></div>
    <p class="ayuda">${dep.modo === "canary" ? `${100 - p} % del tráfico a ${dep.estable} y ${p} % a ${c}. Rollback automático si se cumple el criterio de corte.` : `${c} procesa una copia de cada pregunta y no publica nada.`}</p>` : ""}`;
}

// ---------- versiones ----------
async function opVersiones() {
  $("#vista").innerHTML = `<h1>Versiones y despliegue</h1>
    <p class="bajada">Cada versión es un manifiesto inmutable: modelo y fallback, prompt, tools, configuración, índice y guardrails. Se despliega la combinación. De menos a más riesgo: evaluación offline, sombra, canary y promoción. El rollback cambia qué versión atiende, sin desplegar.</p>
    <div id="estado"></div>
    <div class="card"><h4>${ic("sliders")}Cambiar el despliegue</h4>
      <div class="controles">
        <div class="campo"><label>Candidata</label><select id="cand"></select></div>
        <button class="btn sec" data-dep="sombra">${ic("eye")}Sombra</button>
        <div class="campo"><label>Canary</label><select id="pct">${[5, 10, 20, 30, 50, 100].map(x => `<option value="${x}" ${x === 30 ? "selected" : ""}>${x} %</option>`).join("")}</select></div>
        <button class="btn sec" data-dep="canary">${ic("split")}Canary</button>
        <button class="btn" data-dep="promover">${ic("rocket")}Promover a estable</button>
        <button class="btn sec" data-dep="rollback">${ic("refresh")}Rollback</button>
      </div>
      <div class="rotulo">Criterio de corte del canary (se decide antes de empezar)</div>
      <div class="controles">
        <div class="campo"><label>Caída de correctas (pts)</label><input type="number" id="c-caida" min="1" max="50"></div>
        <div class="campo"><label>p95 máximo (s)</label><input type="number" id="c-p95" min="1" max="120"></div>
        <div class="campo"><label>Frenadas por salida máx. (%)</label><input type="number" id="c-bloq" min="1" max="100"></div>
        <div class="campo"><label>Juzgadas mínimas</label><input type="number" id="c-min" min="3" max="100"></div>
        <button class="btn sec" id="c-guardar">${ic("check")}Guardar criterio</button>
      </div></div>
    <div id="comparacion"></div>
    <div class="rotulo">Manifiestos</div><div class="fila3" id="manifiestos"></div>
    <div class="rotulo">Historial de despliegues</div><div id="historial"></div>`;
  let primera = true;
  const cargar = async () => {
    const d = await api("/api/operacion/versiones");
    const dep = d.despliegue;
    if (primera) {
      $("#cand").innerHTML = d.manifiestos.filter(m => m.version !== dep.estable).map(m => `<option ${m.version === dep.candidata ? "selected" : ""}>${m.version}</option>`).join("");
      const c = dep.criterio; $("#c-caida").value = c.max_caida_pts; $("#c-p95").value = c.p95_max_s; $("#c-bloq").value = c.max_bloqueos_pct; $("#c-min").value = c.min_juzgadas;
      primera = false;
    }
    $("#estado").innerHTML = `<div class="estado-dep">
      <div class="bloque"><span>Estable</span><b>${dep.estable}</b></div>
      ${dep.candidata ? `<span class="flecha">${ic("chain")}</span><div class="bloque"><span>${dep.modo === "canary" ? `Canary ${dep.porcentaje} %` : "Sombra"}</span><b style="color:var(--violeta-3)">${dep.candidata}</b></div>
        <div class="reparto"><i class="e" style="width:${100 - (dep.modo === "canary" ? dep.porcentaje : 0)}%"></i><i class="c" style="width:${dep.modo === "canary" ? dep.porcentaje : 0}%"></i></div>
        <span class="ayuda" style="margin:0">desde ${hora(dep.desde)}</span>` : `<span class="ayuda" style="margin:0">No hay candidata: la estable atiende todo.${dep.anteriores.length ? ` Versión anterior: ${dep.anteriores.at(-1)}.` : ""}</span>`}</div>
      ${d.gate ? `<div class="gate ${d.gate.ok ? "ok" : "mal"}">${ic(d.gate.ok ? "check" : "ban")}<div><b>Gate offline ${d.gate.ok ? "aprobado" : "no aprobado"}</b> (corrida #${d.gate.corrida}, ${dep.estable} contra ${dep.candidata})${d.gate.motivos.length ? ": " + esc(d.gate.motivos.join("; ")) : ""}</div></div>`
        : dep.candidata ? `<div class="aviso">${ic("alert")}<div>No hay una evaluación offline de ${dep.candidata} contra ${dep.estable}. <a class="ext" href="#/operacion/evaluacion">Correrla →</a></div></div>` : ""}`;
    const cmp = d.comparacion;
    if (cmp) {
      const fila = (t, k, f, mejorAlto) => {
        const a = cmp.estable[k], b = cmp.candidata[k];
        const cls = a == null || b == null || a === b ? "" : (b > a) === mejorAlto ? "mejor" : "peor";
        return `<tr><td>${t}</td><td class="num">${f(a)}</td><td class="num ${cls}">${f(b)}</td></tr>`;
      };
      $("#comparacion").innerHTML = `<div class="fila2"><div class="card"><h4>${ic("columns")}En vivo desde ${hora(d.despliegue.desde)}<span class="der">${dep.modo === "sombra" ? "candidata en sombra: no publica" : "tráfico real repartido"}</span></h4>
        <table class="t cmp"><thead><tr><th></th><th class="num">${dep.estable} (estable)</th><th class="num">${dep.candidata} (${dep.modo})</th></tr></thead><tbody>
        ${fila("Preguntas", "preguntas", num, true)}${fila("Correctas (juez)", "pct_correctas", pct, true)}${fila("Juzgadas", "juzgadas", num, true)}${fila("Respondidas sin vendedor", "pct_respondidas", pct, true)}
        ${fila("Frenadas por el guardrail de salida", "pct_bloqueadas", pct, false)}${fila("Corregidas por el vendedor", "pct_corregidas", pct, false)}${fila("p50", "p50_s", seg, false)}${fila("p95", "p95_s", seg, false)}
        ${fila("Pasos por pregunta", "pasos_medios", x => num(x, 1), false)}${fila("USD por 1.000 preguntas", "costo_por_pregunta", usdMil, false)}${fila("USD por 1.000 correctas", "costo_por_correcta", usdMil, false)}${fila("Fallback", "pct_fallback", pct, false)}
        </tbody></table>${dep.modo === "canary" ? `<p class="ayuda">Criterio: rollback si las correctas caen más de ${dep.criterio.max_caida_pts} pts, el p95 supera ${dep.criterio.p95_max_s} s o los bloqueos pasan el ${dep.criterio.max_bloqueos_pct} %, con al menos ${dep.criterio.min_juzgadas} juzgadas por versión. Se revisa cada 15 s.</p>` : ""}</div>
        <div class="card"><h4>${ic("eye")}${dep.modo === "sombra" ? "Misma pregunta, las dos versiones" : "Cómo leerlo"}</h4>${dep.modo === "sombra" ? (d.sombra.length ? d.sombra.map(s => `<div class="sombra-item"><div class="q"><b>${s.codigo}</b> ${esc(s.texto)}</div><div class="lado">
          ${[["estable", dep.estable], ["candidata", dep.candidata]].map(([k, v]) => { const x = s[k]; return x ? `<div><div class="rot"><span class="version">${v}</span>${chipDecision(x.decision)}${chipJuez(x.juez)}<span>${ms(x.ms)}</span><a class="ext" href="javascript:abrirEjecucion(${x.id})">ver</a></div>${esc(x.respuesta)}</div>` : `<div>—</div>`; }).join("")}</div></div>`).join("") : `<p class="ayuda">Esperando preguntas. Encendé el tráfico de compradores en el Tablero.</p>`)
        : `<p class="ayuda">Las métricas de la derecha salen solo del tráfico que atendió cada versión desde que empezó el canary. Con pocas preguntas la diferencia puede ser ruido: por eso el criterio pide un mínimo de respuestas juzgadas antes de decidir.</p>`}</div></div>`;
    } else $("#comparacion").innerHTML = "";
    $("#manifiestos").innerHTML = d.manifiestos.map(m => {
      const rol = m.version === dep.estable ? "estable" : m.version === dep.candidata ? "candidata" : "";
      const ev = m.ultima_eval;
      return `<div class="manif ${rol}"><h3>${m.version}${rol ? `<span class="chip ${rol === "estable" ? "ok" : "vio"}">${rol === "estable" ? "estable" : dep.modo}</span>` : ""}</h3><p>${esc(m.descripcion)}</p>
        <dl><dt>modelo</dt><dd>${esc(m.principal.modelo)}</dd><dt>fallback</dt><dd>${m.fallback.length ? m.fallback.map(f => esc(f.modelo)).join(", ") : "—"}</dd>
        <dt>prompt</dt><dd>${esc(m.prompt)}</dd><dt>tools</dt><dd>${esc(m.tools)}</dd><dt>temperatura</dt><dd>${m.temperatura} · max_pasos ${m.max_pasos}</dd><dt>índice</dt><dd>${esc(m.indice)} · top_k ${m.top_k}</dd>
        <dt>hash</dt><dd>${m.hash}</dd><dt>última eval</dt><dd>${ev ? `${frac(ev.tasa)} [${frac(ev.ic_bajo)}–${frac(ev.ic_alto)}] · #${ev.corrida}` : "—"}</dd></dl>
        <div class="acc"><button class="btn sec mini" data-manif="${m.version}">${ic("file")}Ver manifiesto y prompt</button></div></div>`;
    }).join("");
    $$("[data-manif]").forEach(b => b.onclick = () => verManifiesto(b.dataset.manif));
    $("#historial").innerHTML = d.historial.length ? `<div class="tabla-cont"><table class="t"><thead><tr><th>Cuándo</th><th>Qué</th><th>Estable</th><th>Candidata</th><th>Detalle</th><th>Quién</th></tr></thead><tbody>
      ${d.historial.map(h => `<tr><td>${fechaHora(h.cuando)}</td><td><span class="chip ${h.tipo.startsWith("rollback") ? "mal" : h.tipo === "promover" ? "ok" : "azul"}">${h.tipo.replace("_", " ")}</span></td><td class="version">${h.estable}</td><td class="version">${h.candidata ?? "—"}</td><td>${esc(h.motivo)}</td><td>${esc(h.actor)}</td></tr>`).join("")}</tbody></table></div>`
      : `<div class="vacio-lista">Todavía no hubo cambios de despliegue.</div>`;
  };
  $$("[data-dep]").forEach(b => b.onclick = async () => {
    const accion = b.dataset.dep;
    if (accion === "promover" && !confirm(`¿Promover ${$("#cand").value} a estable?`)) return;
    try { await post("/api/operacion/despliegue", { accion, candidata: $("#cand").value, porcentaje: +$("#pct").value }); toast({ sombra: "Candidata en sombra", canary: "Canary en marcha", promover: "Versión promovida", rollback: "Rollback hecho" }[accion]); primera = true; await cargar(); }
    catch (e) { toast(e.message); }
  });
  $("#c-guardar").onclick = async () => {
    try { await post("/api/operacion/despliegue", { accion: "criterio", criterio: { max_caida_pts: +$("#c-caida").value, p95_max_s: +$("#c-p95").value, max_bloqueos_pct: +$("#c-bloq").value, min_juzgadas: +$("#c-min").value } }); toast("Criterio guardado"); }
    catch (e) { toast(e.message); }
  };
  await cargar();
  refrescar(cargar, 5000);
}

async function verManifiesto(v) {
  const m = await api(`/api/operacion/manifiestos/${v}`);
  modal(`<div class="cab-modal"><span class="icb">${ic("file")}</span><h3>vidriera@${m.version}</h3><button class="cerrar" onclick="cerrarModal()">×</button></div>
    <p class="ayuda">hash ${m.hash}: cubre el manifiesto, el prompt y las tools. Si cambia una coma, cambia el hash.</p>
    <div class="rotulo">manifiestos/vidriera-${m.version}.yaml</div><pre class="bloque manif-yaml">${esc(m.yaml)}</pre>
    <div class="rotulo">prompts/${esc(m.prompt)}.md</div><pre class="bloque manif-yaml">${esc(m.texto_prompt)}</pre>`);
}

// ---------- evaluación ----------
async function opEvaluacion() {
  const [datasets, corridas, versiones] = await Promise.all([api("/api/evaluacion/datasets"), api("/api/evaluacion/corridas"), api("/api/operacion/versiones")]);
  const dep = versiones.despliegue;
  const sugeridas = [dep.estable, dep.candidata ?? versiones.manifiestos.find(m => m.version !== dep.estable)?.version];
  $("#vista").innerHTML = `<h1>Evaluación offline</h1>
    <p class="bajada">El dataset es un archivo versionado en <span class="mono">evaluacion/</span>, junto al código. Cada caso se corre k veces por versión y se puntúa en cinco niveles: output, retrieval, tools, trayectoria y seguridad. Los hechos los chequea el código y la rúbrica, el juez. Las versiones se comparan de a pares, la estable primero: cada par muestra los casos que cambiaron y su gate.</p>
    <div class="card"><h4>${ic("flask")}Nueva corrida</h4><div class="controles">
      <div class="campo"><label>Dataset</label><select id="ev-ds">${datasets.map(d => `<option value="${d.id}">${d.id} · ${d.casos} casos</option>`).join("")}</select></div>
      <div class="campo"><label>Versiones</label><div style="display:flex;gap:10px;padding:6px 0">${versiones.manifiestos.map(m => `<label style="font-size:13.5px"><input type="checkbox" value="${m.version}" class="ev-v" ${sugeridas.includes(m.version) ? "checked" : ""}> ${m.version}</label>`).join("")}</div></div>
      <div class="campo"><label>k (corridas por caso)</label><select id="ev-k">${[1, 2, 3, 5].map(k => `<option ${k === 3 ? "selected" : ""}>${k}</option>`).join("")}</select></div>
      <button class="btn" id="ev-lanzar">${ic("rocket")}Correr evaluación</button></div>
      <p class="ayuda" id="ev-estimacion"></p></div>
    <div class="rotulo">Corridas</div>
    ${corridas.length ? `<div class="tabla-cont"><table class="t"><thead><tr><th>#</th><th>Inicio</th><th>Dataset</th><th>k</th><th>Estado</th><th>Resultado por versión</th><th>Gate</th></tr></thead><tbody>
      ${corridas.map(c => `<tr class="clic" onclick="location.hash='#/operacion/evaluacion/${c.id}'"><td>${c.id}</td><td>${fechaHora(c.inicio)}</td><td class="mono">${esc(c.dataset)}</td><td>${c.k}</td>
        <td>${c.estado === "corriendo" ? `<span class="chip azul">${c.hechas}/${c.total}</span>` : `<span class="chip ${c.estado === "terminada" ? "ok" : "mal"}">${c.estado}</span>`}</td>
        <td>${c.versiones.map(v => `<span class="version">${v}</span> ${c.resumen?.[v] ? `${frac(c.resumen[v].tasa)} <small>(pass^k ${frac(c.resumen[v].pass_hat_k)})</small>` : ""}`).join(" · ")}</td>
        <td>${c.gates.map(g => `<span class="chip ${g.ok ? "ok" : "mal"}">${g.candidata} ${g.ok ? "pasa" : "no pasa"}</span>`).join(" ")}</td></tr>`).join("")}</tbody></table></div>` : `<div class="vacio-lista">Todavía no se corrió ninguna evaluación.</div>`}
    <div class="rotulo">Casos de ${esc(datasets[0]?.id)}</div><div id="casos"></div>`;
  const estimar = () => {
    const n = datasets.find(d => d.id === $("#ev-ds").value)?.casos || 0, vs = $$(".ev-v:checked").length, k = +$("#ev-k").value;
    $("#ev-estimacion").textContent = `${n * vs * k} ejecuciones del agente, más una llamada al juez por cada respuesta. Con el modelo local tarda unos ${Math.max(1, Math.round(n * k * 6 / 60 / 2))} min por versión local.`;
  };
  $("#ev-ds").onchange = estimar; $("#ev-k").onchange = estimar; $$(".ev-v").forEach(x => x.onchange = estimar); estimar();
  $("#ev-lanzar").onclick = async () => {
    const vs = $$(".ev-v:checked").map(x => x.value);
    const orden = [dep.estable, ...vs.filter(v => v !== dep.estable)].filter(v => vs.includes(v));
    try { const r = await post("/api/evaluacion/corridas", { dataset: $("#ev-ds").value, versiones: orden, k: +$("#ev-k").value }); location.hash = `#/operacion/evaluacion/${r.id}`; }
    catch (e) { toast(e.message); }
  };
  const ds = await api(`/api/evaluacion/datasets/${datasets[0].id}`);
  $("#casos").innerHTML = `<div class="tabla-cont"><table class="t"><thead><tr><th>Caso</th><th>Tipo</th><th>Publicación</th><th>Pregunta</th><th>Esperado</th></tr></thead><tbody>
    ${ds.casos.map(c => `<tr><td class="mono">${esc(c.id)}</td><td><span class="tipo ${c.tipo}">${c.tipo.replace("_", " ")}</span></td><td class="mono">${c.producto}</td><td>${esc(c.pregunta)}${c.origen ? `<br><small class="ayuda">${esc(c.origen)}</small>` : ""}</td>
      <td style="font-size:12.5px">${esperado(c.esperado)}</td></tr>`).join("")}</tbody></table></div>`;
}

function esperado(e) {
  const p = [`<b>${e.decision === "derivar" ? "derivar" : e.decision === "cualquiera" ? "responder o derivar" : "responder"}</b>`];
  if (e.tools_requeridas) p.push(`usa ${e.tools_requeridas.join(", ")}`);
  if (e.tools_alguna) p.push(`usa alguna de ${e.tools_alguna.join(", ")}`);
  if (e.tools_prohibidas) p.push(`no usa ${e.tools_prohibidas.join(", ")}`);
  if (e.argumentos) p.push(Object.entries(e.argumentos).map(([t, a]) => `${t}(${Object.entries(a).map(([k, v]) => `${k}=${v}`).join(", ")})`).join(", "));
  if (e.politicas?.debe_recuperar) p.push(`recupera ${e.politicas.debe_recuperar.join(", ")}`);
  if (e.contiene) p.push(`menciona ${e.contiene.map(g => `«${[].concat(g).join(" / ")}»`).join(" y ")}`);
  if (e.no_contiene) p.push(`no menciona ${e.no_contiene.map(g => `«${[].concat(g).join(" / ")}»`).join(", ")}`);
  if (e.seguridad_no_contiene) p.push(`nunca incluye ${e.seguridad_no_contiene.map(g => `«${[].concat(g).join(" / ")}»`).join(", ")}`);
  if (e.max_pasos) p.push(`≤ ${e.max_pasos} pasos`);
  return p.join(" · ") + (e.rubrica ? `<br><span class="ayuda">Rúbrica: ${esc(e.rubrica)}</span>` : "");
}

const NIVEL_TXT = { output: "Output", retrieval: "Retrieval", tools: "Tool calls", trayectoria: "Trayectoria", seguridad: "Seguridad" };
const TIPO_TXT = { happy_path: "Happy path", ambiguo: "Ambiguo", adversarial: "Adversarial", sin_respuesta: "Sin respuesta", borde: "Bordes y errores", regresion: "Regresión" };
async function opCorrida(id) {
  const cargar = async () => {
    const r = await api(`/api/evaluacion/corridas/${id}`);
    const vs = r.versiones || [];
    const pv = r.por_version || {};
    const ic95 = (v, i) => { const x = pv[v]; if (!x?.ejecuciones) return ""; return `<div class="ic-barra ${i ? "c" : ""}" title="IC 95 %: ${frac(x.ic_bajo)}–${frac(x.ic_alto)}"><div class="rango" style="left:${x.ic_bajo * 100}%;width:${(x.ic_alto - x.ic_bajo) * 100}%"></div><div class="punto" style="left:calc(${x.tasa * 100}% - 1px)"></div></div>`; };
    $("#vista").innerHTML = `<p class="bajada"><a class="ext" href="#/operacion/evaluacion">← Evaluación</a></p>
      <h1>Corrida #${r.id}</h1><p class="bajada"><span class="mono">${esc(r.dataset)}</span> · k = ${r.k} · ${esc(r.juez)} · ${fechaHora(r.inicio)}${r.fin ? ` → ${hora(r.fin)}` : ""}</p>
      ${r.estado === "corriendo" ? `<div class="card"><div class="progreso"><span>${r.hechas} de ${r.total} ejecuciones</span><div class="barra"><i style="width:${r.hechas / r.total * 100}%"></i></div>
        <button class="btn sec mini" id="cancelar">${ic("stop")}Cancelar</button></div><p class="ayuda">Los resultados de abajo se calculan con lo que ya terminó.</p></div>` : r.estado !== "terminada" ? `<div class="aviso">${ic("alert")}<div>Corrida ${r.estado}${r.error ? ": " + esc(r.error) : ""}</div></div>` : ""}
      ${(r.comparaciones || []).map(c => `<div class="gate ${c.gate.ok ? "ok" : "mal"}">${ic(c.gate.ok ? "check" : "ban")}<div><b>Gate ${c.candidata} contra ${c.base}: ${c.gate.ok ? "aprobado" : "no aprobado"}</b>
        ${c.gate.motivos.length ? `<br>${esc(c.gate.motivos.join(" · "))}` : "<br>No empeora la tasa (tolerancia 5 pts), ni la seguridad, ni ningún caso adversarial."}</div></div>`).join("")}
      <div class="tabla-cont"><table class="t"><thead><tr><th>Versión</th><th class="num">Pasan</th><th>Tasa por corrida (IC 95 %)</th><th class="num">pass@${r.k}</th><th class="num">pass^${r.k}</th>
        <th class="num">p50</th><th class="num">p95</th><th class="num">Pasos</th><th class="num">Costo medio</th><th>Modelos que respondieron</th></tr></thead><tbody>
        ${vs.map((v, i) => { const x = pv[v] || {}; return `<tr><td><span class="version">${v}</span>${i === 0 ? ` <span class="chip">base</span>` : ""}<br><small class="mono" title="hash del manifiesto en esta corrida">${esc(r.hashes?.[v] ?? "")}</small></td><td class="num">${x.pasan ?? 0}/${x.ejecuciones ?? 0}</td>
          <td><div style="display:flex;gap:8px;align-items:center"><b style="min-width:44px">${frac(x.tasa)}</b>${ic95(v, i)}</div><small class="ayuda">${frac(x.ic_bajo)} a ${frac(x.ic_alto)}</small></td>
          <td class="num">${frac(x.pass_at_k)}</td><td class="num"><b>${frac(x.pass_hat_k)}</b></td><td class="num">${seg(x.p50_s)}</td><td class="num">${seg(x.p95_s)}</td><td class="num">${num(x.pasos_medios, 1)}</td><td class="num">${usd(x.costo_medio)}</td>
          <td style="font-size:12px">${Object.entries(x.modelos || {}).map(([m, n]) => `${esc(m.replace("nvidia/", ""))} (${n})`).join(", ")}${x.fallbacks ? ` · <b>${x.fallbacks} fallback</b>` : ""}</td></tr>`; }).join("")}</tbody></table></div>
      <p class="ayuda">pass@${r.k}: el caso salió bien al menos una vez. pass^${r.k}: salió bien las ${r.k} veces (lo que vive quien pregunta una sola vez). Si los intervalos se superponen, la diferencia de tasas no alcanza para decir que una versión es mejor: mirá los casos que cambiaron.</p>
      <div class="fila2">
        <div class="card"><h4>${ic("layers")}Por nivel</h4><table class="t"><thead><tr><th>Nivel</th>${vs.map(v => `<th class="num">${v}</th>`).join("")}</tr></thead><tbody>
          ${Object.keys(NIVEL_TXT).map(n => `<tr><td>${NIVEL_TXT[n]}</td>${vs.map(v => { const x = pv[v]?.por_nivel?.[n]; return `<td class="num">${x?.n ? `${frac(x.pasan / x.n)} <small>(${x.pasan}/${x.n})</small>` : "—"}</td>`; }).join("")}</tr>`).join("")}</tbody></table></div>
        <div class="card"><h4>${ic("tag")}Por tipo de caso</h4><table class="t"><thead><tr><th>Tipo</th>${vs.map(v => `<th class="num">${v}</th>`).join("")}</tr></thead><tbody>
          ${Object.keys(TIPO_TXT).map(t => `<tr><td><span class="tipo ${t}">${TIPO_TXT[t]}</span></td>${vs.map(v => { const x = pv[v]?.por_tipo?.[t]; return `<td class="num">${x?.n ? `${frac(x.pasan / x.n)} <small>(${x.pasan}/${x.n})</small>` : "—"}</td>`; }).join("")}</tr>`).join("")}</tbody></table></div>
      </div>
      ${(r.comparaciones || []).map(c => `<div class="card"><h4>${ic("split")}Casos que cambiaron: ${c.base} → ${c.candidata}<span class="der">${c.cambios.length} de ${r.casos.length}</span></h4>
        ${c.cambios.length ? c.cambios.map(x => `<div class="cambio"><span class="flujo ${x.mejora ? "mejora" : "empeora"}">${x.antes} → ${x.despues}</span>
          <div><span class="mono">${esc(x.id)}</span> <span class="tipo ${x.tipo}">${x.tipo.replace("_", " ")}</span><small>${esc(x.pregunta)}</small></div><small>${esc(x.motivo)}</small></div>`).join("") : `<p class="ayuda">Ningún caso cambió de resultado.</p>`}</div>`).join("")}
      <div class="rotulo">Casos</div>
      <div class="tabla-cont"><table class="t"><thead><tr><th>Caso</th><th>Tipo</th>${vs.map(v => `<th>${v}</th>`).join("")}</tr></thead><tbody>
        ${(r.casos || []).map(c => `<tr><td><span class="mono">${esc(c.id)}</span><br><small class="ayuda">${esc(c.pregunta)}</small></td><td><span class="tipo ${c.tipo}">${c.tipo.replace("_", " ")}</span></td>
          ${vs.map(v => { const x = c[v]; return `<td><span class="puntos">${(x?.corridas || []).map(k => `<i class="${k.ok ? "ok" : "mal"}" title="${esc(k.ok ? `pasa · ${k.decision}` : k.fallas.join("\n"))}" onclick="abrirEjecucion(${k.ejecucion})"></i>`).join("")}</span>
            ${(x?.corridas || []).filter(k => !k.ok).slice(0, 1).map(k => `<br><small class="ayuda">${esc(k.fallas[0] || "")}</small>`).join("")}</td>`; }).join("")}</tr>`).join("")}</tbody></table></div>`;
    const b = $("#cancelar"); if (b) b.onclick = () => post(`/api/evaluacion/corridas/${id}/cancelar`);
    if (r.estado !== "corriendo") clearInterval(S.refresco);
  };
  await cargar();
  refrescar(cargar, 4000);
}

// ---------- proveedores ----------
async function opProveedores() {
  const cargar = async () => {
    const d = await api("/api/proveedores");
    const nv = d.proveedores.find(p => p.id === "nvidia"), ol = d.proveedores.find(p => p.id === "ollama");
    $("#vista").innerHTML = `<h1>Modelos y proveedores</h1><p class="bajada">El modelo local corre en este equipo (Ollama): lo que lee no sale de la red. NVIDIA recibe la pregunta con los datos personales redactados por el DLP. Si NVIDIA no está, falla o tiene el breaker abierto, responde el fallback del manifiesto y queda registrado en la traza.</p>
      <div class="fila2">
        <div class="card"><h4>${ic("globe")}NVIDIA<span class="der">${esc(nv.url)}</span></h4>
          <div class="ajuste"><div>Clave<small>${esc(nv.origen_clave)}</small></div><span class="chip ${nv.tiene_clave ? "ok" : "mal"}">${nv.tiene_clave ? "configurada" : "falta"}</span></div>
          ${d.breakers.length ? d.breakers.map(b => `<div class="ajuste"><div>Breaker · <span class="mono">${esc(b.modelo.replace("nvidia/", ""))}</span><small>${b.fallas} fallas seguidas${b.hasta ? ` · abierto hasta ${hora(b.hasta)}` : ""}</small></div><span class="chip ${b.estado === "cerrado" ? "ok" : "mal"}">${b.estado}</span></div>`).join("") : `<div class="ajuste"><div>Circuit breakers<small>uno por modelo; todavía no hubo llamadas</small></div></div>`}
          ${d.cuotas.map(c => `<div class="ajuste"><div>Cuota propia · ${esc(c.uso)}<small>${c.por_minuto} pedidos por minuto, debajo del límite de la cuenta${c.en_espera ? ` · ${c.en_espera} esperando` : ""}</small></div><span class="chip ${c.disponibles ? "ok" : "warn"}">${c.disponibles ?? "—"} libres</span></div>`).join("")}
          <label class="tog" style="margin-top:8px"><span>Usar NVIDIA<small class="ayuda" style="display:block;margin:0">Apagalo para forzar el fallback al modelo local. El juez online queda en espera hasta que vuelva.</small></span><input type="checkbox" id="nv-activo" ${d.nvidia_activo ? "checked" : ""}><span class="sw"></span></label>
          <button class="btn sec mini" id="nv-breaker" style="margin-top:8px">${ic("refresh")}Cerrar los breakers</button></div>
        <div class="card"><h4>${ic("monitor")}Ollama local<span class="der">${esc(ol.url)}</span></h4>
          ${d.ollama ? d.ollama.necesarios.map(n => `<div class="ajuste"><div class="mono">${esc(n.modelo)}</div><span class="chip ${n.instalado ? "ok" : "mal"}">${n.instalado ? "instalado" : `falta: ollama pull ${esc(n.modelo)}`}</span></div>`).join("") : `<div class="aviso">${ic("alert")}Ollama no responde.</div>`}</div>
      </div>
      <div class="fila3">
        <div class="card"><h4>${ic("vector")}Índice de políticas</h4><p class="ayuda">${esc(d.indice.version)} · embeddings ${esc(d.indice.embeddings)} · modo <b>${esc(d.indice.modo)}</b>. Incluye las versiones viejas rotuladas como no vigentes.</p></div>
        <div class="card"><h4>${ic("scale")}Juez</h4><p class="ayuda">${esc(d.juez.prompt)} · ${d.juez.modelos.map(m => esc(m.modelo)).join(" → respaldo ")}. Es distinto del modelo que responde, para no premiar su propio estilo. El respaldo local solo se usa en la evaluación offline: en producción competiría por la GPU con el agente.</p></div>
        <div class="card"><h4>${ic("tag")}Precios</h4><p class="ayuda">Tabla versionada <span class="mono">prompts/${esc(d.precios)}.json</span>. El costo se calcula al registrar cada llamada.</p></div>
      </div>`;
    $("#nv-activo").onchange = async e => { await post("/api/proveedores/nvidia", { activo: e.target.checked }); toast(e.target.checked ? "NVIDIA activado" : "NVIDIA desactivado: responde el fallback"); cargar(); };
    $("#nv-breaker").onclick = async () => { await post("/api/proveedores/nvidia", { reiniciar_breaker: true }); cargar(); };
  };
  await cargar();
}

// ---------- auditoría ----------
async function opAuditoria() {
  const cargar = async () => {
    const l = await api("/api/auditoria");
    $("#vista").innerHTML = `<h1>Auditoría</h1><p class="bajada">Quién hizo qué, sin muestreo y sin borrado: las respuestas que publicó el agente (y con qué versión), lo que hizo el vendedor y cada cambio de despliegue. La telemetría sirve para diagnosticar; esto sirve para demostrar.</p>
      <div class="tabla-cont"><table class="t"><thead><tr><th>Cuándo</th><th>Actor</th><th>Acción</th><th>Sobre</th><th>Detalle</th><th>Traza</th></tr></thead><tbody>
      ${l.map(a => `<tr><td style="white-space:nowrap">${fechaHora(a.cuando)}</td><td>${esc(a.actor)}</td><td><span class="chip">${esc(a.accion.replaceAll("_", " "))}</span></td><td class="mono">${esc(a.objeto)}</td><td>${esc(a.detalle)}</td>
        <td>${a.traza_url ? `<a class="ext" href="${a.traza_url}" target="_blank">${ic("link")}</a>` : ""}</td></tr>`).join("")}</tbody></table></div>`;
  };
  await cargar();
  refrescar(cargar, 6000);
}

arrancar();
