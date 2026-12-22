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
    const drawer = document.querySelector('[data-nav-drawer]');
    const drawerBtn = document.querySelector('[data-drawer-open]');
    const backdrop = document.querySelector('[data-drawer-backdrop]');
    if (drawer && drawerBtn) {
        const setDrawer = open => {
            if (open) {
                drawer.setAttribute('data-open', '');
                backdrop?.removeAttribute('hidden');
                drawerBtn.setAttribute('aria-expanded', 'true');
                document.body.setAttribute('data-drawer-locked', '');
                drawer.querySelector('[data-drawer-close]')?.focus();
            } else if (drawer.hasAttribute('data-open')) {
                drawer.removeAttribute('data-open');
                backdrop?.setAttribute('hidden', '');
                drawerBtn.setAttribute('aria-expanded', 'false');
                document.body.removeAttribute('data-drawer-locked');
            }
        };
        if (event.target.closest('[data-drawer-open]')) setDrawer(!drawer.hasAttribute('data-open'));
        else if (event.target.closest('[data-drawer-close]') || event.target.closest('[data-drawer-backdrop]') || event.target.closest('[data-nav-drawer] a[href^="#"]')) {
            const wasCloseBtn = Boolean(event.target.closest('[data-drawer-close]'));
            setDrawer(false);
            if (wasCloseBtn) drawerBtn.focus();
        }
    }
});

