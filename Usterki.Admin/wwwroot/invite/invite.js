"use strict";
(() => {
    const raw = location.hash;
    history.replaceState(null, "", location.pathname);
    const status = document.getElementById("status");
    try {
        const parameters = new URLSearchParams(raw.substring(1));
        const entries = Array.from(parameters.entries());
        if (entries.length !== 1 || entries[0][0] !== "token") throw new Error("invalid");
        const token = entries[0][1];
        if (token.length > 200 || !/^[A-Za-z0-9+/]+={0,2}$/.test(token) || atob(token).length !== 64) throw new Error("invalid");
        document.getElementById("token").value = token;
        document.getElementById("open").href = "usterki://invite?token=" + encodeURIComponent(token);
        document.getElementById("details").hidden = false;
        status.textContent = "Zaproszenie jest gotowe do otwarcia. Jego ważność sprawdzi aplikacja.";
        document.getElementById("copy").addEventListener("click", async () => {
            try { await navigator.clipboard.writeText(token); status.textContent = "Skopiowano kod."; }
            catch { document.getElementById("token").select(); status.textContent = "Zaznaczony kod skopiuj ręcznie."; }
        });
    } catch { status.textContent = "Nieprawidłowy link. Użyj pełnego linku lub kodu z e-maila."; }
})();
