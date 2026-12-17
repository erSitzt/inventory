// KI-Chat: Enter schickt die Frage ab (Umschalt+Enter macht eine neue Zeile), neue Antworten scrollen ins Bild.
window.inventoryChat = {
    init(inputId, buttonId) {
        const input = document.getElementById(inputId);
        if (!input || input.dataset.chatReady) return;
        input.dataset.chatReady = '1';
        input.addEventListener('keydown', e => {
            if (e.key === 'Enter' && !e.shiftKey && !e.isComposing) {
                e.preventDefault();
                document.getElementById(buttonId)?.click();
            }
        });
    },
    // Nur wenn der Benutzer ohnehin unten war: wer nach oben gescrollt hat, um zu lesen, bleibt dort.
    scrollToEnd(element, force) {
        if (!element) return;
        const nearEnd = element.scrollHeight - element.scrollTop - element.clientHeight < 120;
        if (force || nearEnd) element.scrollTop = element.scrollHeight;
    },
    focus(inputId) {
        document.getElementById(inputId)?.focus();
    }
};
