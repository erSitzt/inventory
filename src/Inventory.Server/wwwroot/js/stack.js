// Stacking-Kabel in der Port-Ansicht (CablingPortsView): Linien von Anschluss zu Anschluss über den gezeichneten Mitgliedern. Die Lagen
// misst das Skript an den Kacheln, weil deren Größe aus dem CSS kommt, und zeichnet bei jeder Größenänderung neu. Benachbarte Mitglieder
// verbindet eine Linie durch den Spalt dazwischen; weiter entfernte (das Kabel, das den Ring schließt) eine Linie außen rechts herum.
window.inventoryStack = (() => {
    const svgNs = 'http://www.w3.org/2000/svg';
    const views = new WeakMap();

    /** Zeichnet die Linien in die Ebene; lines: [{ rear, from, to, state: up|down|disputed, title }], Anschlüsse über data-end. */
    function draw(panels, layer, lines) {
        let view = views.get(panels);
        if (!view) {
            view = { panels, layer, lines: [] };
            view.observer = new ResizeObserver(() => render(view));
            view.observer.observe(panels);
            views.set(panels, view);
        }
        view.layer = layer;
        view.lines = lines || [];
        render(view);
    }

    function clear(panels) {
        const view = panels && views.get(panels);
        if (!view) return;
        view.observer.disconnect();
        view.layer.replaceChildren();
        views.delete(panels);
    }

    function render({ panels, layer, lines }) {
        layer.replaceChildren();
        if (!lines.length || !panels.isConnected) return;
        const origin = panels.getBoundingClientRect();
        const box = element => {
            const r = element.getBoundingClientRect();
            return { left: r.left - origin.left, right: r.right - origin.left, top: r.top - origin.top, bottom: r.bottom - origin.top, x: (r.left + r.right) / 2 - origin.left };
        };
        const faces = [...panels.querySelectorAll(':scope > .cp-faces')];
        if (!faces.length) return;
        const frames = faces.map(box);
        const labels = faces.map(face => face.previousElementSibling?.classList.contains('cp-block-label') ? box(face.previousElementSibling) : null);
        const right = Math.max(...frames.map(f => f.right));
        const find = (side, key) => panels.querySelector(`${side === 'rear' ? '.cp-face.rear' : '.cp-face:not(.rear)'} [data-end="${CSS.escape(key)}"]`);

        const cables = [];
        for (const line of lines) {
            const side = line.rear ? 'rear' : 'front';
            const a = find(side, line.from), b = find(side, line.to);
            if (!a || !b) continue;
            let i = faces.indexOf(a.closest('.cp-faces')), j = faces.indexOf(b.closest('.cp-faces'));
            if (i < 0 || j < 0 || i === j) continue;
            let [pa, pb] = [box(a), box(b)];
            if (i > j) [i, j, pa, pb] = [j, i, pb, pa];
            cables.push({ line, side, i, j, pa, pb, next: j === i + 1 });
        }
        // Erst die Kabel zwischen Nachbarn: Jedes bekommt im Spalt unter seinem oberen Mitglied eine eigene Höhe. Die übrigen laufen über
        // dem oberen Mitglied hinaus, rechts außen in je eigener Bahn hinunter und unter dem unteren Mitglied zurück.
        cables.sort((x, y) => (y.next - x.next) || (x.i - y.i));
        const gap = new Map();
        const take = index => { const n = gap.get(index) || 0; gap.set(index, n + 1); return n; };
        let lane = 0;
        const svg = document.createElementNS(svgNs, 'svg');
        svg.setAttribute('width', Math.ceil(Math.max(panels.scrollWidth, right + 40)));
        svg.setAttribute('height', Math.ceil(panels.scrollHeight + 8));
        const groups = { front: group('front'), rear: group('rear') };
        for (const c of cables) {
            let points;
            if (c.next) {
                const y = frames[c.i].bottom + 5 + take(c.i) * 4;
                points = [[c.pa.x, c.pa.bottom], [c.pa.x, y], [c.pb.x, y], [c.pb.x, c.pb.top]];
            } else {
                const x = right + 8 + lane * 7;
                const top = (labels[c.i] || frames[c.i]).top - 4 - lane * 4;
                const bottom = frames[c.j].bottom + 5 + take(c.j) * 4;
                lane++;
                points = [[c.pa.x, c.pa.top], [c.pa.x, top], [x, top], [x, bottom], [c.pb.x, bottom], [c.pb.x, c.pb.bottom]];
            }
            const d = 'M' + points.map(([x, y]) => `${Math.round(x * 2) / 2} ${Math.round(y * 2) / 2}`).join(' L');
            groups[c.side].append(path(d, 'halo'), path(d, c.line.state, c.line.title));
        }
        svg.append(groups.front, groups.rear);
        layer.append(svg);
    }

    function group(side) {
        const g = document.createElementNS(svgNs, 'g');
        g.setAttribute('class', side);
        return g;
    }

    function path(d, css, title) {
        const p = document.createElementNS(svgNs, 'path');
        p.setAttribute('d', d);
        p.setAttribute('class', css);
        if (title) {
            const t = document.createElementNS(svgNs, 'title');
            t.textContent = title;
            p.append(t);
        }
        return p;
    }

    return { draw, clear };
})();
