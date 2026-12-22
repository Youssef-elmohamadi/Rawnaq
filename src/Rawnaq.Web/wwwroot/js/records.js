// Progressive enhancement. Without JavaScript every authorized row stays visible.
const listLocale = document.documentElement.lang || 'en';
const compareRecords = new Intl.Collator(listLocale, { sensitivity: 'base', numeric: true });
const formatCount = new Intl.NumberFormat(listLocale);
const normalizeRecord = value => value.normalize('NFKC').toLocaleLowerCase(listLocale).trim();

function enhanceRecords(section) {
    const filters = section.querySelector('[data-filters]');
    if (!filters) return;
    const listId = section.dataset.recordList;
    const table = section.querySelector('table');
    const body = table.tBodies[0];
    const heads = Array.from(table.tHead.rows[0].cells);
    const footer = section.querySelector('.records-footer');
    const size = footer.querySelector('[data-size]');
    const previous = footer.querySelector('[data-prev]');
    const next = footer.querySelector('[data-next]');
    const range = footer.querySelector('[data-range]');
    const controls = filters.elements;
    const rows = Array.from(body.rows, row => {
        const facets = selector => Array.from(row.querySelectorAll(selector), node => node.textContent.trim());
        const values = Array.from(row.cells, cell => {
            if (cell.querySelector('form, details, a')) return '';
            return cell.textContent.trim();
        });
        return { row, values, search: normalizeRecord(values.join(' ') + ' ' + facets('dl dd, [data-search-value]').join(' ')),
            facets: facets('[data-facet]'), roles: facets('[data-role-facet]'), date: row.dataset.date || '' };
    });
    for (const [name, property] of [['facet', 'facets'], ['role', 'roles']]) {
        if (!controls[name]) continue;
        const choices = new Set(rows.flatMap(item => item[property]));
        for (const value of [...choices].sort(compareRecords.compare)) controls[name].add(new Option(value, value));
    }

    // Browser history covers Back/Forward. Carry only list controls across a same-tab edit redirect.
    const key = ['rawnaq-list', section.dataset.listOwner, location.pathname, listLocale, listId].join(':');
    let saved = history.state?.recordLists?.[key] || {};
    try {
        const handoff = JSON.parse(sessionStorage.getItem(key));
        sessionStorage.removeItem(key);
        if (handoff && handoff.until > Date.now()) saved = handoff.state;
    } catch { /* Storage may be disabled. */ }
    const names = ['q', 'facet', 'role', 'from', 'until'].filter(name => controls[name]);
    for (const name of names) {
        const field = controls[name];
        const value = saved[name] || '';
        if (value && field instanceof HTMLSelectElement && !Array.from(field.options).some(option => option.value === value))
            field.add(new Option(value, value));
        field.value = value;
    }
    size.value = ['10', '25', '50'].includes(saved.size) ? saved.size : '10';
    let page = Number.isInteger(saved.page) ? saved.page : 1;
    let column = heads[saved.column]?.dataset.sortable ? saved.column : -1;
    let direction = saved.direction === -1 ? -1 : 1;
    const advanced = filters.querySelector('details');
    if (advanced) advanced.open = Boolean(saved.advanced);
    const getState = () => ({ ...Object.fromEntries(names.map(name => [name, controls[name].value])),
        page, size: size.value, column, direction, advanced: advanced?.open });
    function remember() {
        const old = history.state || {};
        history.replaceState({ ...old, recordLists: { ...old.recordLists, [key]: getState() } }, '');
    }
    function carry(resetPage) {
        try {
            sessionStorage.setItem(key, JSON.stringify({ until: Date.now() + 60000,
                state: { ...getState(), page: resetPage ? 1 : page } }));
        } catch { /* The list remains usable when browser storage is unavailable. */ }
    }
    window.addEventListener('submit', event => {
        if (event.defaultPrevented || event.target.method !== 'post') return;
        const target = new URL(event.submitter?.getAttribute('formaction') || event.target.action, location.href);
        if (target.origin === location.origin && target.pathname === location.pathname) carry(false);
    });
    document.querySelector('[data-next-staff]')?.addEventListener('click', () => carry(true));

    function render(save = true) {
        const query = normalizeRecord(controls.q.value);
        const from = controls.from?.value;
        const until = controls.until?.value;
        if (controls.until) { controls.until.min = from || ''; controls.from.max = until || ''; }
        const invalidRange = Boolean(from && until && from > until);
        section.querySelector('[data-range-error]').hidden = !invalidRange;
        controls.until?.setAttribute('aria-invalid', String(invalidRange));
        const matches = rows.filter(item =>
            (!query || item.search.includes(query)) &&
            (!controls.facet?.value || item.facets.includes(controls.facet.value)) &&
            (!controls.role?.value || item.roles.includes(controls.role.value)) &&
            (!from || item.date >= from) && (!until || item.date <= until));
        if (column >= 0) {
            const value = item => item.row.cells[column].querySelector('time')?.dateTime || item.values[column];
            matches.sort((a, b) => direction * compareRecords.compare(value(a), value(b)));
        }
        const limit = Number(size.value);
        const pages = Math.max(1, Math.ceil(matches.length / limit));
        page = Math.max(1, Math.min(page, pages));
        const start = (page - 1) * limit;
        const visible = matches.slice(start, start + limit);
        const included = new Set(visible.map(item => item.row));
        for (const {row} of rows) row.hidden = !included.has(row);
        // Keep the actual forms, disclosures, and field values when reordering.
        for (const {row} of visible) body.append(row);
        heads.forEach((head, i) => {
            if (head.dataset.sortable) head.setAttribute('aria-sort', i === column ? direction === 1 ? 'ascending' : 'descending' : 'none');
        });
        range.textContent = range.dataset.format.replace('{start}', formatCount.format(matches.length ? start + 1 : 0))
            .replace('{end}', formatCount.format(start + visible.length)).replace('{total}', formatCount.format(matches.length));
        previous.disabled = page <= 1;
        next.disabled = page >= pages;
        section.querySelector('[data-no-records]').hidden = matches.length !== 0;
        const applied = names.filter(name => controls[name].value);
        filters.querySelector('[data-clear]').hidden = !applied.length;
        filters.querySelector('[data-applied]').textContent = applied.map(name => {
            if (name === 'q') return controls[name].value;
            return controls[name].closest('label').firstChild.textContent.trim() + ' · ' + controls[name].value;
        }).join(' / ');
        if (save) remember();
    }
    for (const { row } of rows) {
        Array.from(row.cells).forEach((cell, i) => { cell.dataset.label = heads[i].textContent.trim(); });
    }
    section.classList.add('records-enhanced');
    heads.forEach((head, i) => {
        if (!head.dataset.sortable) return;
        const button = document.createElement('button');
        button.type = 'button';
        button.textContent = head.textContent.trim();
        head.replaceChildren(button);
        button.addEventListener('click', () => {
            direction = column === i ? -direction : 1;
            column = i; page = 1; render();
        });
    });
    filters.addEventListener('submit', event => { event.preventDefault(); page = 1; render(); });
    filters.addEventListener('change', event => {
        if (event.target !== controls.q) { page = 1; render(); }
    });
    controls.q.addEventListener('search', () => { page = 1; render(); });
    filters.addEventListener('reset', () => queueMicrotask(() => { page = 1; render(); controls.q.focus(); }));
    advanced?.addEventListener('toggle', remember);
    size.addEventListener('change', () => { page = 1; render(); });
    previous.addEventListener('click', () => { page--; render(); });
    next.addEventListener('click', () => { page++; render(); });
    filters.hidden = footer.hidden = false;
    // Keep server validation feedback and its employee editor on the visible page.
    const invalidEditor = rows.find(item => item.row.querySelector('details[open]'));
    if (invalidEditor) {
        for (const name of names) controls[name].value = '';
        column = -1;
        page = 1 + Math.floor(rows.indexOf(invalidEditor) / Number(size.value));
    }
    render(false);
}

