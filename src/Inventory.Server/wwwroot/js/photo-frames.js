// Rahmen auf einem Foto richten. Gezogen wird nur im Browser; der Server erfährt die Stelle erst beim Loslassen.
window.photoFrames = (() => {
    const active = new WeakMap();
    const steps = { ArrowLeft: [-1, 0], ArrowRight: [1, 0], ArrowUp: [0, -1], ArrowDown: [0, 1] };

    function stop(stage) {
        active.get(stage)?.abort();
        active.delete(stage);
    }

    function start(stage, server, scale, min) {
        stop(stage);
        const control = new AbortController();
        const listen = (target, name, handler) => target.addEventListener(name, handler, { signal: control.signal });
        active.set(stage, control);

        const read = box => {
            const s = box.style, n = v => Math.round(parseFloat(v) * scale / 100);
            const [left, top] = [n(s.left), n(s.top)];
            return [left, top, left + n(s.width), top + n(s.height)];
        };
        const show = (box, [l, t, r, b]) => {
            const p = v => v * 100 / scale + '%';
            Object.assign(box.style, { left: p(l), top: p(t), width: p(r - l), height: p(b - t) });
        };
        const clamp = (value, low, high) => Math.min(Math.max(value, low), high);
        const move = ([l, t, r, b], x, y) => {
            x = clamp(x, -l, scale - r);
            y = clamp(y, -t, scale - b);
            return [l + x, t + y, r + x, b + y];
        };
        const resize = ([l, t, r, b], grip, x, y) => [
            grip.includes('w') ? clamp(l + x, 0, r - min) : l,
            grip.includes('n') ? clamp(t + y, 0, b - min) : t,
            grip.includes('e') ? clamp(r + x, l + min, scale) : r,
            grip.includes('s') ? clamp(b + y, t + min, scale) : b];
        const send = (box, place) => server.invokeMethodAsync('Moved', Number(box.dataset.index), ...place);

        let drag = null;
        listen(stage, 'pointerdown', e => {
            const box = e.target.closest('.photo-box');
            if (!box || e.button !== 0 || drag) return;
            // Festgehalten am Bild, nicht am Rahmen: Der Server zeichnet ihn vielleicht neu, während noch gezogen wird.
            stage.setPointerCapture(e.pointerId);
            box.focus();
            drag = { id: e.pointerId, box, grip: e.target.dataset.grip, from: read(box), x: e.clientX, y: e.clientY, place: null };
        });
        listen(stage, 'pointermove', e => {
            if (drag?.id !== e.pointerId) return;
            const area = stage.getBoundingClientRect();
            const x = Math.round((e.clientX - drag.x) * scale / area.width), y = Math.round((e.clientY - drag.y) * scale / area.height);
            if (!drag.place && !x && !y) return;
            drag.place = drag.grip ? resize(drag.from, drag.grip, x, y) : move(drag.from, x, y);
            show(drag.box, drag.place);
        });
        listen(stage, 'pointerup', e => {
            if (drag?.id !== e.pointerId) return;
            const { box, place } = drag;
            drag = null;
            if (place) send(box, place);
            // Mit dem festgehaltenen Zeiger ginge der Klick an das Bild statt an den Rahmen.
            box.click();
        });
        listen(stage, 'pointercancel', e => {
            if (drag?.id !== e.pointerId) return;
            show(drag.box, drag.from);
            drag = null;
        });
        listen(stage, 'keydown', e => {
            const box = e.target.closest('.photo-box'), step = steps[e.key];
            if (!box || !step) return;
            e.preventDefault();
            const [x, y] = step.map(v => v * 5);
            const place = e.shiftKey ? resize(read(box), 'se', x, y) : move(read(box), x, y);
            show(box, place);
            send(box, place);
        });
        // Beim Richten öffnet ein Klick auf das Bild nicht das große Foto.
        listen(stage, 'click', e => { if (e.target.closest('a')) e.preventDefault(); });
        listen(stage, 'dragstart', e => e.preventDefault());
    }

    function reveal(stage) {
        const smooth = !matchMedia('(prefers-reduced-motion: reduce)').matches;
        stage.scrollIntoView({ block: 'nearest', behavior: smooth ? 'smooth' : 'auto' });
    }

    return { start, stop, reveal };
})();
