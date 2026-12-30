// Foto-Upload: HEIC von iPhone und iPad wird umgewandelt, bevor Blazor die Dateien sieht. Safari kann das Format selbst öffnen;
// für die anderen Browser gibt es einen Decoder (heic-worker.js), der erst geladen wird, wenn er gebraucht wird.
(() => {
    const maxEdge = 3200;

    // Am Inhalt erkannt, nicht am Namen: Browser unter Windows melden für HEIC oft keinen Dateityp.
    async function isHeic(file) {
        const head = new Uint8Array(await file.slice(0, 32).arrayBuffer());
        const text = String.fromCharCode(...head);
        return text.slice(4, 8) === 'ftyp' && /hei[cxms]|hev[cx]|mif1|msf1/.test(text.slice(8));
    }

    async function opens(file) {
        const url = URL.createObjectURL(file);
        try {
            const image = new Image();
            image.src = url;
            await image.decode();
            return true;
        } catch {
            return false;
        } finally {
            URL.revokeObjectURL(url);
        }
    }

    function convert(worker, file, id) {
        return new Promise((resolve, reject) => {
            const timer = setTimeout(() => reject(new Error('timeout')), 60000);
            const finish = (done, value) => { clearTimeout(timer); done(value); };
            worker.onerror = e => finish(reject, new Error(e.message || 'worker'));
            worker.onmessage = e => e.data.id !== id ? undefined : e.data.error ? finish(reject, new Error(e.data.error)) : finish(resolve, e.data.blob);
            worker.postMessage({ id, file, maxEdge });
        });
    }

    // In der Fangphase am Dokument, also vor Blazors eigenem Zuhörer am Eingabefeld.
    document.addEventListener('change', async e => {
        const input = e.target;
        if (!(input instanceof HTMLInputElement) || input.type !== 'file' || !input.hasAttribute('data-photos'))
            return;
        // Der zweite Durchgang mit den umgewandelten Dateien geht an Blazor.
        if (input.photosReady) {
            input.photosReady = false;
            return;
        }
        e.stopImmediatePropagation();
        const files = [...input.files];
        const note = document.getElementById('photo-converting');
        const inputs = document.querySelectorAll('input[data-photos]');
        let worker = null;
        const result = new DataTransfer();
        inputs.forEach(i => i.disabled = true);
        try {
            for (const [index, file] of files.entries()) {
                let next = file;
                if (await isHeic(file) && !await opens(file)) {
                    if (note) note.hidden = false;
                    try {
                        worker ??= new Worker(new URL('js/heic-worker.js', document.baseURI), { type: 'module' });
                        const blob = await convert(worker, file, index);
                        next = new File([blob], file.name.replace(/\.(heic|heif|hif)$/i, '') + '.jpg', { type: 'image/jpeg', lastModified: file.lastModified });
                    } catch (error) {
                        // Bleibt, wie es ist: die Seite meldet dann, dass sich diese Datei nicht lesen lässt.
                        console.warn('HEIC conversion failed', error);
                        worker?.terminate();
                        worker = null;
                    }
                }
                result.items.add(next);
            }
        } finally {
            worker?.terminate();
            if (note) note.hidden = true;
            inputs.forEach(i => i.disabled = false);
        }
        input.files = result.files;
        input.photosReady = true;
        input.dispatchEvent(new Event('change', { bubbles: true }));
    }, true);
})();
