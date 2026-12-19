// La interfaz de captura de Trazo dibujada en HTML/SVG, igual que la pinta el programa: la zona elegida, lo que se
// dibuja encima, el marco y los tiradores de lo seleccionado, la barra de herramientas, la barra del elemento,
// la lupa del cuentagotas y la tarjeta del texto leído. La usan las capturas del README y el vídeo.
// Los iconos de las barras los dibuja el propio Trazo (iconos-trazo.ps1); TrazoUI.iconos dice dónde están.
(() => {
  const ROJO = '#e61e1e';
  const clamp = (v, a, b) => Math.min(b, Math.max(a, v));
  // Números al azar pero siempre los mismos
  const azar = n => { const x = Math.sin(n * 127.1 + 311.7) * 43758.5453; return x - Math.floor(x); };

  const UI = { iconos: '', ROJO, azar };

  // ─── Barras ────────────────────────────────────────────────────────────────────────────────
  // [icono, con desplegable] o '|' para un separador
  UI.DISPOSICION = [['rect'], ['elipse'], ['flecha', 1], ['linea'], ['subrayador', 1], ['texto', 1], '|',
                    ['pixelar'], ['cuentagotas'], ['ocr'], '|', ['copiar'], ['guardar'], ['deshacer'], ['cerrar'], ['mas']];
  // Barra del elemento seleccionado: solo lo que se puede cambiar de ese elemento
  UI.OBJETO = {
    caja: [['borde'], ['relleno'], ['grosor', 1], '|', ['duplicar'], ['borrar']],
    flecha: [['borde'], ['grosor', 1], '|', ['duplicar'], ['borrar']],
    pintada: [['borde'], ['grosor', 1], ['pintarflecha'], '|', ['duplicar'], ['borrar']],
    subrayado: [['colorsubrayador'], ['grosor', 1], '|', ['duplicar'], ['borrar']],
    pixelado: [['duplicar'], ['borrar']],
    texto: [['borde'], ['relleno'], ['texto', 1]],   // mientras se escribe no se duplica ni se borra
  };
  UI.icono = nombre => `${UI.iconos}${nombre}.png`;
  const botonHtml = ([n, desplegable]) => `<div class="boton ${desplegable ? 'desplegable' : ''}" data-h="${n}"><img src="${UI.icono(n)}"></div>`;
  UI.botonesHtml = botones => botones.map(b => b === '|' ? '<div class="separador"></div>' : botonHtml(b)).join('');
  UI.barraHtml = () => `<div class="pastilla">${botonHtml(['guias'])}</div><div class="pastilla">${UI.botonesHtml(UI.DISPOSICION)}</div>`;
  UI.objetoHtml = tipo => `<div class="pastilla">${UI.botonesHtml(UI.OBJETO[tipo])}</div>`;

  // Marca la herramienta activa. El botón de las flechas enseña la última usada: la flecha o la pintada a mano
  UI.activar = (barra, activa) => {
    barra.querySelectorAll('[data-h]').forEach(b => b.classList.toggle('activo', b.dataset.h === activa ||
                                                                          (b.dataset.h === 'flecha' && activa === 'pintarflecha')));
    const flecha = barra.querySelector('[data-h="flecha"] img');
    if (flecha) flecha.src = UI.icono(activa === 'pintarflecha' ? 'pintarflecha' : 'flecha');
  };

  // Medidas fijas de la barra del elemento (ver .barra-objeto en UI.CSS): 5 px de margen, botones de 28 o 34 px
  // con 1 px a cada lado, separadores de 9
  const anchoBoton = b => b === '|' ? 9 : (b[1] ? 34 : 28) + 2;
  UI.ALTO_BARRA = 40;
  UI.ALTO_OBJETO = 34;
  function medirObjeto(botones) {
    let x = 5;
    const centros = {};
    for (const b of botones) { if (b !== '|') centros[b[0]] = x + anchoBoton(b) / 2; x += anchoBoton(b); }
    return { ancho: x + 3, centros };
  }
  // Encima del elemento y centrada en él; debajo si no cabe arriba
  UI.sitioObjeto = (caja, tipo) => {
    const { ancho, centros } = medirObjeto(UI.OBJETO[tipo]), cx = (caja.x1 + caja.x2) / 2;
    const x = clamp(cx - ancho / 2, 0, 1920 - ancho);
    let y = caja.y1 - 6 - UI.ALTO_OBJETO;
    if (y < 0) y = caja.y2 + 6;
    return { x, y, ancho, centro: nombre => [x + centros[nombre], y + UI.ALTO_OBJETO / 2] };
  };
  // La barra de herramientas sale bajo la zona, alineada a su derecha (o encima si no cabe)
  UI.sitioBarra = (zona, ancho) => ({ x: Math.max(0, zona.x2 - ancho), y: zona.y2 + 12 + UI.ALTO_BARRA < 1080 ? zona.y2 + 12 : zona.y1 - 12 - UI.ALTO_BARRA });

  // ─── Lo que se dibuja (SVG en coordenadas de una pantalla de 1920×1080) ─────────────────────
  UI.marcoDe = ({ x1, y1, x2, y2 }, grosor) => { const m = Math.ceil(grosor / 2) + 2; return { x1: x1 - m, y1: y1 - m, x2: x2 + m, y2: y2 + m }; };
  UI.inflar = ({ x1, y1, x2, y2 }, m) => ({ x1: x1 - m, y1: y1 - m, x2: x2 + m, y2: y2 + m });
  UI.cajaDe = (a, b, margen = 0) => ({ x1: Math.min(a[0], b[0]) - margen, y1: Math.min(a[1], b[1]) - margen,
                                       x2: Math.max(a[0], b[0]) + margen, y2: Math.max(a[1], b[1]) + margen });
  UI.union = (...cs) => ({ x1: Math.min(...cs.map(c => c.x1)), y1: Math.min(...cs.map(c => c.y1)),
                           x2: Math.max(...cs.map(c => c.x2)), y2: Math.max(...cs.map(c => c.y2)) });
  // Recorrido de una flecha pintada a mano y enderezada: tramos rectos entre los vértices, con un punto cada
  // paso px y las esquinas redondeadas con una curva de radio px
  UI.recorrido = (vertices, radio = 16, paso = 6) => {
    const pts = [], hacia = (a, b, d) => { const l = Math.hypot(b[0] - a[0], b[1] - a[1]); return [a[0] + (b[0] - a[0]) / l * d, a[1] + (b[1] - a[1]) / l * d]; };
    const tramo = (a, b) => {
      const n = Math.max(1, Math.round(Math.hypot(b[0] - a[0], b[1] - a[1]) / paso));
      for (let i = 0; i < n; i++) pts.push([a[0] + (b[0] - a[0]) * i / n, a[1] + (b[1] - a[1]) * i / n]);
    };
    let desde = vertices[0];
    for (let i = 1; i < vertices.length - 1; i++) {
      const v = vertices[i], p = hacia(v, vertices[i - 1], radio), q = hacia(v, vertices[i + 1], radio);
      tramo(desde, p);
      for (let k = 0; k < 1; k += .125) {   // curva de Bézier con el vértice como control
        pts.push([(1 - k) ** 2 * p[0] + 2 * (1 - k) * k * v[0] + k * k * q[0], (1 - k) ** 2 * p[1] + 2 * (1 - k) * k * v[1] + k * k * q[1]]);
      }
      desde = q;
    }
    tramo(desde, vertices[vertices.length - 1]);
    pts.push(vertices[vertices.length - 1]);
    return pts;
  };
  // Caja de un texto de UI.texto, con los 4 px de margen de Trazo
  const medidor = document.createElement('canvas').getContext('2d');
  medidor.font = '700 40px Arial';
  UI.cajaTexto = (x, y, t) => ({ x1: x - 4, y1: y - 40, x2: x + Math.max(16, medidor.measureText(t).width) + 4, y2: y + 12 });

  UI.svg = {
    oscurecer: (zona, k = 1) => `<path fill-rule="evenodd" fill="rgba(0,0,0,${.5 * k})" d="M0 0H1920V1080H0Z${zona ?
        `M${zona.x1} ${zona.y1}V${zona.y2}H${zona.x2}V${zona.y1}Z` : ''}"/>`,
    // Borde gris con las esquinas curvas y una escuadra blanca en cada esquina
    zona({ x1, y1, x2, y2 }) {
      const L = 16, R = 4;
      const escuadras = [[x1, y1, 1, 1], [x2, y1, -1, 1], [x2, y2, -1, -1], [x1, y2, 1, -1]].map(([x, y, sx, sy]) =>
        `M${x} ${y + sy * L}V${y + sy * R}Q${x} ${y} ${x + sx * R} ${y}H${x + sx * L}`).join('');
      return `<rect x="${x1}" y="${y1}" width="${x2 - x1}" height="${y2 - y1}" rx="${R}" fill="none" stroke="#55555a" stroke-width="1"/>
        <path d="${escuadras}" fill="none" stroke="rgba(0,0,0,.25)" stroke-width="5" stroke-linecap="round" stroke-linejoin="round"/>
        <path d="${escuadras}" fill="none" stroke="rgba(255,255,255,.92)" stroke-width="3" stroke-linecap="round" stroke-linejoin="round"/>`;
    },
    rect: ({ x1, y1, x2, y2 }, color = ROJO, grosor = 4) => `<rect x="${Math.min(x1, x2)}" y="${Math.min(y1, y2)}" width="${Math.abs(x2 - x1)}"
        height="${Math.abs(y2 - y1)}" fill="none" stroke="${color}" stroke-width="${grosor}"/>`,
    // Marco de lo seleccionado: línea discontinua blanca con sombra suave; t hace avanzar la línea (8 px por segundo)
    marco({ x1, y1, x2, y2 }, t = 0) {
      const forma = `x="${x1}" y="${y1}" width="${x2 - x1}" height="${y2 - y1}" rx="4" fill="none" stroke-dasharray="4 3"
                     stroke-dashoffset="${-(t * 8) % 7}"`;
      return `<rect ${forma} stroke="rgba(0,0,0,.11)" stroke-width="4"/><rect ${forma} stroke="rgba(0,0,0,.24)" stroke-width="2.5"/>
              <rect ${forma} stroke="#fff" stroke-width="1.2"/>`;
    },
    // Cuadraditos blancos de los tiradores
    tiradores: puntos => puntos.map(([x, y]) =>
      `<rect x="${x - 5}" y="${y - 5}" width="10" height="10" rx="3" fill="rgba(0,0,0,.18)"/>
       <rect x="${x - 3}" y="${y - 3}" width="6" height="6" rx="1.5" fill="#fff"/>`).join(''),
    // Rectángulo, elipse o pixelado seleccionado: marco algo por fuera del trazo y tiradores en las esquinas
    cajaSeleccionada(c, grosor = 4, t = 0) {
      const m = UI.marcoDe(c, grosor);
      return UI.svg.marco(m, t) + UI.svg.tiradores([[m.x1, m.y1], [m.x2, m.y1], [m.x2, m.y2], [m.x1, m.y2]]);
    },
    // Texto que se escribe: marco justo alrededor y tiradores en el centro de los lados (solo cambia el ancho)
    textoSeleccionado(c, t = 0) {
      const m = UI.marcoDe(c, 0), my = (m.y1 + m.y2) / 2;
      return UI.svg.marco(m, t) + UI.svg.tiradores([[m.x1, my], [m.x2, my]]);
    },
    // Línea (o recorrido) con punta de flecha en el último punto
    flecha(puntos, ancho = 4.5, color = ROJO) {
      if (puntos.length < 2) return '';
      const L = 22, A = .45, dentro = L * Math.cos(A) * .6;
      const b = puntos[puntos.length - 1];
      // La línea acaba dentro de la punta: si llegase al vértice, su remate redondo asomaría como un punto.
      // Los puntos que caen dentro de la punta se descartan; la dirección sale del último que queda
      const fuera = puntos.filter(p => Math.hypot(p[0] - b[0], p[1] - b[1]) > dentro);
      const a = fuera[fuera.length - 1] ?? puntos[0];
      const ang = Math.atan2(b[1] - a[1], b[0] - a[0]);
      const p1 = [b[0] - L * Math.cos(ang - A), b[1] - L * Math.sin(ang - A)], p2 = [b[0] - L * Math.cos(ang + A), b[1] - L * Math.sin(ang + A)];
      const linea = [...fuera, [b[0] - dentro * Math.cos(ang), b[1] - dentro * Math.sin(ang)]];
      return `<polyline points="${linea.map(p => p.join(',')).join(' ')}" fill="none" stroke="${color}" stroke-width="${ancho}"
                stroke-linecap="round" stroke-linejoin="round"/>
              <path d="M${b[0]} ${b[1]}L${p1[0]} ${p1[1]}L${p2[0]} ${p2[1]}Z" fill="${color}" stroke="${color}" stroke-width="2" stroke-linejoin="round"/>`;
    },
    texto: (x, y, t, cursor = false, color = ROJO) =>
      `<text x="${x}" y="${y}" font-family="Arial" font-weight="700" font-size="40" fill="${color}">${t}${cursor ? '|' : ''}</text>`,
    // Pixelado: bloques de 14 px que mezclan fondo y tinta donde había texto (lineas: cajas del texto tapado)
    pixelado(zona, lineas, fondo, tinta, hasta = zona) {
      const [f, t] = [fondo, tinta].map(c => [1, 3, 5].map(i => parseInt(c.slice(i, i + 2), 16)));
      let s = '';
      for (let bx = zona.x1; bx < zona.x2; bx += 14) for (let by = zona.y1; by < zona.y2; by += 14) {
        if (bx > hasta.x2 || by > hasta.y2) continue;
        const centro = [bx + 7, by + 7];
        const tapa = lineas.some(l => centro[0] >= l.x1 && centro[0] <= l.x2 + 6 && centro[1] >= l.y1 - 4 && centro[1] <= l.y2 + 4);
        const k = tapa ? .25 + azar(bx * 3 + by) * .45 : azar(bx * 7 + by) * .06;
        const c = f.map((v, i) => Math.round(v + (t[i] - v) * k));
        s += `<rect x="${bx}" y="${by}" width="${Math.min(14, zona.x2 - bx)}" height="${Math.min(14, zona.y2 - by)}" fill="rgb(${c})"/>`;
      }
      return s;
    },
    // Trazo del subrayador entre dos puntos de una línea de texto, translúcido y con los extremos redondeados
    subrayado: (x1, x2, y, alto, color) => `<rect x="${x1 - 9}" y="${y - alto / 2}" width="${x2 - x1 + 18}" height="${alto}" rx="${alto / 4}"
        fill="${color}" style="mix-blend-mode:multiply"/>`,
  };

  // ─── Lupa del cuentagotas y tarjeta del texto leído (HTML) ──────────────────────────────────
  // 15 píxeles alrededor del punto, ampliados ×8, con el píxel central recuadrado y su color debajo. Lo de dentro es
  // una copia de la escena ampliada: se ve nítida, como los píxeles grandes de Trazo
  UI.lupa = (escena, punto, color) => {
    const lupa = document.createElement('div');
    lupa.className = 'lupa-trazo';
    lupa.innerHTML = '<div class="vista"></div><div class="centro"></div><div class="color"></div>';
    const copia = escena.cloneNode(true);
    copia.style.transformOrigin = '0 0';
    lupa.firstChild.appendChild(copia);
    UI.moverLupa(lupa, punto, color);
    return lupa;
  };
  // La lleva a otro punto (la lupa sigue al ratón)
  UI.moverLupa = (lupa, [px, py], color) => {
    Object.assign(lupa.style, { left: `${px + 22}px`, top: `${py + 22}px` });
    lupa.firstChild.firstChild.style.transform = `scale(8) translate(${-(px - 7.5)}px, ${-(py - 7.5)}px)`;
    lupa.lastChild.textContent = color.toUpperCase();
  };
  // hasta: cuántos caracteres se ven (la tarjeta se va escribiendo en el vídeo)
  UI.tarjetaOcr = (lineas, hasta = Infinity) => {
    const total = lineas.join('').length;
    let quedan = hasta;
    const vistas = lineas.map(t => { const v = t.slice(0, Math.max(0, quedan)); quedan -= t.length; return v; });
    // Sin espacios entre las líneas: la tarjeta usa white-space: pre
    return `<div class="ok">✓ Texto copiado al portapapeles</div>${vistas.map(t => `<div>${t || '&nbsp;'}</div>`).join('')}<div class="pie">${lineas.length} líneas · ${total} caracteres · Esc para ocultar</div>`;
  };

  UI.CSS = `
  .barra-trazo { position: absolute; display: flex; gap: 8px; transform-origin: 100% 0; }
  .barra-trazo .pastilla { display: flex; align-items: center; padding: 6px 6px 6px 8px; border-radius: 12px; background: rgba(18, 18, 20, .8);
              backdrop-filter: blur(14px); box-shadow: inset 0 0 0 1px rgba(255,255,255,.27), 0 10px 26px rgba(0,0,0,.3); }
  .barra-trazo .boton { height: 28px; padding: 4px; margin: 0 1px; box-sizing: border-box; border-radius: 6px; display: flex; align-items: center; }
  .barra-trazo .boton img { width: 20px; height: 20px; display: block; }   /* medidas fijas: la barra se coloca antes de que carguen */
  .barra-trazo .boton img[src$="mas.png"] { width: 8px; }
  .barra-trazo .boton.activo { background: rgba(255, 255, 255, .235); }
  .barra-trazo .boton.desplegable { padding-right: 2px; }
  .barra-trazo .boton.desplegable::after { content: ""; margin-left: 2px; border: 3px solid transparent; border-top: 4px solid #f0f0f0; border-bottom: 0; }
  .barra-trazo .separador { width: 9px; height: 28px; display: flex; align-items: center; justify-content: center; }
  .barra-trazo .separador::after { content: ""; width: 1px; height: 14px; background: rgba(255, 255, 255, .27); }
  .barra-objeto { transform-origin: 50% 100%; }
  .barra-objeto .pastilla { padding: 3px 3px 3px 5px; border-radius: 10px; }
  .barra-objeto .boton { width: 28px; }
  .barra-objeto .boton.desplegable { width: 34px; }
  .tarjeta-trazo { position: absolute; box-sizing: border-box; padding: 18px 22px; border-radius: 14px; font: 400 19px/1.55 "JetBrains Mono", monospace; font-variant-ligatures: none;
                   background: rgba(28, 28, 30, .95); color: #f0f0f0; box-shadow: 0 0 0 1px rgba(255,255,255,.27), 0 20px 50px rgba(0,0,0,.35); white-space: pre; }
  .tarjeta-trazo .ok { color: #5ac878; font-weight: 600; }
  .tarjeta-trazo .pie { color: #8c8c92; font-size: 15px; margin-top: 10px; }
  .lupa-trazo { position: absolute; width: 120px; border-radius: 8px; overflow: hidden; background: #000; box-shadow: 0 0 0 1px rgba(255,255,255,.35); }
  .lupa-trazo .vista { position: relative; width: 120px; height: 120px; overflow: hidden; }
  .lupa-trazo .vista > * { position: absolute; left: 0; top: 0; }
  .lupa-trazo .centro { position: absolute; left: 56px; top: 56px; width: 8px; height: 8px; box-sizing: border-box; border: 1px solid #fff; }
  .lupa-trazo .color { height: 30px; display: grid; place-items: center; color: #fff; font: 15px "JetBrains Mono", monospace; }`;

  window.TrazoUI = UI;
})();
