document.addEventListener('alpine:init', () => {
    Alpine.data('passwordField', () => ({
        revealed: false,
        strength: 0,
        measure(event) {
            const characters = Array.from(event.target.value);
            const length = characters.length;
            const diverse = new Set(characters).size >= 8;
            this.strength = length >= 20 && diverse ? 3 : length >= 12 && diverse ? 2 : length > 0 ? 1 : 0;
        },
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
    form.querySelector('[data-submit-status]')?.removeAttribute('hidden');
    for (const button of form.querySelectorAll('button[type="submit"]'))
        button.setAttribute('aria-disabled', 'true');
});
window.addEventListener('pageshow', () => {
    for (const form of document.querySelectorAll('[data-single-submit]')) {
        delete form.dataset.pending;
        form.removeAttribute('aria-busy');
        form.querySelector('[data-submit-status]')?.setAttribute('hidden', '');
        for (const button of form.querySelectorAll('button[aria-disabled]'))
            button.removeAttribute('aria-disabled');
    }
});

document.addEventListener('DOMContentLoaded', () => {
    const sidebar = document.querySelector('[data-shell-sidebar]');
    if (sidebar && matchMedia('(max-width: 63.99rem)').matches) sidebar.open = false;
    const codes = document.querySelector('[data-mfa-recovery]');
    if (codes) window.addEventListener('pagehide', () => codes.replaceChildren(), { once: true });
    codes?.querySelector('[data-mfa-print]')?.addEventListener('click', () => window.print());
    codes?.querySelector('[data-mfa-download]')?.addEventListener('click', () => {
        const text = Array.from(codes.querySelectorAll('[data-mfa-code]'), item => item.textContent).join('\n');
        const url = URL.createObjectURL(new Blob([text + '\n'], { type: 'text/plain' }));
        const link = document.createElement('a');
        link.href = url;
        link.download = 'rawnaq-recovery-codes.txt';
        link.click();
        setTimeout(() => URL.revokeObjectURL(url), 1000);
    });
    const invitation = document.querySelector('[data-team-invitation]');
    if (invitation && window.location.hash) {
        const token = /^#([A-F0-9]{64})$/.exec(window.location.hash);
        window.history.replaceState(null, '', window.location.pathname + window.location.search);
        if (token) {
            invitation.elements.namedItem('token').value = token[1];
            invitation.requestSubmit();
        }
    }
    const recovery = document.querySelector('[data-password-recovery]');
    if (recovery && window.location.hash) {
        const token = /^#([A-F0-9]{64})$/.exec(window.location.hash);
        window.history.replaceState(null, '', window.location.pathname + window.location.search);
        if (token) {
            recovery.elements.namedItem('token').value = token[1];
            recovery.requestSubmit();
        }
    }
    const emailChange = document.querySelector('[data-email-change]');
    if (emailChange && window.location.hash) {
        const token = /^#([A-F0-9]{64})$/.exec(window.location.hash);
        window.history.replaceState(null, '', window.location.pathname + window.location.search);
        if (token) {
            emailChange.elements.namedItem('token').value = token[1];
            emailChange.requestSubmit();
        }
    }
    const form = document.querySelector('[data-confirmation-link]');
    if (!form || !window.location.hash) return;
    const value = /^#([1-9][0-9]{0,18})[.]([A-Za-z0-9_-]{1,2048})$/.exec(window.location.hash);
    window.history.replaceState(null, '', window.location.pathname + window.location.search);
    if (value) {
        form.elements.namedItem('userId').value = value[1];
        form.elements.namedItem('token').value = value[2];
        form.requestSubmit();
    }
});

function validateLocalizedField(field) {
    const { requiredMessage, typeMessage, lengthMessage, matchId, matchMessage, patternMessage } = field.dataset;
    if (!requiredMessage && !typeMessage && !lengthMessage && !matchId && !patternMessage) return;
    field.setCustomValidity('');
    const comparison = matchId ? document.getElementById(matchId) : null;
    if (field.validity.valueMissing && requiredMessage) field.setCustomValidity(requiredMessage);
    else if (field.validity.typeMismatch && typeMessage) field.setCustomValidity(typeMessage);
    else if ((field.validity.tooShort || field.validity.tooLong) && lengthMessage) field.setCustomValidity(lengthMessage);
    else if (field.validity.patternMismatch && patternMessage) field.setCustomValidity(patternMessage);
    else if (comparison && field.value && field.value !== comparison.value) field.setCustomValidity(matchMessage);
}

document.addEventListener('invalid', event => validateLocalizedField(event.target), true);
document.addEventListener('input', event => {
    if (!(event.target instanceof HTMLInputElement)) return;
    validateLocalizedField(event.target);
    for (const peer of event.target.form?.querySelectorAll('[data-match-id]') ?? []) {
        if (peer.dataset.matchId === event.target.id) validateLocalizedField(peer);
    }
});
