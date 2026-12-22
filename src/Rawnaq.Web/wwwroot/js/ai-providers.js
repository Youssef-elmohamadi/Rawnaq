(() => {
    const editor = document.querySelector('#provider-editor');
    if (!editor) return;
    const control = name => editor.elements.namedItem(name);
    const kind = control('kind');
    const model = control('model');
    const endpoint = control('baseUrl');
    const customLocked = endpoint.readOnly;
    function update(change) {
        const selected = kind.selectedOptions[0];
        const remote = selected.dataset.remote === 'true';
        const image = kind.value === 'LocalImage';
        const custom = kind.value === 'Custom';
        const origin = selected.dataset.url || '';
        if (change || !custom) endpoint.value = origin;
        endpoint.readOnly = !custom || customLocked;
        control('project').required = kind.value === 'Gemini';
        model.required = !remote;
        if (change) {
            model.value = image ? 'rawnaq-image-v1' : '';
            control('timeout').value = image ? 120 : 30;
            control('rpm').value = remote ? 6 : 60;
            control('credential').value = '';
            control('confirmed').checked = false;
        }
        const currency = control('currency');
        if (kind.value === 'OpenRouter') currency.value = 'USD';
        currency.readOnly = kind.value === 'OpenRouter';
        for (const option of control('target').options) option.disabled = remote && option.index !== 0;
        if (remote) control('target').selectedIndex = 0;
        const options = Array.from(editor.querySelectorAll('datalist option'));
        for (const option of options) option.disabled = option.dataset.kind !== kind.value;
        const capability = options.find(o => !o.disabled && o.value === model.value)?.dataset.capability;
        for (const group of editor.querySelectorAll('[data-for]')) {
            const allowed = group.dataset.for.split(' ');
            let show = allowed.includes(kind.value) || allowed.includes(remote ? 'remote' : 'local') ||
                allowed.includes('all') || (!image && allowed.includes('text'));
            if (image && model.value === 'rawnaq-birefnet-lite-v1' && group.dataset.service)
                show = ['BackgroundRemoval','ImageEnhancement','LightingCorrection','ImageResize'].includes(group.dataset.service);
            if (capability && group.dataset.category && group.dataset.assigned !== 'yes' )
                show = show && group.dataset.category === capability;
            group.hidden = !show;
            for (const field of group.querySelectorAll('input,select,textarea')) field.disabled = !show;
        }
    }
    kind.addEventListener('change', () => update(true));
    model.addEventListener('input', () => update(false));
    update(false);
})();