document.querySelectorAll('[data-record-list]').forEach(enhanceRecords);

// Watch only ordinary editable preferences. Never snapshot passwords, codes or security forms.
const changedSettings = new Set();
const warnUnsaved = event => { event.preventDefault(); event.returnValue = ''; };
function trackSettings(form, dirty) {
    if (dirty) changedSettings.add(form); else changedSettings.delete(form);
    if (changedSettings.size) window.addEventListener('beforeunload', warnUnsaved);
    else window.removeEventListener('beforeunload', warnUnsaved);
}
for (const form of document.querySelectorAll('[data-watch-edits]')) {
    const hasEdits = () => Array.from(form.elements).some(control => {
        if (control instanceof HTMLSelectElement) {
            const initial = Array.from(control.options).findIndex(option => option.defaultSelected);
            return control.selectedIndex !== Math.max(0, initial);
        }
        if (control instanceof HTMLTextAreaElement) return control.value !== control.defaultValue;
        if (!(control instanceof HTMLInputElement) || !control.name || control.type === 'hidden') return false;
        return control.type === 'checkbox' ? control.checked !== control.defaultChecked : control.value !== control.defaultValue;
    });
    form.addEventListener('input', () => trackSettings(form, hasEdits()));
    form.addEventListener('reset', () => trackSettings(form, false));
    window.addEventListener('submit', event => {
        if (event.target === form && !event.defaultPrevented) trackSettings(form, false);
    });
}

// Keep localized constraints and native validation; add inline feedback for plain management fields.
const plainFields = document.querySelectorAll('.dash-main form:not([data-inline-validation]) :is(input,select)[required]');
plainFields.forEach((field, i) => {
    const label = field.labels?.[0];
    if (!label) return;
    const marker = document.createElement('span');
    marker.className = 'record-required';
    marker.setAttribute('aria-hidden', 'true');
    marker.textContent = ' *';
    const caption = label.contains(field) ? label.firstChild : null;
    if (caption?.nodeType === Node.TEXT_NODE) {
        const captionText = document.createElement('span');
        caption.replaceWith(captionText);
        captionText.append(caption, marker);
    } else label.append(marker);

});

for (const form of document.querySelectorAll('.records-editor:has([data-grant-role])')) {
    const role = form.elements.namedItem('role');
    const updateGrants = () => {
        for (const label of form.querySelectorAll('[data-grant-role]')) {
            const allowed = role.value === label.dataset.grantRole;
            label.hidden = !allowed;
            label.querySelector('input').disabled = !allowed;
        }
    };
    role.addEventListener('change', updateGrants);
    form.addEventListener('reset', () => queueMicrotask(updateGrants));
    updateGrants();
}

document.addEventListener('reset', event => {
    const disclosure = event.target.closest('.record-details, .records-create');
    if (disclosure) {
        disclosure.open = false;
        disclosure.querySelector('summary')?.focus();
    }
});
