// Browser helpers used by the Blazor UI (file saving, scrolling grid rows into view, leave-page warning).
window.timmethy = {
    /**
     * Saves a file. Uses the File System Access API ("Save as" dialog) where available,
     * otherwise falls back to a regular download.
     * @returns {Promise<boolean>} false if the user cancelled the dialog.
     */
    saveFile: async function (fileName, streamRef, description, extension) {
        const buffer = await streamRef.arrayBuffer();
        const blob = new Blob([buffer], { type: "application/octet-stream" });

        if (window.showSaveFilePicker) {
            let handle;
            try {
                handle = await window.showSaveFilePicker({
                    suggestedName: fileName,
                    types: [{ description: description, accept: { "application/octet-stream": [extension] } }]
                });
            } catch (e) {
                if (e && e.name === "AbortError") return false;
                handle = null; // e.g. blocked in an iframe: fall back to a download
            }
            if (handle) {
                try {
                    const writable = await handle.createWritable();
                    await writable.write(blob);
                    await writable.close();
                    return true;
                } catch (e) {
                    // Some hosts (embedded browsers, restrictive policies) show the picker but refuse writing:
                    // fall back to a regular download below.
                    if (e && e.name === "AbortError") return false;
                    console.warn("Saving via the File System Access API failed, falling back to a download.", e);
                }
            }
        }

        const url = URL.createObjectURL(blob);
        const a = document.createElement("a");
        a.href = url;
        a.download = fileName;
        document.body.appendChild(a);
        a.click();
        a.remove();
        setTimeout(() => URL.revokeObjectURL(url), 10000);
        return true;
    },

    /** Opens the file picker of an <input type="file"> element. */
    openFilePicker: function (element) {
        element.value = "";
        element.click();
    },

    /** Scrolls a grid row into view if it is not visible (like DataGridView.FirstDisplayedScrollingRowIndex). */
    scrollRowIntoView: function (containerId, rowIndex) {
        const container = document.getElementById(containerId);
        if (!container) return;
        const row = container.querySelector(`[data-row="${rowIndex}"]`);
        if (!row) return;
        const header = container.querySelector("thead");
        const headerHeight = header ? header.offsetHeight : 0;
        const top = row.offsetTop - headerHeight;
        const bottom = row.offsetTop + row.offsetHeight;
        if (top < container.scrollTop)
            container.scrollTop = top;
        else if (bottom > container.scrollTop + container.clientHeight)
            container.scrollTop = bottom - container.clientHeight;
    },

    /** Asks the browser to confirm leaving the page (the desktop version asked to save the project on close). */
    setLeaveWarning: function (enabled) {
        window.onbeforeunload = enabled ? (e => { e.preventDefault(); e.returnValue = ""; return ""; }) : null;
    },

    focus: function (element) {
        if (element) { element.focus(); if (element.select) element.select(); }
    }
};
