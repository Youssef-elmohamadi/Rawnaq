# Rawnaq — Responsive Specification

Version: 1.0 | Status: Approved | Target: MVP

References: DESIGN_SYSTEM.md, UI.md, UX.md, ANIMATIONS.md

## 1. General principles
- Support desktop, tablet and mobile without removing essential functionality or data.
- Use mobile-first Tailwind CSS and flexible layouts in Razor Pages; no additional frontend framework.
- Support Arabic RTL, English LTR, light, dark and system themes.
- Avoid page-level horizontal overflow; allow it within wide data tables when necessary.

## 2. Navigation
- Desktop: persistent, collapsible sidebar.
- Tablet: hideable sidebar; adapt content columns to available width.
- Mobile: on-demand sidebar with clear open and close controls.
- Sidebar placement follows language direction. Keep account, balance and essential navigation accessible.

## 3. Dashboard and cards
- Desktop: use available width for multi-column layouts.
- Tablet: reduce columns as space decreases.
- Mobile: stack statistics cards vertically in a clear priority order. Reduce secondary visual detail without hiding essential information.

## 4. Tables and projects
- Provide horizontal scrolling inside wide tables on small screens.
- Keep the first identifying column sticky where practical, using logical direction-aware positioning.
- Preserve important fields and row actions; do not silently hide essential data.
- Project grid adapts its column count; table view remains available.

## 5. Touch and forms
- Make buttons and interactive targets comfortable for touch; do not rely solely on hover.
- Keep forms, dialogs, upload, processing, review, export and support usable on small screens.
- Respect reduced-motion preferences and shared loading/error states.

## 6. Implementation and acceptance
- Use shared components and design tokens. Prefer content-driven breakpoints and standard Tailwind responsive utilities.
- Verify navigation, tables, cards, forms and core user journeys on desktop, tablet and mobile, in both languages and themes.
- Check keyboard access, zoom, touch interaction and absence of unintended horizontal page scrolling.
- Exact breakpoint thresholds and device test matrix are implementation details, subject to validation; no new product features are implied.

## 7. UI-R2 shared layouts

Authentication uses an edge-to-edge split form and product panel from 44rem. Below 44rem the form uses the full width, and the decorative panel is hidden. The dashboard sidebar collapses in place with logical alignment in both reading directions. Use content-driven wrapping for topbar controls and retain the page's current route.
