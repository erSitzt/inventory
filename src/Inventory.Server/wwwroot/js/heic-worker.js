// Wandelt HEIC-Fotos (iPhone, iPad) in JPEG um, für Browser, die das Format nicht kennen. Als Worker, damit die Seite dabei bedienbar bleibt.
import libheif from '../lib/libheif/libheif-bundle.mjs';

const ready = Promise.resolve(libheif());

self.onmessage = async e => {
    const { id, file, maxEdge } = e.data;
    try {
        const heif = await ready;
        const images = new heif.HeifDecoder().decode(new Uint8Array(await file.arrayBuffer()));
        if (!images || !images.length) throw new Error('no image');
        // Eine Datei kann mehrere Bilder enthalten; gezeigt wird das Hauptbild. Die Drehung der Aufnahme wendet der Decoder an.
        const image = images.find(i => i.is_primary && i.is_primary()) || images[0];
        const width = image.get_width(), height = image.get_height();
        const pixels = new ImageData(width, height);
        await new Promise((resolve, reject) => image.display(pixels, done => done ? resolve() : reject(new Error('not decoded'))));
        images.forEach(i => i.free && i.free());
        const full = new OffscreenCanvas(width, height);
        full.getContext('2d').putImageData(pixels, 0, 0);
        const scale = Math.min(1, maxEdge / Math.max(width, height));
        const small = new OffscreenCanvas(Math.round(width * scale), Math.round(height * scale));
        const context = small.getContext('2d');
        context.imageSmoothingQuality = 'high';
        context.drawImage(full, 0, 0, small.width, small.height);
        self.postMessage({ id, blob: await small.convertToBlob({ type: 'image/jpeg', quality: 0.95 }) });
    } catch (error) {
        self.postMessage({ id, error: String(error && error.message || error) });
    }
};
