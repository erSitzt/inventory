// Weihnachtsdeko im Dezember: Eine Lichterkette hängt an der Unterkante der Kopfleiste und schaukelt, wenn die Maus eine
// Birne berührt; dazu fällt leiser Schnee. Beides sind eigene Elemente am Ende von body, außerhalb des Blazor-DOM, und fängt
// keine Klicks ab (pointer-events: none). Die Berührung erkennt deshalb ein Listener am Dokument. Wer im System
// reduzierte Bewegung eingestellt hat, bekommt nur die leuchtende Kette, ohne Schnee, Funkeln und Schaukeln.
// Ein- und ausgeschaltet wird über MainLayout (Menü Darstellung).
window.inventoryChristmas = (function () {
    const colors = ['#ff4b4b', '#ffd23f', '#4cd964', '#38b2fa', '#ff79c6'];
    const reduced = window.matchMedia('(prefers-reduced-motion: reduce)');
    const spanWidth = 130;   // Abstand der Aufhängungen in px
    const sag = 6;           // so tief hängt der Draht in der Mitte durch
    const inset = 14;        // so weit oberhalb der Unterkante hängt der Draht in der Leiste; die Birnen ragen nur wenig darunter
    const perSpan = [0.2, 0.5, 0.8];

    let lights = null, snow = null, bar = null, top = 0, bulbs = [], flakes = [];
    let frame = 0, timer = 0, resizeTimer = 0, lastDraw = 0, lastX = null, width = 0, height = 0;

    function start() {
        if (lights)
            return;
        lights = document.createElement('div');
        lights.className = 'xmas-lights';
        lights.setAttribute('aria-hidden', 'true');
        document.body.appendChild(lights);
        if (!reduced.matches) {
            snow = document.createElement('canvas');
            snow.className = 'xmas-snow';
            snow.setAttribute('aria-hidden', 'true');
            document.body.appendChild(snow);
        }
        layout();
        // Die Leiste kann Blazor neu erzeugen (Neuverbindung, Seite ohne Leiste); einmal je Sekunde nachsehen reicht.
        timer = setInterval(follow, 1000);
        window.addEventListener('resize', onResize);
        document.addEventListener('pointermove', onPointer, { passive: true });
        reduced.addEventListener('change', restart);
        if (snow)
            frame = requestAnimationFrame(tick);
    }

    function stop() {
        if (!lights)
            return;
        clearInterval(timer);
        clearTimeout(resizeTimer);
        cancelAnimationFrame(frame);
        window.removeEventListener('resize', onResize);
        document.removeEventListener('pointermove', onPointer);
        reduced.removeEventListener('change', restart);
        lights.remove();
        if (snow)
            snow.remove();
        lights = snow = bar = null;
        bulbs = [];
        flakes = [];
    }

    // Ändert jemand die Einstellung für reduzierte Bewegung bei offener Seite, alles nach der neuen Einstellung neu aufbauen.
    function restart() {
        stop();
        start();
    }

    // Die Kette hängt an der Unterkante der Kopfleiste; ohne Leiste ist sie ausgeblendet.
    function follow() {
        const current = document.querySelector('.mud-appbar');
        const y = current ? Math.round(current.getBoundingClientRect().bottom) - inset : 0;
        if (current === bar && y === top)
            return;
        bar = current;
        top = y;
        lights.style.display = bar ? '' : 'none';
        lights.style.top = top + 'px';
    }

    // Draht als Bögen zwischen den Aufhängungen, je Bogen drei Birnen in wechselnden Farben.
    function layout() {
        follow();
        width = document.documentElement.clientWidth;
        height = window.innerHeight;
        const spans = Math.max(2, Math.round(width / spanWidth));
        const span = width / spans;
        const ns = 'http://www.w3.org/2000/svg';
        const svg = document.createElementNS(ns, 'svg');
        svg.setAttribute('class', 'xmas-wire');
        svg.setAttribute('width', width);
        svg.setAttribute('height', 2 * sag + 4);
        const path = document.createElementNS(ns, 'path');
        let d = '';
        lights.textContent = '';
        bulbs = [];
        for (let i = 0; i < spans; i++) {
            const x0 = i * span, mid = x0 + span / 2, x1 = x0 + span;
            d += `M${x0} 1 Q${mid} ${1 + 2 * sag} ${x1} 1 `;
            for (const t of perSpan) {
                // Punkt auf dem Bogen (quadratische Bézierkurve); die Birne hängt senkrecht darunter.
                const x = (1 - t) * (1 - t) * x0 + 2 * (1 - t) * t * mid + t * t * x1;
                const y = (1 - t) * (1 - t) * 1 + 2 * (1 - t) * t * (1 + 2 * sag) + t * t * 1;
                const el = document.createElement('span');
                el.className = 'xmas-bulb';
                el.style.left = (x - 4) + 'px';
                el.style.top = (y - 1) + 'px';
                el.style.setProperty('--c', colors[bulbs.length % colors.length]);
                el.style.setProperty('--d', (-Math.random() * 3).toFixed(2) + 's');
                el.addEventListener('animationend', e => { if (e.animationName === 'xmas-swing') el.classList.remove('swing'); });
                lights.appendChild(el);
                bulbs.push({ el, x, y });
            }
        }
        path.setAttribute('d', d);
        svg.appendChild(path);
        lights.insertBefore(svg, lights.firstChild);
        if (snow)
            sizeSnow();
    }

    function onResize() {
        clearTimeout(resizeTimer);
        resizeTimer = setTimeout(layout, 150);
    }

    // Berührt die Maus eine Birne, schaukelt sie in Bewegungsrichtung, die Nachbarn schwächer mit.
    function onPointer(e) {
        const dx = lastX === null ? 0 : e.clientX - lastX;
        lastX = e.clientX;
        if (!bar || reduced.matches)
            return;
        const y = e.clientY - top;
        if (y < -4 || y > 2 * sag + 22)
            return;
        bulbs.forEach((b, i) => {
            if (Math.abs(e.clientX - b.x) < 9 && y > b.y - 4 && y < b.y + 18) {
                const dir = dx < 0 ? -1 : 1;
                swing(b, dir);
                if (bulbs[i - 1]) swing(bulbs[i - 1], dir * 0.4);
                if (bulbs[i + 1]) swing(bulbs[i + 1], dir * 0.4);
            }
        });
    }

    function swing(b, strength) {
        if (b.el.classList.contains('swing'))
            return;
        b.el.style.setProperty('--s', strength);
        b.el.classList.add('swing');
    }

    // Schnee: wenige Flocken auf einer Leinwand über der Seite, gut 30 Bilder je Sekunde reichen für langsamen Fall.
    function sizeSnow() {
        const ratio = window.devicePixelRatio || 1;
        snow.width = Math.round(width * ratio);
        snow.height = Math.round(height * ratio);
        snow.style.width = width + 'px';
        snow.style.height = height + 'px';
        snow.getContext('2d').setTransform(ratio, 0, 0, ratio, 0, 0);
        const count = Math.min(70, Math.round(width * height / 20000));
        while (flakes.length < count)
            flakes.push(flake(Math.random() * height));
        flakes.length = count;
    }

    function flake(y) {
        const r = 1 + Math.random() * 1.8;
        return { x: Math.random() * width, y, r, v: 12 + r * 12 + Math.random() * 8, sway: 6 + Math.random() * 14, phase: Math.random() * 6.3, freq: 0.4 + Math.random() * 0.8 };
    }

    function tick(now) {
        frame = requestAnimationFrame(tick);
        if (now - lastDraw < 30)
            return;
        const dt = Math.min(100, now - lastDraw) / 1000;
        lastDraw = now;
        const ctx = snow.getContext('2d');
        ctx.clearRect(0, 0, width, height);
        const t = now / 1000;
        for (const f of flakes) {
            f.y += f.v * dt;
            f.x += Math.sin(t * f.freq + f.phase) * f.sway * dt;
            if (f.y - f.r > height)
                Object.assign(f, flake(-f.r));
        }
        // Ein blaugrauer Rand macht die Flocken auf hellem Grund sichtbar, im Dunkeln fällt er kaum auf.
        ctx.beginPath();
        for (const f of flakes) { ctx.moveTo(f.x + f.r + 0.8, f.y); ctx.arc(f.x, f.y, f.r + 0.8, 0, 2 * Math.PI); }
        ctx.fillStyle = 'rgba(110, 140, 180, 0.35)';
        ctx.fill();
        ctx.beginPath();
        for (const f of flakes) { ctx.moveTo(f.x + f.r, f.y); ctx.arc(f.x, f.y, f.r, 0, 2 * Math.PI); }
        ctx.fillStyle = 'rgba(255, 255, 255, 0.9)';
        ctx.fill();
    }

    return { start, stop };
})();
