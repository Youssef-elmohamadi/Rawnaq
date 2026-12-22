(() => {
    const root = document.documentElement;
    const small = matchMedia('(max-width: 47.99rem)');
    const tablet = matchMedia('(max-width: 70rem)');
    const key = 'rawnaq.dashboard.sidebar';
    let preference;
    try { preference = localStorage.getItem(key); } catch { /* Storage may be unavailable. */ }
    function syncWidth() {
        root.dataset.rail = String(!small.matches && (preference ? preference === 'rail' : tablet.matches));
    }
    syncWidth();
    document.addEventListener('DOMContentLoaded', () => {
        const shell = document.querySelector('[data-dashboard]');
        if (!shell) return;
        const sidebar = shell.querySelector('.dash-sidebar');
        const drawer = shell.querySelector('.dash-drawer');
        const toggle = shell.querySelector('[data-side-toggle]');
        const palette = shell.querySelector('.dash-palette');
        const search = palette.querySelector('input');
        const trigger = shell.querySelector('[data-search-trigger]');
        const links = Array.from(palette.querySelectorAll('nav a'));
        const column = shell.querySelector('.dash-column');
        const tooltip = document.createElement('div');
        tooltip.className = 'dash-tip';
        tooltip.hidden = true;
        tooltip.setAttribute('aria-hidden', 'true');
        document.body.append(tooltip);
        function sync() {
            syncWidth();
            toggle.setAttribute('aria-expanded', String(small.matches ? drawer.open : root.dataset.rail !== 'true'));
            tooltip.hidden = true;
        }
        function finishDrawer() {
            shell.insertBefore(sidebar, column);
            delete document.body.dataset.dashLocked;
            sync();
            toggle.focus();
        }
        toggle.addEventListener('click', () => {
            if (small.matches) {
                drawer.append(sidebar);
                drawer.showModal();
                document.body.dataset.dashLocked = '';
                sidebar.querySelector('[data-close-drawer]').focus();
            } else {
                preference = root.dataset.rail === 'true' ? 'wide' : 'rail';
                try { localStorage.setItem(key, preference); } catch { /* Keep the current tab usable. */ }
            }
            sync();
        });
        drawer.addEventListener('close', finishDrawer);
        sidebar.querySelector('[data-close-drawer]').addEventListener('click', () => drawer.close());
        small.addEventListener('change', () => { if (drawer.open) drawer.close(); sync(); });
        tablet.addEventListener('change', sync);
        sync();
        function hint(event) {
            const item = event.target.closest('[data-tip]');
            if (!item || root.dataset.rail !== 'true') return;
            const box = item.getBoundingClientRect();
            tooltip.textContent = item.dataset.tip;
            tooltip.hidden = false;
            tooltip.style.top = (box.top + box.height / 2) + 'px';
            tooltip.style.left = (root.dir === 'rtl' ? box.left - tooltip.offsetWidth - 14 : box.right + 14) + 'px';
        }
        for (const name of ['focusin', 'pointerover']) sidebar.addEventListener(name, hint);
        for (const name of ['focusout', 'pointerout']) sidebar.addEventListener(name, () => tooltip.hidden = true);
        sidebar.querySelector('nav').addEventListener('scroll', () => tooltip.hidden = true);
        function filter() {
            const query = search.value.trim().toLocaleLowerCase();
            for (const link of links) link.hidden = !link.textContent.toLocaleLowerCase().includes(query);
            palette.querySelector('[role=status]').hidden = links.some(link => !link.hidden);
        }
        function openSearch() {
            if (document.querySelector('dialog[open]')) return;
            shell.querySelectorAll('.dash-top details[open], .dash-sidebar details[open]').forEach(item => item.open = false);
            search.value = '';
            filter();
            palette.showModal();
            search.focus();
        }
        if (/Mac|iPad|iPhone/.test(navigator.platform)) trigger.querySelector('kbd').textContent = '⌘ K';
        trigger.addEventListener('click', openSearch);
        search.addEventListener('input', filter);
        palette.addEventListener('keydown', event => {
            const visible = links.filter(link => !link.hidden);
            if (!visible.length) return;
            if (event.key === 'Enter' && event.target === search) { event.preventDefault(); visible[0].click(); }
            if (event.key !== 'ArrowDown' && event.key !== 'ArrowUp') return;
            event.preventDefault();
            const index = visible.indexOf(document.activeElement);
            const next = event.key === 'ArrowDown' ? index + 1 : index < 0 ? visible.length - 1 : index - 1;
            visible[(next + visible.length) % visible.length].focus();
        });
        document.addEventListener('keydown', event => {
            if ((event.ctrlKey || event.metaKey) && event.key.toLowerCase() === 'k') {
                event.preventDefault();
                if (palette.open) palette.close(); else openSearch();
            }
            if (event.key === 'Escape') tooltip.hidden = true;
        });
        for (const dialog of [drawer, palette]) dialog.addEventListener('click', event => {
            if (event.target !== dialog) return;
            const r = dialog.getBoundingClientRect();
            if (event.clientX < r.left || event.clientX > r.right || event.clientY < r.top || event.clientY > r.bottom) dialog.close();
        });
    });
})();
