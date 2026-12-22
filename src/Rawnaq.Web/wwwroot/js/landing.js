const comparison = document.querySelector('[data-comparison]');
if (comparison) {
    const slider = comparison.querySelector('input[type=range]');
    const source = comparison.querySelector('[data-original]');
    const output = comparison.querySelector('[data-output]');
    const name = comparison.querySelector('[data-photo-name]');
    const choices = comparison.querySelector('[data-comparison-options]');
    slider.disabled = false;
    choices.hidden = false;
    slider.addEventListener('input', () => comparison.style.setProperty('--comparison-position', slider.value + '%'));
    choices.addEventListener('click', event => {
        const choice = event.target.closest('[data-photo]');
        if (!choice) return;
        source.src = output.src = choice.dataset.photo;
        output.alt = name.textContent = choice.dataset.name;
        for (const option of choices.querySelectorAll('button'))
            option.setAttribute('aria-pressed', String(option === choice));
    });
}

const journey = document.querySelector('[data-journey]');
if (journey) {
    const reduce = matchMedia('(prefers-reduced-motion: reduce)');
    const reveal = journey.querySelector('[data-route-reveal]');
    const revealMobile = journey.querySelector('[data-route-reveal-mobile]');
    const shine = journey.querySelector('linearGradient');
    const activePath = journey.querySelector('.route-active');
    const sparkle = journey.querySelector('[data-route-sparkle]');
    const mobileQuery = matchMedia('(max-width: 48rem)');
    const totalLength = activePath ? activePath.getTotalLength() : 0;
    let visible = false;
    let pending = false;

    function update() {
        pending = false;
        if (reduce.matches) {
            reveal.setAttribute('height', '1000');
            revealMobile?.setAttribute('height', '1000');
            delete journey.dataset.motion;
            return;
        }
        const bounds = journey.getBoundingClientRect();
        const progress = Math.min(1000, Math.max(0, (innerHeight * .76 - bounds.top) / bounds.height * 1000));
        reveal.setAttribute('height', String(progress));
        revealMobile?.setAttribute('height', String(progress));
        shine.setAttribute('y1', String(progress - 115));
        shine.setAttribute('y2', String(progress + 10));
        if (sparkle) {
            if (mobileQuery.matches) {
                journey.style.setProperty('--sparkle-x', '50%');
                journey.style.setProperty('--sparkle-y', `${(progress / 10).toFixed(2)}%`);
            } else if (activePath && totalLength > 0) {
                const pt = activePath.getPointAtLength(totalLength * (progress / 1000));
                journey.style.setProperty('--sparkle-x', `${pt.x.toFixed(2)}%`);
                journey.style.setProperty('--sparkle-y', `${(pt.y / 10).toFixed(2)}%`);
            }
            journey.style.setProperty('--sparkle-rot', `${(progress * 0.36).toFixed(1)}deg`);
        }
        journey.dataset.motion = '';
    }

    function schedule() {
        if (!pending && visible && !reduce.matches) {
            pending = true;
            requestAnimationFrame(update);
        }
    }

    new IntersectionObserver(([entry]) => {
        visible = entry.isIntersecting;
        schedule();
    }).observe(journey);
    addEventListener('scroll', schedule, { passive: true });
    addEventListener('resize', schedule, { passive: true });
    reduce.addEventListener('change', update);
}
