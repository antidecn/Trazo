// Pantallas de ejemplo (1920×1080) sobre las que se ve Trazo en las capturas del README y en el vídeo:
// un panel de analítica oscuro, un editor de código y un cliente de correo. Los elementos que se anotan llevan
// data-z con su nombre; TrazoEscenas.caja() da su rectángulo en coordenadas de la pantalla.
(() => {
  const rep = (n, f) => Array.from({ length: n }, (_, i) => f(i)).join('');
  // La curva del gráfico (sobre un lienzo de 1000×440): sube con altibajos y acaba en su máximo
  const CURVA = 'M0 350 C80 320 120 340 180 300 S300 320 360 260 S470 270 540 210 S660 240 720 170 S850 140 1000 70';

  const ESCENAS = {
    analitica: {
      css: `
  .analitica { background: radial-gradient(1200px 700px at 75% -10%, #2a1d5c 0%, transparent 60%), radial-gradient(900px 600px at 0% 100%, #0d3a4a 0%, transparent 60%), #0b0c12; color: #e9e9f2; }
  .analitica .lateral { position: absolute; left: 0; top: 0; bottom: 0; width: 250px; border-right: 1px solid #ffffff12; padding: 34px 26px; }
  .analitica .logo { display: flex; align-items: center; gap: 12px; font: 700 22px "Segoe UI Variable Display", "Segoe UI"; margin-bottom: 44px; }
  .analitica .logo i { width: 34px; height: 34px; border-radius: 10px; background: linear-gradient(135deg, #8b5cf6, #22d3ee); }
  .analitica .nav { display: grid; gap: 6px; } .analitica .nav div { padding: 11px 14px; border-radius: 10px; color: #a1a1b5; font-size: 16px; }
  .analitica .nav .on { background: #ffffff10; color: #fff; }
  .analitica main { position: absolute; left: 290px; right: 40px; top: 34px; bottom: 34px; }
  .analitica h1 { margin: 0; font: 600 34px "Segoe UI Variable Display", "Segoe UI"; } .analitica .sub { color: #8f8fa6; margin-top: 4px; font-size: 16px; }
  .analitica .panel { position: absolute; top: 100px; left: 0; right: 0; }
  .analitica .kpis { display: grid; grid-template-columns: repeat(4, 1fr); gap: 22px; }
  .analitica .vid { position: relative; background: linear-gradient(180deg, #ffffff0f, #ffffff06); border: 1px solid #ffffff17; border-radius: 20px; padding: 24px 26px; }
  .analitica .kpi .n { color: #9a9ab0; font-size: 15px; } .analitica .kpi .v { font: 600 40px "Segoe UI Variable Display", "Segoe UI"; margin-top: 8px; letter-spacing: -.02em; }
  .analitica .kpi .d { display: inline-block; margin-top: 10px; font-size: 13px; padding: 3px 9px; border-radius: 99px; background: #10b98122; color: #34d399; }
  .analitica .fila { display: grid; grid-template-columns: 2fr 1fr; gap: 22px; margin-top: 22px; }
  .analitica .graf, .analitica .lista { height: 560px; } .analitica h3 { margin: 0; font-size: 18px; font-weight: 600; }
  .analitica .leyenda { position: absolute; right: 26px; top: 24px; display: flex; gap: 18px; color: #9a9ab0; font-size: 14px; }
  .analitica .leyenda i { display: inline-block; width: 14px; height: 14px; border-radius: 4px; vertical-align: -2px; margin-right: 7px; }
  .analitica .curva { position: absolute; left: 26px; right: 26px; bottom: 26px; height: 440px; }
  .analitica .curva svg { width: 100%; height: 100%; display: block; }
  .analitica .item { display: flex; align-items: center; gap: 14px; padding: 15px 0; border-bottom: 1px solid #ffffff0d; }
  .analitica .item > i { width: 42px; height: 42px; border-radius: 50%; display: grid; place-items: center; font: 700 14px "Segoe UI"; color: #fff; font-style: normal; }
  .analitica .item b { font-weight: 600; display: block; font-size: 15px; } .analitica .item span { color: #8f8fa6; font-size: 13px; }
  .analitica .item em { margin-left: auto; font-style: normal; font-weight: 600; }`,
      html: `
  <div class="lateral"><div class="logo"><i></i>Lumen</div>
    <div class="nav">${['Resumen', 'Ingresos', 'Clientes', 'Campañas', 'Informes', 'Ajustes'].map((t, i) => `<div class="${i ? '' : 'on'}">${t}</div>`).join('')}</div></div>
  <main><h1>Buenos días, Marta</h1><div class="sub">Esto es lo que ha pasado esta semana</div>
    <div class="panel" data-z="panel">
      <div class="kpis" data-z="kpis">${[['ingresos', 'Ingresos', '184.320 €', '+12,4 %'], ['usuarios', 'Usuarios activos', '28.417', '+8,1 %'],
                         ['conversion', 'Conversión', '4,8 %', '+1,2 pts'], ['ticket', 'Ticket medio', '63,19 €', '+3,9 %']]
        .map(([z, n, v, d]) => `<div class="vid kpi" data-z="kpi-${z}"><div class="n">${n}</div><div class="v">${v}</div><div class="d">${d}</div></div>`).join('')}</div>
      <div class="fila">
        <div class="vid graf" data-z="grafico"><h3>Ingresos de los últimos 30 días</h3>
          <div class="leyenda"><span><i style="background:#8b5cf6" data-z="muestra"></i>Este mes</span><span><i style="background:#22d3ee"></i>Mes anterior</span></div>
          <div class="curva" data-z="curva"><svg viewBox="0 0 1000 440" preserveAspectRatio="none">
            <defs><linearGradient id="relleno-curva" x1="0" x2="0" y1="0" y2="1"><stop offset="0" stop-color="#8b5cf6" stop-opacity=".55"/><stop offset="1" stop-color="#8b5cf6" stop-opacity="0"/></linearGradient>
              <linearGradient id="linea-curva" x1="0" x2="1"><stop offset="0" stop-color="#22d3ee"/><stop offset="1" stop-color="#a78bfa"/></linearGradient></defs>
            ${rep(5, i => `<line x1="0" x2="1000" y1="${i * 105 + 10}" y2="${i * 105 + 10}" stroke="#ffffff10"/>`)}
            <path d="${CURVA} V440 H0Z" fill="url(#relleno-curva)"/>
            <path d="${CURVA}" fill="none" stroke="url(#linea-curva)" stroke-width="4"/></svg></div></div>
        <div class="vid lista" data-z="clientes"><h3>Últimos clientes</h3>${[['LG', 'Laura Gómez', 'laura.gomez@correo.es', '+49 €', '#8b5cf6'], ['DM', 'David Martín', 'dmartin@correo.es', '+1.240 €', '#0ea5e9'],
            ['NS', 'Nerea Sanz', 'nerea.sanz@correo.es', '+320 €', '#ec4899'], ['JR', 'Jorge Ramos', 'jramos@correo.es', '+588 €', '#10b981'], ['AL', 'Alba López', 'alba.lopez@correo.es', '+95 €', '#f59e0b'],
            ['HV', 'Hugo Vidal', 'hvidal@correo.es', '+210 €', '#6366f1']]
          .map(([ini, n, c, v, col], i) => `<div class="item"><i style="background:${col}">${ini}</i><div data-z="cliente${i + 1}"><b>${n}</b><span>${c}</span></div><em>${v}</em></div>`).join('')}</div>
      </div></div></main>`,
    },

    editor: {
      css: `
  .editor { background: #0f1117; color: #c9d1d9; font-family: "Cascadia Code", Consolas, monospace; }
  .editor .barra-ventana { height: 46px; background: #0b0d12; border-bottom: 1px solid #ffffff10; display: flex; align-items: center; padding: 0 18px; gap: 9px; }
  .editor .barra-ventana i { width: 13px; height: 13px; border-radius: 50%; } .editor .barra-ventana b { margin: 0 auto; font: 400 14px "Segoe UI"; color: #8b949e; }
  .editor .arbol { position: absolute; top: 46px; bottom: 0; left: 0; width: 290px; background: #0b0d12; border-right: 1px solid #ffffff10; padding: 18px 0; font-size: 15px; }
  .editor .arbol div { padding: 6px 22px; color: #8b949e; white-space: pre; } .editor .arbol .on { background: #1f6feb22; color: #e6edf3; box-shadow: inset 2px 0 #58a6ff; }
  .editor .pest { position: absolute; top: 46px; left: 290px; right: 0; height: 44px; display: flex; background: #0b0d12; border-bottom: 1px solid #ffffff10; font: 14px "Segoe UI"; }
  .editor .pest div { padding: 12px 22px; color: #8b949e; border-right: 1px solid #ffffff0a; } .editor .pest .on { background: #0f1117; color: #e6edf3; box-shadow: inset 0 2px #f78166; }
  .editor .codigo { position: absolute; top: 90px; left: 290px; right: 0; bottom: 330px; padding: 22px 0; font-size: 19px; line-height: 34px; }
  .editor .l { display: flex; padding-right: 30px; white-space: pre; } .editor .l > span:first-child { width: 80px; text-align: right; padding-right: 26px; color: #484f58; }
  .editor .mal { background: #f8514914; } .editor .ondas { text-decoration: underline wavy #f85149; text-underline-offset: 6px; }
  .editor .k { color: #ff7b72; } .editor .f { color: #d2a8ff; } .editor .s { color: #a5d6ff; } .editor .c { color: #8b949e; font-style: italic; } .editor .n { color: #79c0ff; }
  .editor .term { position: absolute; left: 290px; right: 0; bottom: 0; height: 330px; border-top: 1px solid #ffffff14; background: #0b0d12; padding: 16px 28px; font-size: 17px; line-height: 30px; }
  .editor .term .t { font: 13px "Segoe UI"; color: #8b949e; margin-bottom: 8px; letter-spacing: .06em; }`,
      html: `
  <div class="barra-ventana"><i style="background:#ff5f57"></i><i style="background:#febc2e"></i><i style="background:#28c840"></i><b>tienda — carrito.ts</b></div>
  <div class="arbol">${['▾ src', '  ▸ componentes', '  ▾ servicios', '      api.ts', '      carrito.ts', '      pagos.ts', '  ▸ utilidades', '  app.ts', '▸ pruebas', 'package.json', 'tsconfig.json']
    .map(t => `<div class="${t.trim() === 'carrito.ts' ? 'on' : ''}">${t}</div>`).join('')}</div>
  <div class="pest"><div>api.ts</div><div class="on">carrito.ts</div><div>pagos.ts</div></div>
  <div class="codigo" data-z="codigo">${[
    `<span class="k">import</span> { Producto, Descuento } <span class="k">from</span> <span class="s">'./tipos'</span>;`, '',
    `<span class="c">// Total del carrito con los descuentos aplicados</span>`,
    `<span class="k">export function</span> <span class="f">calcularTotal</span>(lineas: Producto[], descuento?: Descuento) {`,
    `  <span class="k">const</span> subtotal = lineas.<span class="f">reduce</span>((suma, l) => suma + l.precio * l.cantidad, <span class="n">0</span>);`,
    `  <span class="k">const</span> rebaja = descuento ? subtotal * descuento.porcentaje : <span class="n">0</span>;`,
    `  <span class="k">const</span> envio = subtotal > <span class="n">50</span> ? <span class="n">0</span> : <span class="n">4.95</span>;`,
    `  <span class="k">return</span> <span class="f">redondear</span>(subtotal - rebaja + <span class="ondas">envío</span>);`,
    `}`, '',
    `<span class="k">export function</span> <span class="f">redondear</span>(valor: number) {`,
    `  <span class="k">return</span> Math.<span class="f">round</span>(valor * <span class="n">100</span>) / <span class="n">100</span>;`,
    `}`].map((t, i) => `<div class="l ${i === 7 ? 'mal' : ''}" data-z="linea${i + 1}"><span>${i + 1}</span><span data-z="codigo${i + 1}">${t || ' '}</span></div>`).join('')}</div>
  <div class="term" data-z="terminal"><div class="t">TERMINAL</div>
    <div><span style="color:#7ee787">➜</span> tienda <span style="color:#8b949e">npm test</span></div>
    <div data-z="error1" style="width:fit-content;color:#f85149">✗ calcularTotal › aplica el envío gratis a partir de 50 €</div>
    <div data-z="error2" style="width:fit-content;color:#8b949e">  ReferenceError: envío is not defined</div>
    <div data-z="error3" style="width:fit-content;color:#8b949e">      at calcularTotal (src/servicios/carrito.ts:8:44)</div>
    <div><span style="color:#7ee787">Tests:</span> 1 fallido, 23 correctos, 24 en total</div></div>`,
    },

    correo: {
      css: `
  .correo { background: #f3f5f9; color: #1a1f2b; }
  .correo .lateral { position: absolute; left: 0; top: 0; bottom: 0; width: 260px; padding: 26px 18px; font-size: 16px; color: #4a5263; }
  .correo .nuevo { background: #2563eb; color: #fff; border-radius: 14px; padding: 14px; text-align: center; font-weight: 600; margin-bottom: 22px; }
  .correo .carpeta { padding: 9px 12px; border-radius: 10px; display: flex; justify-content: space-between; } .correo .carpeta.on { background: #dbe6fe; color: #1d4ed8; font-weight: 600; }
  .correo .bandeja { position: absolute; left: 260px; top: 16px; bottom: 16px; width: 560px; background: #fff; border-radius: 20px; padding: 10px; }
  .correo .msg { padding: 16px 18px; border-radius: 14px; } .correo .msg.on { background: #eef3ff; } .correo .msg b { font-size: 16px; } .correo .msg small { float: right; color: #8a93a5; }
  .correo .msg div { font-size: 15px; margin-top: 3px; } .correo .msg p { margin: 4px 0 0; color: #8a93a5; font-size: 14px; white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
  .correo .lectura { position: absolute; left: 836px; right: 16px; top: 16px; bottom: 16px; background: #fff; border-radius: 20px; padding: 40px 54px; }
  .correo h1 { margin: 0 0 22px; font: 600 32px "Segoe UI Variable Display", "Segoe UI"; } .correo .de { display: flex; gap: 14px; align-items: center; margin-bottom: 30px; }
  .correo .de i { width: 50px; height: 50px; border-radius: 50%; background: linear-gradient(135deg, #34d399, #0ea5e9); display: grid; place-items: center; color: #fff; font: 700 17px "Segoe UI"; font-style: normal; }
  .correo .lectura p { font-size: 19px; line-height: 1.7; color: #384152; margin: 0 0 18px; }
  .correo .adjuntos { display: flex; gap: 14px; margin-top: 28px; } .correo .adjuntos div { border: 1px solid #e3e8f0; border-radius: 14px; padding: 14px 18px; font-size: 16px; }`,
      html: `
  <div class="lateral"><div class="nuevo">✎ Redactar</div>${[['Recibidos', '8'], ['Destacados', ''], ['Enviados', ''], ['Borradores', '1'], ['Archivados', ''], ['Papelera', '']]
    .map(([t, n], i) => `<div class="carpeta ${i ? '' : 'on'}"><span>${t}</span><span>${n}</span></div>`).join('')}</div>
  <div class="bandeja">${[['Pablo Ruiz', '09:41', 'Cena del sábado 🍕', '¡Hola, Sara! Al final somos ocho, así que he reservado…'], ['Tienda Verde', '08:15', 'Tu pedido está en camino', 'Llegará mañana entre las 10:00 y las 14:00…'],
      ['Mamá', 'Ayer', 'Fotos del viaje 📸', 'Por fin he pasado las fotos de Asturias…'], ['Gimnasio Activa', 'Ayer', 'Nuevos horarios de diciembre', 'A partir del lunes abrimos a las 7:00…'],
      ['Clínica Dental Sonrisa', 'Lun', 'Recordatorio de tu cita', 'Te esperamos el martes 16 a las 17:30…'], ['Banco Nova', 'Dom', 'Tu extracto de noviembre', 'Ya puedes consultar los movimientos de tu cuenta…']]
    .map(([d, h, a, p], i) => `<div class="msg ${i ? '' : 'on'}"><b>${d}</b><small>${h}</small><div>${a}</div><p>${p}</p></div>`).join('')}</div>
  <div class="lectura" data-z="lectura"><h1>Cena del sábado 🍕</h1>
    <div class="de"><i>PR</i><div><b>Pablo Ruiz</b><div style="color:#8a93a5;font-size:15px">para mí, Lucía, Marc y 5 más · hoy, 09:41</div></div></div>
    <p>¡Hola, Sara!</p>
    <p>Al final somos ocho, así que he reservado en Trattoria Luna, la de la plaza.<br>Quedamos <span data-z="frase1">el sábado a las 21:30 en la puerta</span>.</p>
    <p>Si alguien no puede venir, que <span data-z="frase2">me avise antes del jueves</span> para cambiar la reserva.<br>Pagamos a medias y luego hacemos cuentas por Bizum.</p>
    <p>¡Nos vemos!<br>Pablo</p>
    <div class="adjuntos" data-z="adjuntos"><div>📍 Trattoria Luna · Cómo llegar</div><div>🗓 Invitación.ics</div></div></div>`,
    },
  };

  // Rectángulo de un elemento en píxeles de la escena: suma sus posiciones hasta ella, sin contar transformaciones
  function rectangulo(escena, el) {
    let x = 0, y = 0;
    for (let e = el; e && e !== escena; e = e.offsetParent) { x += e.offsetLeft; y += e.offsetTop; }
    return { x1: x, y1: y, x2: x + el.offsetWidth, y2: y + el.offsetHeight };
  }
  const hex = rgb => '#' + rgb.match(/\d+/g).slice(0, 3).map(v => (+v).toString(16).padStart(2, '0')).join('');

  const puestos = new Set(), fondos = new Map();
  window.TrazoEscenas = {
    nombres: Object.keys(ESCENAS),
    // Pone la escena dentro de contenedor (que debe medir 1920×1080 y estar posicionado) y la devuelve
    montar(contenedor, nombre) {
      if (!puestos.has(nombre)) {
        document.head.insertAdjacentHTML('beforeend', `<style>${ESCENAS[nombre].css}</style>`);
        puestos.add(nombre);
      }
      const el = document.createElement('div');
      el.className = `escena-trazo ${nombre}`;
      el.style.cssText = 'position:absolute;left:0;top:0;width:1920px;height:1080px;overflow:hidden;font-family:"Segoe UI Variable Text","Segoe UI",sans-serif';
      el.innerHTML = ESCENAS[nombre].html;
      contenedor.appendChild(el);
      return el;
    },
    // Rectángulo { x1, y1, x2, y2 } de un elemento con data-z, en píxeles de la escena (sin transformaciones)
    caja(escena, nombre) {
      const el = escena.querySelector(`[data-z="${nombre}"]`);
      if (!el) throw new Error(`No hay ningún elemento data-z="${nombre}"`);
      return rectangulo(escena, el);
    },
    // Color de fondo bajo un punto (para la lupa del cuentagotas): el del elemento más interior con color liso.
    // Los degradados no cuentan, así que en ellos es aproximado
    colorEn(escena, [x, y]) {
      if (!fondos.has(escena)) {
        fondos.set(escena, [escena, ...escena.querySelectorAll('*')].map(el => [el, getComputedStyle(el).backgroundColor])
          .filter(([, c]) => c !== 'rgba(0, 0, 0, 0)').map(([el, c]) => [el === escena ? { x1: 0, y1: 0, x2: 1920, y2: 1080 } : rectangulo(escena, el), hex(c)]));
      }
      const dentro = fondos.get(escena).filter(([c]) => x >= c.x1 && x < c.x2 && y >= c.y1 && y < c.y2);
      return dentro[dentro.length - 1][1];
    },
    // Punto de la curva del gráfico de analítica: k de 0 (izquierda) a 1 (derecha), en píxeles de la escena
    puntoCurva(escena, k) {
      const c = TrazoEscenas.caja(escena, 'curva');
      const path = escena.querySelector('.curva path:last-of-type');
      const largo = path.getTotalLength();
      // Busca el punto de la curva con esa x (la curva siempre avanza hacia la derecha)
      let a = 0, b = largo;
      for (let i = 0; i < 30; i++) { const m = (a + b) / 2; if (path.getPointAtLength(m).x < k * 1000) a = m; else b = m; }
      const p = path.getPointAtLength(a);
      return [c.x1 + p.x / 1000 * (c.x2 - c.x1), c.y1 + p.y / 440 * (c.y2 - c.y1)];
    },
  };
})();
