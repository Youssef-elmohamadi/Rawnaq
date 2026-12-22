(() => {
    const form = document.querySelector("[data-project-upload]");
    const savedProgress = document.querySelector("[data-project-import-progress]");
    if (!form || !savedProgress || !globalThis.crypto?.randomUUID ||
        typeof document.querySelector("[data-action-confirm]")?.showModal !== "function") return;

    const input = form.querySelector("input[type=file]");
    const drop = form.querySelector("[data-project-drop]");
    const cancel = form.querySelector("[data-project-cancel]");
    const transferState = form.querySelector("[data-project-transfer]");
    const progress = form.querySelector("[data-project-progress]");
    const filePosition = form.querySelector("[data-project-file-position]");
    const fileName = form.querySelector("[data-project-file-name]");
    const transferPercent = form.querySelector("[data-project-transfer-percent]");
    const status = form.querySelector("[data-project-progress-label]");
    const results = form.querySelector("[data-project-upload-results]");
    const refresh = document.querySelector("[data-project-refresh]");
    const continueMapping = document.querySelector("[data-project-continue-mapping]");
    const emptyFiles = document.querySelector("[data-project-empty-files]");
    const replacement = form.querySelector("[name=replacement]");
    const replacementFallback = form.querySelector("[data-project-replacement-fallback]");
    const replacementChoice = form.querySelector("[data-project-replacement-choice]");
    const submit = form.querySelector("button[type=submit]");
    const token = form.querySelector("input[name=__RequestVerificationToken]");
    const savedCount = savedProgress.querySelector("[data-project-saved-count]");
    const mappedCount = savedProgress.querySelector("[data-project-mapped-count]");
    const noCatalogs = savedProgress.querySelector("[data-project-no-catalogs]");
    const mappingProgress = savedProgress.querySelector("[data-project-mapping-progress]");
    const numbers = new Intl.NumberFormat(document.documentElement.lang);
    const percent = new Intl.NumberFormat(document.documentElement.lang, { style: "percent" });
    let selected = [];
    let request = null;
    let cancelled = false;
    let hasSavedFiles = !continueMapping.hidden;

    input.multiple = true;
    form.noValidate = true;
    if (replacementFallback) replacementFallback.hidden = true;
    function updateReplacementChoice() {
        if (!replacementChoice) return;
        replacementChoice.textContent = replacement.value ? replacement.selectedOptions[0].textContent.trim() : "";
        replacementChoice.hidden = !replacement.value;
    }
    replacement?.addEventListener("change", updateReplacementChoice);
    updateReplacementChoice();
    input.addEventListener("change", () => { selected = Array.from(input.files); });
    for (const type of ["dragenter", "dragover", "dragleave", "drop"]) {
        drop.addEventListener(type, event => {
            if (!event.dataTransfer.types.includes("Files")) return;
            event.preventDefault();
            drop.classList.toggle("project-drop-active", type === "dragenter" || type === "dragover");
            if (type === "drop" && !submit.disabled) {
                selected = Array.from(event.dataTransfer.files);
                status.textContent = selected.map(file => file.name).join(", ");
                input.value = "";
            }
        });
    }

    cancel.addEventListener("click", () => {
        cancelled = true;
        request?.abort();
    });

    function updateSavedProgress(snapshot) {
        savedCount.textContent = numbers.format(snapshot.files);
        hasSavedFiles = snapshot.files > 0;
        if (emptyFiles && hasSavedFiles) {
            emptyFiles.hidden = true;
            refresh.hidden = false;
        }
        mappedCount.textContent = numbers.format(snapshot.mappedCatalogs) + " / " + numbers.format(snapshot.catalogs);
        mappedCount.hidden = mappingProgress.hidden = snapshot.catalogs === 0;
        noCatalogs.hidden = snapshot.catalogs > 0;
        mappingProgress.max = Math.max(1, snapshot.catalogs);
        mappingProgress.value = snapshot.mappedCatalogs;
    }

    function transfer(file, index, count, replacementId) {
        const dot = file.name.lastIndexOf(".");
        const extension = dot < 0 ? "" : file.name.slice(dot + 1).toLowerCase();
        const limit = {
            xlsx: form.dataset.catalogBytes, csv: form.dataset.catalogBytes,
            jpg: form.dataset.imageBytes, jpeg: form.dataset.imageBytes, png: form.dataset.imageBytes, webp: form.dataset.imageBytes,
            zip: form.dataset.archiveBytes
        };
        if (!Object.hasOwn(limit, extension)) return { tone: "error", message: form.dataset.uploadType };
        if (file.size > Number(limit[extension])) return { tone: "error", message: form.dataset.uploadTooLarge };
        if (file.size === 0) return { tone: "error", message: form.dataset.uploadRequired };

        return new Promise(resolve => {
            const url = new URL(form.dataset.transfer, location.href);
            url.searchParams.set("name", file.name);
            url.searchParams.set("operation", crypto.randomUUID());
            if (replacementId) {
                url.searchParams.set("replacement", replacementId);
                url.searchParams.set("confirmReplacement", "true");
            }

            status.textContent = form.dataset.uploadSending;
            filePosition.textContent = form.dataset.uploadPosition
                .replace("{current}", numbers.format(index + 1)).replace("{total}", numbers.format(count));
            fileName.textContent = file.name;
            transferPercent.hidden = true;
            progress.removeAttribute("value");

            const upload = new XMLHttpRequest();
            request = upload;
            upload.open("POST", url);
            upload.responseType = "json";
            upload.setRequestHeader("Content-Type", "application/octet-stream");
            upload.setRequestHeader("RequestVerificationToken", token.value);
            upload.upload.addEventListener("progress", event => {
                if (!event.lengthComputable || event.total === 0) return;
                progress.max = event.total;
                progress.value = event.loaded;
                transferPercent.textContent = percent.format(event.loaded / event.total);
                transferPercent.hidden = false;
            });
            upload.upload.addEventListener("load", () => {
                status.textContent = form.dataset.uploadWait;
                progress.removeAttribute("value");
                transferPercent.hidden = true;
            });
            upload.addEventListener("load", () => {
                const saved = upload.status >= 200 && upload.status < 300 && Boolean(upload.response?.progress);
                if (saved) updateSavedProgress(upload.response.progress);
                const fallback = upload.status === 413 ? form.dataset.uploadTooLarge : form.dataset.uploadFailed;
                resolve({ tone: saved ? "success" : "error", message: upload.response?.message || fallback });
            });
            upload.addEventListener("error", () => resolve({ tone: "error", message: form.dataset.uploadFailed }));
            upload.addEventListener("abort", () => resolve({ tone: "quiet", message: form.dataset.uploadCancelled }));
            upload.send(file);
        });
    }

    form.addEventListener("submit", async event => {
        event.preventDefault();
        if (selected.length === 0 || submit.disabled) {
            if (!submit.disabled) {
                input.setCustomValidity(form.dataset.uploadRequired);
                input.reportValidity();
                input.setCustomValidity("");
            }
            return;
        }
        const replacementId = replacement?.value;
        if (replacementId && selected.length !== 1) {
            status.textContent = form.dataset.replaceOne;
            return;
        }
        if (replacementId && form.dataset.confirmed !== "true") {
            const file = replacement.selectedOptions[0];
            form.dispatchEvent(new CustomEvent("rawnaq:confirm-submit", {
                bubbles: true,
                detail: { button: submit, warning: file.dataset.replaceConfirm, record: file.textContent.trim(), title: form.dataset.replaceTitle }
            }));
            return;
        }
        cancelled = false;
        input.disabled = submit.disabled = true;
        submit.setAttribute("aria-busy", "true");
        if (replacement) replacement.disabled = true;
        cancel.hidden = transferState.hidden = false;
        refresh.hidden = true;
        continueMapping.hidden = true;
        results.replaceChildren();
        try {
            for (const [index, file] of selected.entries()) {
                if (cancelled) break;
                const outcome = await transfer(file, index, selected.length, replacementId);
                const row = document.createElement("li");
                row.dataset.tone = outcome.tone;
                const name = document.createElement("bdi");
                name.textContent = file.name;
                row.append(name, " ", outcome.message);
                results.append(row);
            }
            status.textContent = cancelled ? form.dataset.uploadCancelled : form.dataset.uploadDone;
        } finally {
            request = null;
            selected = [];
            input.value = "";
            input.disabled = submit.disabled = false;
            submit.removeAttribute("aria-busy");
            if (replacement) {
                replacement.disabled = false;
                replacement.value = "";
                updateReplacementChoice();
            }
            const restoreFocus = document.activeElement === cancel;
            cancel.hidden = transferState.hidden = true;
            refresh.hidden = false;
            continueMapping.hidden = !hasSavedFiles;
            if (restoreFocus) (hasSavedFiles && !cancelled ? continueMapping : refresh).focus();
        }
    });
})();
