export async function showPhoto(elementId, stream, contentType) {
    if (!["image/jpeg", "image/png", "image/webp"].includes(contentType)) {
        throw new Error("Nieobsługiwany format zdjęcia.");
    }
    const bytes = await stream.arrayBuffer();
    if (bytes.byteLength === 0 || bytes.byteLength > 10 * 1024 * 1024) {
        throw new Error("Nieprawidłowy rozmiar zdjęcia.");
    }
    const element = document.getElementById(elementId);
    if (!element || !element.isConnected) return;

    const url = URL.createObjectURL(new Blob([bytes], { type: contentType }));
    await new Promise((resolve, reject) => {
        const cleanup = () => {
            observer.disconnect();
            element.onload = null;
            element.onerror = null;
            URL.revokeObjectURL(url);
        };
        const observer = new MutationObserver(() => {
            if (!element.isConnected) {
                cleanup();
                resolve();
            }
        });
        observer.observe(document.body, { childList: true, subtree: true });
        element.onload = () => { cleanup(); resolve(); };
        element.onerror = () => { cleanup(); reject(new Error("Nie udało się wyświetlić zdjęcia.")); };
        element.src = url;
    });
}
