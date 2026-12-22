(() => {
    const form = document.querySelector("[data-quote-products]");
    if (!form) return;

    const key = "rawnaq:quote:" + form.dataset.projectKey;
    const boxes = [...form.querySelectorAll('input[type="checkbox"][name="selected"]')];
    const visible = new Set(boxes.map(box => box.value));
    const other = form.querySelector("[data-quote-other-products]");
    const summary = form.querySelector("[data-quote-selection-summary]");
    const count = summary.querySelector("[data-quote-selection-count]");
    const number = new Intl.NumberFormat(document.documentElement.lang);
    const selected = new Set([...form.querySelectorAll('[name="selected"]')]
        .filter(input => input.type === "hidden" || input.checked).map(input => input.value));

    if (form.dataset.resetSelection !== "true" && selected.size === 0) {
        try {
            for (const id of JSON.parse(sessionStorage.getItem(key) || "[]"))
                if (typeof id === "string" && /^[1-9][0-9]{0,18}$/.test(id)) selected.add(id);
        } catch {}
    }

    function update() {
        for (const box of boxes) box.checked = selected.has(box.value);
        const hidden = document.createDocumentFragment();
        for (const id of selected) {
            if (visible.has(id)) continue;
            const input = document.createElement("input");
            input.type = "hidden";
            input.name = "selected";
            input.value = id;
            hidden.append(input);
        }
        other.replaceChildren(hidden);
        count.textContent = number.format(selected.size);
        summary.hidden = selected.size === 0;
        try { sessionStorage.setItem(key, JSON.stringify([...selected])); } catch {}
    }

    for (const box of boxes) box.addEventListener("change", () => {
        if (box.checked) selected.add(box.value);
        else selected.delete(box.value);
        update();
    });
    summary.querySelector("[data-quote-clear]").addEventListener("click", () => {
        selected.clear();
        update();
        boxes[0]?.focus();
    });
    update();
})();
