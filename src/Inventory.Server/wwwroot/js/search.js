// Globale Suche in der Kopfleiste: Strg+K (Mac: ⌘K) springt ins Feld, Pfeiltasten bewegen in der Trefferliste
// statt im Text. Alt-Tasten bleiben unberührt (Browser- und Tour-Kürzel).
(() => {
    const input = () => document.getElementById('global-search');
    document.addEventListener('keydown', e => {
        if (!(e.ctrlKey || e.metaKey) || e.altKey || e.shiftKey || e.key.toLowerCase() !== 'k')
            return;
        e.preventDefault();
        const field = input();
        // Auf schmalen Bildschirmen ist das Feld ausgeblendet: dann gleich zur Suchseite.
        if (!field || field.offsetParent === null) {
            window.Blazor?.navigateTo('search');
            return;
        }
        field.focus();
        field.select();
    });
    document.addEventListener('keydown', e => {
        if (e.target?.id === 'global-search' && (e.key === 'ArrowDown' || e.key === 'ArrowUp'))
            e.preventDefault();
    }, true);
    window.inventorySearch = {
        // Das Feld ist ungebunden (kein value vom Server), damit schnelles Tippen nie von einer älteren Antwort überschrieben wird.
        clear() {
            const field = input();
            if (field) {
                field.value = '';
                field.blur();
            }
        },
    };
})();
