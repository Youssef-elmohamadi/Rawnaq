# Rawnaq — Animation Specification
Version: 1.0 | Target: MVP
References: DESIGN_SYSTEM.md, UI.md, UX.md

## 1. General rules
- Use subtle, purposeful transitions of 150–300 ms. Never delay interaction for decoration.
- Use CSS/Tailwind and Alpine.js; no additional animation libraries, sounds, shaking or exaggerated effects.
- Prefer opacity and transform; avoid layout shifts and expensive effects.

## 2. Navigation
- Use a brief, subtle fade where feasible with Razor Pages; navigation must work without animation.
- Never delay navigation or obscure loading/error states.

## 3. Menus and dialogs
- Use a light fade or short slide on open/close, within the approved duration range.
- Respect RTL/LTR directions. Preserve keyboard access, focus and dismissal behavior.

## 4. Buttons and controls
- Use subtle color or shadow transitions for hover and press. Keep focus visible.
- Loading and disabled states must prevent duplicate submissions; no decorative motion.

## 5. Loading and processing
- Skeletons should match final content dimensions; avoid layout shifts.
- Display actual processing progress when available; otherwise show an indeterminate state without invented percentages.
- Keep pause, failure, retry and completion states clear.

## 6. Reduced motion
- Honor prefers-reduced-motion. Disable nonessential transitions, page fades, slides and skeleton shimmer; use immediate state changes and static loading indicators with text.

## 7. Implementation and acceptance
- Centralize durations and reusable transition classes. Test both themes, both languages, mobile and desktop, keyboard navigation and reduced motion.
- Do not introduce new animation libraries or effects outside this specification without approval.

## 8. UI-R3 landing page

Use five connected steps with realistic product previews, wider SVG curves and a marker for each stage. Reveal the path on scroll, with a restrained highlight inspired by the Rawnaq mark. Keep a static, fully readable path for reduced motion. Use a single-column journey on phones.
