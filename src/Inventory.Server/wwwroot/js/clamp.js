// Gekürzte Texte (ClampedText): beim Überfahren erscheint der volle Text als Tooltip, aber nur, wenn der Text gerade
// wirklich abgeschnitten ist. Das entscheidet das gezeichnete Element (Zeichenbreite, Spaltenbreite, Fenstergröße),
// nicht eine Zeichenzahl. Alles im Browser: keine Server-Aufrufe je Zelle. Der Tooltip hängt am body (fest
// positioniert), damit ihn keine Tabelle mit overflow abschneidet, und sieht aus wie die MudBlazor-Tooltips.
(() => {
    let tip = null, timer = 0, current = null;

    const hide = () => {
        clearTimeout(timer);
        timer = 0;
        current = null;
        tip?.remove();
        tip = null;
    };

    const show = el => {
        tip = document.createElement('div');
        tip.className = 'mud-tooltip mud-tooltip-default clamped-text-tip';
        tip.setAttribute('role', 'tooltip');
        tip.textContent = el.textContent.trim();
        document.body.appendChild(tip);
        const box = el.getBoundingClientRect(), size = tip.getBoundingClientRect();
        let top = box.bottom + 6;
        if (top + size.height > window.innerHeight - 8)
            top = Math.max(8, box.top - size.height - 6);
        const left = Math.max(8, Math.min(box.left, window.innerWidth - size.width - 8));
        tip.style.top = `${top}px`;
        tip.style.left = `${left}px`;
    };

    document.addEventListener('mouseover', e => {
        const el = e.target instanceof Element ? e.target.closest('.clamped-text') : null;
        if (el === current)
            return;
        hide();
        if (!el || el.scrollHeight <= el.clientHeight + 1)
            return;
        current = el;
        timer = setTimeout(() => {
            timer = 0;
            if (current === el && el.isConnected)
                show(el);
        }, 300);
    });
    // Verlässt der Zeiger das Element, ohne ein anderes zu betreten (etwa aus dem Fenster hinaus), kommt kein mouseover.
    document.addEventListener('mouseout', e => {
        if (current && e.target instanceof Node && current.contains(e.target)
            && !(e.relatedTarget instanceof Node && current.contains(e.relatedTarget)))
            hide();
    });
    // Beim Scrollen stimmt die Position nicht mehr, ein Klick oder Esc heißt „weiter“.
    document.addEventListener('scroll', hide, true);
    document.addEventListener('mousedown', hide, true);
    document.addEventListener('keydown', e => { if (e.key === 'Escape') hide(); });
})();
