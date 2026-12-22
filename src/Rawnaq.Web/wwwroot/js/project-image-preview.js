(() => {
    const dialog = document.querySelector("[data-project-preview]");
    if (!dialog || typeof dialog.showModal !== "function") return;

    const name = dialog.querySelector("[data-preview-name]");
    const stage = dialog.querySelector("[data-preview-stage]");
    const status = dialog.querySelector("[data-preview-status]");
    const download = dialog.querySelector("[data-preview-download]");
    let opener;

    for (const link of document.querySelectorAll("[data-project-image-preview]")) {
        link.setAttribute("aria-haspopup", "dialog");
        const thumbnail = link.querySelector(".project-thumbnail-image");
        if (thumbnail) {
            thumbnail.addEventListener("error", () => { thumbnail.hidden = true; });
            if (thumbnail.complete && thumbnail.naturalWidth === 0) thumbnail.hidden = true;
        }

        link.addEventListener("click", event => {
            if (event.button !== 0 || event.metaKey || event.ctrlKey || event.shiftKey || event.altKey || dialog.open) return;
            event.preventDefault();
            const menu = link.closest("details.project-action-menu");
            opener = menu?.querySelector("summary") ?? link;
            if (menu) menu.open = false;
            name.textContent = link.dataset.imageLabel;
            download.href = link.dataset.imageDownload;
            status.textContent = dialog.dataset.imageLoading;

            const image = new Image();
            image.alt = link.dataset.imageLabel;
            image.decoding = "async";
            image.hidden = true;
            image.addEventListener("load", () => {
                if (!image.isConnected) return;
                image.hidden = false;
                status.textContent = "";
            }, { once: true });
            image.addEventListener("error", () => {
                if (image.isConnected) status.textContent = dialog.dataset.imageUnavailable;
            }, { once: true });
            stage.replaceChildren(image);
            dialog.showModal();
            image.src = link.href;
        });
    }

    dialog.addEventListener("close", () => {
        stage.firstElementChild?.removeAttribute("src");
        stage.replaceChildren();
        download.removeAttribute("href");
        opener?.focus();
        opener = undefined;
    });
})();
