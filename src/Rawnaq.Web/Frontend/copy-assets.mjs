import { copyFile, mkdir } from 'node:fs/promises';

const local = new URL('../wwwroot/generated/', import.meta.url);
const packages = new URL('../node_modules/', import.meta.url);
const icons = [
    'chevron-down', 'chevron-left', 'chevron-right', 'eye', 'eye-off',
    'search', 'info', 'check', 'circle-alert', 'x', 'menu', 'inbox', 'loader-circle',
    'sun', 'moon', 'monitor', 'panel-left', 'store', 'shield-check', 'sparkles', 'image',
    'file-text', 'file-spreadsheet', 'layers', 'clipboard-list', 'arrow-down-to-line',
    'users', 'settings', 'credit-card',
    'wallet', 'coins', 'lock', 'gift', 'rotate-ccw', 'receipt', 'clock', 'plus',
    'log-out', 'key', 'external-link', 'calendar', 'refresh-cw', 'triangle-alert',
    'circle-check', 'circle-x', 'ban', 'cpu', 'activity', 'upload', 'download',
    'printer', 'layout-grid', 'list', 'trash-2', 'folder-open', 'arrow-left',
    'arrow-right', 'arrow-up-right', 'sliders-horizontal', 'building-2', 'user',
    'pencil', 'zap', 'home', 'shield-alert'
];

for (const directory of ['fonts/', 'icons/', 'licenses/'])
    await mkdir(new URL(directory, local), { recursive: true });

const files = [
    ['@alpinejs/csp/dist/cdn.min.js', 'alpine.js'],
    ...icons.map(icon => ['lucide-static/icons/' + icon + '.svg', 'icons/' + icon + '.svg']),
    ...['arabic', 'latin'].flatMap(script => [400, 500, 600, 700, 800].map(weight => {
        const file = 'cairo-' + script + '-' + weight + '-normal.woff2';
        return ['@fontsource/cairo/files/' + file, 'fonts/' + file];
    })),
    ['@fontsource-variable/inter/files/inter-latin-wght-normal.woff2', 'fonts/inter-latin-wght-normal.woff2'],
    ['@fontsource/cairo/LICENSE', 'licenses/cairo.txt'],
    ['@fontsource-variable/inter/LICENSE', 'licenses/inter.txt'],
    ['lucide-static/LICENSE', 'licenses/lucide.txt']
];
for (const [source, destination] of files)
    await copyFile(new URL(source, packages), new URL(destination, local));

await copyFile(new URL('./licenses/alpine.txt', import.meta.url), new URL('licenses/alpine.txt', local));