document.addEventListener('keydown', event => {
    const drawer = document.querySelector('[data-nav-drawer][data-open]');
    if (event.key === 'Tab' && drawer) {
        const controls = [...drawer.querySelectorAll('a[href],button:not(:disabled)')].filter(item => item.getClientRects().length);
        const first = controls[0], last = controls.at(-1);
        if (first && event.shiftKey && document.activeElement === first) {
            event.preventDefault();
            last.focus();
        } else if (last && !event.shiftKey && document.activeElement === last) {
            event.preventDefault();
            first.focus();
        }
    }
    if (event.key !== 'Escape') return;
    const openDrawer = document.querySelector('[data-nav-drawer][data-open]');
    if (openDrawer) {
        openDrawer.removeAttribute('data-open');
        document.querySelector('[data-drawer-backdrop]')?.setAttribute('hidden', '');
        const btn = document.querySelector('[data-drawer-open]');
        btn?.setAttribute('aria-expanded', 'false');
        document.body.removeAttribute('data-drawer-locked');
        btn?.focus();
    }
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

const confirmationDialog = document.querySelector('[data-action-confirm]');
let pendingConfirmation;

confirmationDialog?.querySelector('form').addEventListener('submit', event => {
    if (event.submitter?.value !== 'continue' || !pendingConfirmation) return;
    event.preventDefault();
    const { form, button } = pendingConfirmation;
    if (form.dataset.pending) return;
    form.dataset.confirmed = 'true';
    try { form.requestSubmit(button); } finally { delete form.dataset.confirmed; }
    if (form.dataset.pending) event.submitter.setAttribute('aria-busy', 'true');
    else confirmationDialog.close();
});

confirmationDialog?.addEventListener('close', () => {
    const button = pendingConfirmation?.button;
    const menu = button?.closest('details.ui-dropdown');
    const next = pendingConfirmation?.form.querySelector('[data-confirm-focus-after-submit]:not([hidden])');
    const opener = menu && !menu.open ? menu.querySelector('summary') : button;
    (button?.disabled && next ? next : opener)?.focus();
    pendingConfirmation = undefined;
});

function showSubmissionConfirmation(form, button, warning, recordName, titleText, danger) {
    if (confirmationDialog.open) return;
    pendingConfirmation = { form, button };
    confirmationDialog.returnValue = '';
    const title = confirmationDialog.querySelector('h2');
    const record = confirmationDialog.querySelector('[data-confirm-record]');
    const confirm = confirmationDialog.querySelector('[value=continue]');
    title.textContent = titleText?.trim() || button?.textContent.trim() || title.dataset.defaultTitle;
    record.textContent = recordName || '';
    record.hidden = !record.textContent;
    confirm.textContent = title.textContent;
    confirm.toggleAttribute('data-danger', danger);
    confirm.removeAttribute('aria-busy');
    confirmationDialog.querySelector('[data-confirm-text]').textContent = warning;
    confirmationDialog.showModal();
}

document.addEventListener('rawnaq:confirm-submit', event => {
    if (!(event.target instanceof HTMLFormElement) || typeof confirmationDialog?.showModal !== 'function') return;
    const { button, warning, record, title } = event.detail;
    showSubmissionConfirmation(event.target, button, warning, record, title, true);
});

document.addEventListener('submit', event => {
    const form = event.target;
    if (form.method !== 'post' || event.defaultPrevented) return;
    if (form.hasAttribute('data-inline-validation') && !validateSubmittedForm(form)) {
        event.preventDefault();
        return;
    }
    if (form.dataset.pending === 'true') {
        event.preventDefault();
        return;
    }
    const button = event.submitter;
    const warning = button?.dataset.confirm || form.dataset.confirm;
    if (warning && typeof confirmationDialog?.showModal === 'function' && !form.dataset.confirmed) {
        event.preventDefault();
        const staffAction = form.querySelector('[data-staff-action]')?.selectedOptions[0]?.textContent;
        const danger = Boolean(button?.hasAttribute('data-danger') || (form.hasAttribute('data-danger') && form.dataset.danger !== 'false'));
        showSubmissionConfirmation(form, button, warning, button?.dataset.record || form.dataset.record,
            button?.dataset.confirmTitle || staffAction, danger);
        return;
    }
    form.dataset.pending = 'true';
    form.setAttribute('aria-busy', 'true');
    button?.setAttribute('aria-busy', 'true');
    form.querySelector('[data-submit-status]')?.removeAttribute('hidden');
    for (const control of form.querySelectorAll('button[type="submit"]'))
        control.setAttribute('aria-disabled', 'true');
});

window.addEventListener('pageshow', () => {
    if (confirmationDialog?.open) confirmationDialog.close();
    for (const form of document.querySelectorAll('form[data-pending]')) {
        delete form.dataset.pending;
        form.removeAttribute('aria-busy');
        form.querySelector('[data-submit-status]')?.setAttribute('hidden', '');
        for (const button of form.querySelectorAll('button[aria-disabled], button[aria-busy]')) {
            button.removeAttribute('aria-disabled');
            button.removeAttribute('aria-busy');
        }
    }
});

document.addEventListener('DOMContentLoaded', () => {
    if (document.documentElement.dataset.theme === 'system') {
        const preference = matchMedia('(prefers-color-scheme: dark)');
        const markTheme = () => {
            const theme = preference.matches ? 'dark' : 'light';
            for (const button of document.querySelectorAll('[data-theme-choice]'))
                button.setAttribute('aria-pressed', String(button.dataset.themeChoice === theme));
        };
        markTheme();
        preference.addEventListener('change', markTheme);
    }
    const nameField = document.querySelector('[data-preview-source]');
    const preview = document.querySelector('[data-preview-name]');
    if (nameField && preview) {
        const placeholder = preview.textContent;
        const updatePreview = () => { preview.textContent = nameField.value.trim() || placeholder; };
        nameField.addEventListener('input', updatePreview);
        window.addEventListener('pageshow', updatePreview);
        updatePreview();
    }
    const compactNav = matchMedia('(width < 75rem)');
    compactNav.addEventListener('change', () => {
        const drawer = document.querySelector('[data-nav-drawer][data-open]');
        if (compactNav.matches || !drawer) return;
        drawer.removeAttribute('data-open');
        document.body.removeAttribute('data-drawer-locked');
        document.querySelector('[data-drawer-backdrop]')?.setAttribute('hidden', '');
        document.querySelector('[data-drawer-open]')?.setAttribute('aria-expanded', 'false');
    });
    for (const select of document.querySelectorAll('[data-staff-action]')) {
        const field = select.form.querySelector('[data-staff-value]');
        const label = select.form.querySelector('label[for="' + field.id + '"]');
        const update = () => {
            select.form.toggleAttribute('data-danger', ['remove', 'suspend', 'deny'].includes(select.value));
            const kind = ['assign', 'remove'].includes(select.value) ? 'role' :
                ['allow', 'deny', 'clear'].includes(select.value) ? 'permission' : '';
            for (const group of field.querySelectorAll('optgroup')) {
                group.disabled = group.hidden = group.dataset.kind !== kind;
            }
            if (field.selectedOptions[0]?.closest('optgroup')?.disabled) field.value = '';
            field.required = Boolean(kind);
            field.disabled = field.hidden = label.hidden = !kind;
        };
        select.addEventListener('change', update);
        select.form.addEventListener('reset', () => queueMicrotask(update));
        update();
    }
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
    const form = document.querySelector(
        '[data-team-invitation], [data-password-recovery], [data-email-change], [data-confirmation-link]');
    if (!form) return;
    const fragment = window.location.hash;
    // Replace the incoming link before staging. Only the app-selected language belongs in history.
    const clean = new URL(window.location.pathname, window.location.origin);
    clean.searchParams.set('culture', document.documentElement.lang === 'ar' ? 'ar' : 'en');
    window.history.replaceState(null, '', clean);
    if (!fragment) return;
    if (form.hasAttribute('data-confirmation-link')) {
        const value = /^#([1-9][0-9]{0,18})[.]([A-Za-z0-9_-]{1,2048})$/.exec(fragment);
        if (value) {
            form.elements.namedItem('userId').value = value[1];
            form.elements.namedItem('token').value = value[2];
        }
    } else {
        const token = /^#([A-F0-9]{64})$/.exec(fragment);
        if (token) form.elements.namedItem('token').value = token[1];
    }
    form.requestSubmit();
});

// Server-rendered messages also work without JavaScript. Enhance each form independently.
function formFields(form) {
    return Array.from(form.elements).filter(field => field.matches('input,select,textarea') && field.willValidate);
}

function errorNode(field) {
    const linked = (field.getAttribute('aria-describedby') || '').split(/\s+/)
        .map(id => document.getElementById(id)).find(node => node?.matches('[data-valmsg-for], [data-field-error]'));
    if (linked) return linked;
    const existing = Array.from(field.form.querySelectorAll('[data-valmsg-for]')).find(node => node.dataset.valmsgFor === field.name);
    const node = existing || document.createElement('span');
    if (!existing) {
        node.dataset.fieldError = '';
        (field.closest('.ui-field, label') || field).after(node);
    }
    node.id ||= 'form-error-' + (++errorSequence);
    const ids = new Set((field.getAttribute('aria-describedby') || '').split(/\s+/).filter(Boolean));
    ids.add(node.id);
    field.setAttribute('aria-describedby', [...ids].join(' '));
    return node;
}

function validateLocalizedField(field) {
    const { requiredMessage, typeMessage, lengthMessage, matchId, matchMessage, patternMessage } = field.dataset;
    field.setCustomValidity('');
    const validity = field.validity;
    const blank = field.required && (['text', 'email', 'search'].includes(field.type) || field.autocomplete === 'new-password') && !field.value.trim();
    const peer = matchId && document.getElementById(matchId);
    let message = '';
    if (validity.valueMissing || blank) message = requiredMessage || document.body.dataset.validationRequired;
    else if (validity.typeMismatch) message = typeMessage || document.body.dataset.validationInvalid;
    else if (validity.tooShort || validity.tooLong) message = lengthMessage || document.body.dataset.validationInvalid;
    else if (validity.patternMismatch) message = patternMessage || document.body.dataset.validationInvalid;
    else if (peer?.form === field.form && field.value && field.value !== peer.value) message = matchMessage;
    else if (!validity.valid) message = document.body.dataset.validationInvalid;
    field.setCustomValidity(message || '');
    return field.validity.valid;
}

let errorSequence = 0;
function displayValidation(field) {
    const valid = validateLocalizedField(field);
    const node = errorNode(field);
    node.textContent = valid ? '' : field.validationMessage;
    node.classList.toggle('field-validation-valid', valid);
    node.classList.toggle('field-validation-error', !valid);
    field.classList.toggle('input-validation-error', !valid);
    field.setAttribute('aria-invalid', String(!valid));
    return valid;
}

function updateClientSummary(form, invalid) {
    let summary = form.querySelector('[data-client-summary]');
    if (!summary && !invalid.length) return;
    if (!summary) {
        summary = document.createElement('div');
        summary.dataset.clientSummary = '';
        summary.className = 'ui-feedback ui-feedback--error validation-summary-errors';
        summary.setAttribute('role', 'alert');
        form.prepend(summary);
    }
    summary.hidden = !invalid.length;
    summary.replaceChildren();
    if (!invalid.length) return;
    const list = document.createElement('ul');
    for (const field of invalid) {
        const item = document.createElement('li');
        item.textContent = field.validationMessage;
        list.append(item);
    }
    const heading = document.createElement('p');
    heading.textContent = document.body.dataset.validationHeading;
    summary.append(heading, list);
}

function clearServerError(field) {
    const key = errorNode(field).dataset.issueKey || field.name;
    for (const summary of document.querySelectorAll('[data-server-summary]')) {
        for (const item of summary.querySelectorAll('[data-error-key]')) {
            if (key && item.dataset.errorKey === key) item.remove();
        }
        if (!summary.querySelector('li')) summary.hidden = true;
    }
}

function validateSubmittedForm(form) {
    const invalid = formFields(form).filter(field => !displayValidation(field));
    updateClientSummary(form, invalid);
    if (invalid.length) invalid[0].focus();
    return !invalid.length;
}

document.addEventListener('DOMContentLoaded', () => {
    for (const form of document.forms) {
        if (form.method !== 'post' || !formFields(form).some(field => field.name)) continue;
        form.dataset.inlineValidation = '';
        form.noValidate = true;
        for (const field of formFields(form)) {
            validateLocalizedField(field);
            if (field.classList.contains('input-validation-error') || form.querySelector('[data-valmsg-for="' + CSS.escape(field.name) + '"].field-validation-error')) {
                field.setAttribute('aria-invalid', 'true');
                errorNode(field);
            }
        }
        form.addEventListener('input', event => {
            const field = event.target;
            if (!field.matches('input,select,textarea')) return;
            for (const candidate of formFields(form)) {
                if (candidate !== field && (!field.id || candidate.dataset.matchId !== field.id)) continue;
                if (candidate.getAttribute('aria-invalid') === 'true') {
                    if (displayValidation(candidate)) clearServerError(candidate);
                } else validateLocalizedField(candidate);
            }
            const summary = form.querySelector('[data-client-summary]');
            if (summary) updateClientSummary(form, formFields(form).filter(item => !item.validity.valid && item.getAttribute('aria-invalid') === 'true'));
        });
        form.addEventListener('reset', () => {
            for (const field of formFields(form)) {
                field.setCustomValidity('');
                field.removeAttribute('aria-invalid');
                field.classList.remove('input-validation-error');
            }
            form.querySelectorAll('[data-field-error], [data-valmsg-for]').forEach(node => node.textContent = '');
            form.querySelector('[data-client-summary]')?.setAttribute('hidden', '');
        });
    }
    const first = document.querySelector('form [aria-invalid=true]');
    if (first) {
        for (let parent = first.parentElement; parent; parent = parent.parentElement)
            if (parent instanceof HTMLDetailsElement) parent.open = true;
        first.focus();
    } else {
        const summary = document.querySelector('.validation-summary-errors:not([hidden]), .ui-feedback[role=alert]:not([hidden]), main p[role=alert]');
        if (summary) { summary.tabIndex = -1; summary.focus(); }
    }
});
