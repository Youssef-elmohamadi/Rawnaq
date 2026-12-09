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
    const shine = journey.querySelector('linearGradient');
    let visible = false;
    let pending = false;

    function update() {
        pending = false;
        if (reduce.matches) {
            reveal.setAttribute('height', '1000');
            delete journey.dataset.motion;
            return;
        }
        const bounds = journey.getBoundingClientRect();
        const progress = Math.min(1000, Math.max(0, (innerHeight * .76 - bounds.top) / bounds.height * 1000));
        reveal.setAttribute('height', String(progress));
        shine.setAttribute('y1', String(progress - 115));
        shine.setAttribute('y2', String(progress + 10));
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
