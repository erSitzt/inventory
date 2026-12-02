// Kopiert Text in die Zwischenablage. Die Zwischenablage-API gibt es nur über HTTPS oder localhost; sonst wird der Text
// in einem unsichtbaren Feld markiert und mit dem alten Kopierbefehl kopiert. Liefert true, wenn eins davon geklappt hat.
window.inventoryCopy = async function (text) {
    try {
        if (navigator.clipboard && window.isSecureContext) {
            await navigator.clipboard.writeText(text);
            return true;
        }
    } catch (e) { }
    // Ein Dialog hält den Fokus in sich: das Feld deshalb neben das aktive Element hängen, nicht ans Ende der Seite.
    const host = document.activeElement?.closest('.mud-dialog') ?? document.body;
    const area = document.createElement('textarea');
    area.value = text;
    area.setAttribute('readonly', '');
    area.style.position = 'fixed';
    area.style.top = '0';
    area.style.left = '0';
    area.style.opacity = '0';
    area.style.pointerEvents = 'none';
    const focused = document.activeElement;
    host.appendChild(area);
    area.select();
    let copied = false;
    try { copied = document.execCommand('copy'); } catch (e) { copied = false; }
    area.remove();
    focused?.focus?.({ preventScroll: true });
    return copied;
};
