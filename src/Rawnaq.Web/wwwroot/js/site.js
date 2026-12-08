document.addEventListener('alpine:init', () => {
    Alpine.data('passwordField', () => ({
        revealed: false,
        get inputType() { return this.revealed ? 'text' : 'password'; },
        get concealed() { return !this.revealed; },
        get pressed() { return String(this.revealed); },
        toggle() { this.revealed = !this.revealed; }
    }));
    Alpine.data('toastSample', () => ({
        visible: false,
        get hidden() { return !this.visible; },
        show() { this.visible = true; },
        dismiss() { this.visible = false; }
    }));
});

document.addEventListener('click', event => {
    const opener = event.target.closest('[data-open-dialog]');
    if (opener) {
        const dialog = document.getElementById(opener.dataset.openDialog);
        if (dialog instanceof HTMLDialogElement) {
            dialog.showModal();
            dialog.addEventListener('close', () => opener.focus(), { once: true });
        }
    }
    for (const menu of document.querySelectorAll('.ui-dropdown[open]')) {
        if (!menu.contains(event.target)) menu.open = false;
    }
});

document.addEventListener('keydown', event => {
    if (event.key !== 'Escape') return;
    const menu = event.target.closest('.ui-dropdown[open]');
    if (menu) {
        menu.open = false;
        menu.querySelector('summary')?.focus();
    }
    const tooltip = event.target.closest('.ui-tooltip');
    if (tooltip) tooltip.setAttribute('data-dismissed', '');
});
document.addEventListener('focusout', event => {
    event.target.closest('.ui-tooltip')?.removeAttribute('data-dismissed');
});

document.addEventListener('submit', event => {
    const form = event.target;
    if (!form.matches('[data-single-submit]')) return;
    if (form.dataset.pending === 'true') {
        event.preventDefault();
        return;
    }
    form.dataset.pending = 'true';
    form.setAttribute('aria-busy', 'true');
    for (const button of form.querySelectorAll('button[type="submit"]'))
        button.setAttribute('aria-disabled', 'true');
});
window.addEventListener('pageshow', () => {
    for (const form of document.querySelectorAll('[data-single-submit]')) {
        delete form.dataset.pending;
        form.removeAttribute('aria-busy');
        for (const button of form.querySelectorAll('button[aria-disabled]'))
            button.removeAttribute('aria-disabled');
    }
});
