// Workspace selection travels in Razor URLs. Dialog state stays in the current tab.
document.addEventListener('click', event => {
    const opener = event.target.closest('[data-ws-open]');
    if (opener) {
        const dialog = document.getElementById(opener.dataset.wsOpen);
        if (!(dialog instanceof HTMLDialogElement)) return;
        event.preventDefault();
        const menu = opener.closest('details.ws-menu');
        if (menu) menu.open = false;
        dialog.showModal();
        dialog.addEventListener('close', () => (menu?.querySelector('summary') || opener).focus(), { once:true });
        return;
    }
    const close = event.target.closest('[data-ws-close]');
    if (close) { event.preventDefault(); close.closest('dialog')?.close(); }
});

document.addEventListener('DOMContentLoaded', () => {
    for (const dialog of document.querySelectorAll('dialog[data-ws-modal]')) {
        dialog.addEventListener('close', () => {
            for (const field of dialog.querySelectorAll('input[type=password], input[autocomplete=one-time-code], input[name=invitationLink]')) field.value = '';
        });
        if (!dialog.open) continue;
        dialog.close();
        dialog.showModal();
        dialog.querySelector('[aria-invalid=true],.input-validation-error')?.focus();
        dialog.addEventListener('close', () => {
            if (dialog.open) return;
            const opener = document.querySelector('[data-ws-open="' + CSS.escape(dialog.id) + '"]');
            (opener?.closest('details.ws-menu')?.querySelector('summary') || opener)?.focus();
        });
    }
    for (const form of document.querySelectorAll('[data-ws-permissions]')) {
        const role = form.elements.namedItem('role');
        role.addEventListener('change', () => {
            for (const field of form.querySelectorAll('[data-ws-defaults]')) {
                const editable = field.dataset.wsOverride === role.value;
                field.disabled = !editable;
                field.checked = field.dataset.wsSavedRole === role.value
                    ? field.dataset.wsSaved === 'yes' : field.dataset.wsDefaults.split(' ').includes(role.value);
            }
        });
    }
});
