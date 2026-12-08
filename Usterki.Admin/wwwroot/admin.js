window.usterkiAdmin = {
    copyText: async function (text) {
        await navigator.clipboard.writeText(text);
    },
    formatDate: function (iso) {
        return new Intl.DateTimeFormat("pl-PL", {
            dateStyle: "medium",
            timeStyle: "short"
        }).format(new Date(iso));
    }
};
