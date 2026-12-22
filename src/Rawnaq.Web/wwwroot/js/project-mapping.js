(() => {
    const form = document.querySelector("[data-project-mapping]");
    if (!form?.querySelector("button[type=submit]")) return;

    const columns = Array.from(form.querySelectorAll("[data-project-column]"));
    const feedback = form.querySelector("[data-project-mapping-feedback]");

    function validate() {
        const counts = new Map();
        for (const column of columns) {
            if (column.value !== "0") counts.set(column.value, (counts.get(column.value) ?? 0) + 1);
        }
        for (const column of columns) {
            if (counts.get(column.value) > 1) column.setAttribute("aria-invalid", "true");
            else column.removeAttribute("aria-invalid");
        }
        const duplicate = Array.from(counts.values()).some(count => count > 1);
        const warning = duplicate ? form.dataset.mappingDuplicate : counts.has("Name") ? "" : form.dataset.mappingName;
        feedback.textContent = warning;
        feedback.hidden = !warning;
        return !warning;
    }

    validate();
    form.addEventListener("change", validate);
    form.addEventListener("submit", event => {
        if (validate()) return;
        event.preventDefault();
        feedback.focus();
    });
})();
