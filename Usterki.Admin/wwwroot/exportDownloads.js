const maximumBytes = 25 * 1024 * 1024;

export async function downloadExport(fileName, contentType, streamReference) {
    const extension = contentType === "text/csv" ? "csv"
        : contentType === "application/pdf" ? "pdf" : null;
    if (!extension || typeof fileName !== "string" ||
        !new RegExp(`^usterki-[0-9]{8}-(?:[0-9]{9}|[0-9]{6}-[0-9a-fA-F]{32})\\.${extension}$`).test(fileName)) {
        throw new Error("Nieprawidłowy format lub nazwa eksportu.");
    }

    const bytes = await streamReference.arrayBuffer();
    if (!(bytes instanceof ArrayBuffer) || bytes.byteLength === 0 || bytes.byteLength > maximumBytes) {
        throw new Error("Nieprawidłowy rozmiar eksportu.");
    }

    const url = URL.createObjectURL(new Blob([bytes], { type: contentType }));
    let anchor;
    try {
        anchor = document.createElement("a");
        anchor.href = url;
        anchor.download = fileName;
        anchor.hidden = true;
        document.body.appendChild(anchor);
        anchor.click();
    } finally {
        anchor?.remove();
        URL.revokeObjectURL(url);
    }
    
}
