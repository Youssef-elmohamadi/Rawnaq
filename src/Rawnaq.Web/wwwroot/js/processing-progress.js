(() => {
    const root = document.querySelector("[data-ai-progress]");
    if (!root?.dataset.aiProgress) return;
    const formatter = new Intl.NumberFormat(document.documentElement.lang);
    const counts = [...root.querySelectorAll("[data-ai-count]")];

    async function poll() {
        let complete = false;
        try {
            const response = await fetch(root.dataset.aiProgress, { credentials: "same-origin", cache: "no-store" });
            if (response.status === 401 || response.status === 403 || response.status === 404) return;
            if (response.ok) {
                const status = await response.json();
                for (const count of counts) count.textContent = formatter.format(status[count.dataset.aiCount]);
                root.querySelector("[data-ai-state]").textContent = status.state;
                root.querySelector("[data-ai-value]").value = status.succeeded + status.failed + status.cancelled;
                root.querySelector("[data-ai-worker]").hidden = status.workerAvailable;
                root.querySelector("[data-ai-results]").hidden = !status.finished;
                complete = status.finished;
            }
        } catch {}
        if (!complete) setTimeout(poll, 6000);
    }
    setTimeout(poll, 6000);
})();
