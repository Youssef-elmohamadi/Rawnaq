if (location.hash === '#store-status') {
    const action = document.getElementById('store-status');
    if (action) {
        history.replaceState(history.state, '', location.pathname + location.search);
        action.click();
    }
}

const storeEditor = document.querySelector('[data-store-editor]');
for (const picker of storeEditor?.querySelectorAll('[data-store-color]') ?? []) {
    const field = document.getElementById(picker.dataset.storeColor);
    const sync = () => {
        if (/^#[0-9a-f]{6}$/i.test(field.value)) picker.value = field.value;
    };
    picker.disabled = false;
    sync();
    field.addEventListener('input', sync);
    picker.addEventListener('input', () => {
        field.value = picker.value.toUpperCase();
        field.dispatchEvent(new Event('input', { bubbles: true }));
    });
}

if (storeEditor) {
    const upload = storeEditor.querySelector('input[type=file]');
    const preview = storeEditor.querySelector('[data-store-logo-preview]');
    const saved = storeEditor.querySelector('[data-store-saved-logo]');
    const remove = storeEditor.elements.namedItem('Input.RemoveLogo');
    async function refreshLogo() {
        const file = upload.files[0];
        preview.hidden = true;
        saved.hidden = remove?.checked === true;
        if (!file || remove?.checked || file.size > 2 * 1024 * 1024 ||
            !['image/png', 'image/jpeg', 'image/webp'].includes(file.type)) return;
        try {
            const image = await createImageBitmap(file, { resizeWidth: 56, resizeHeight: 56, resizeQuality: 'high' });
            try {
                if (upload.files[0] !== file || remove?.checked) return;
                const context = preview.getContext('2d');
                context.clearRect(0, 0, preview.width, preview.height);
                context.drawImage(image, 0, 0);
                preview.hidden = false;
                saved.hidden = true;
            } finally { image.close(); }
        } catch { /* Authoritative format validation and feedback come from the server. */ }
    }
    upload.addEventListener('change', refreshLogo);
    remove?.addEventListener('change', refreshLogo);
}
