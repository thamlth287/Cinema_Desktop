function prepareFilms(signal) {

    const video = document.querySelector('.inline-trailer');
    const error = document.querySelector('.trailer-error');
    if (video && error) {
        const showError = () => { error.hidden = false; };
        video.addEventListener('error', showError);
        if (video.error) showError();
        video.addEventListener('loadedmetadata', () => { error.hidden = true; });
    }

    document.querySelectorAll('.snack-promo-visual img, .snack-image-group img').forEach(img => {
        const hideBroken = () => { img.hidden = true; };
        img.addEventListener('error', hideBroken, { once: true });
        if (img.complete && img.naturalWidth === 0) hideBroken();
    });
    const hero = document.querySelector('[data-film-carousel]');
    if (!hero) return;
    const slides = [...hero.querySelectorAll('[data-film-slide]')];
    if (slides.length < 2) return;
    const controls = hero.querySelector('.film-carousel-controls');
    const dots = [...hero.querySelectorAll('[data-film-dot]')];
    const pauseButton = hero.querySelector('[data-film-pause]');
    const prev = hero.querySelector('[data-film-prev]');
    const next = hero.querySelector('[data-film-next]');
    if (!controls || !pauseButton || !prev || !next || dots.length !== slides.length) return;
    const reducedMotion = window.matchMedia('(prefers-reduced-motion: reduce)');
    let current = 0;
    let paused = reducedMotion.matches;
    let timer;

    function select(index) {
        current = (index + slides.length) % slides.length;
        slides.forEach((slide, i) => { slide.hidden = i !== current; });
        dots.forEach((dot, i) => dot.setAttribute('aria-pressed', String(i === current)));
    }
    function restart() {
        clearInterval(timer);
        if (paused) return;
        timer = setInterval(() => {
            if (!document.hidden && !slides[current].contains(document.activeElement)) {
                select(current + 1);
            }
        }, 5000);
    }
    function updatePause() {
        pauseButton.textContent = paused ? '▶' : 'Ⅱ';
        pauseButton.setAttribute('aria-label', paused ? 'Chạy trình chiếu' : 'Tạm dừng trình chiếu');
        restart();
    }
    dots.forEach((dot, i) => dot.addEventListener('click', () => { select(i); restart(); }));
    prev.addEventListener('click', () => { select(current - 1); restart(); });
    next.addEventListener('click', () => { select(current + 1); restart(); });
    hero.addEventListener('keydown', event => {
        if (event.key !== 'ArrowLeft' && event.key !== 'ArrowRight') return;
        event.preventDefault();
        const focusedSlide = slides[current].contains(document.activeElement);
        select(current + (event.key === 'ArrowRight' ? 1 : -1));
        if (focusedSlide) slides[current].focus({ preventScroll: true });
        restart();
    });
    pauseButton.addEventListener('click', () => { paused = !paused; updatePause(); });
    reducedMotion.addEventListener('change', event => { if (event.matches) { paused = true; updatePause(); } }, { signal });
    controls.hidden = false;
    prev.hidden = next.hidden = false;
    select(0);
    updatePause();
    signal.addEventListener('abort', () => clearInterval(timer), { once: true });
}

// Only swap read-only browsing views. Seat holds, authentication and purchases
// keep their native form submissions, antiforgery tokens and redirect handling.
(() => {
    let lifecycle = new AbortController();
    let pending;
    function prepareAccount() {
        const bar = document.querySelector('.account-switch');
        if (!bar) return;
        const buttons = [...bar.querySelectorAll('button')];
        function select(active) {
            for (const button of buttons) {
                button.setAttribute('aria-pressed', String(active === button));
                document.getElementById(button.getAttribute('aria-controls')).hidden = button !== active;
            }
        }
        bar.hidden = false;
        for (const button of buttons) button.addEventListener('click', () => select(button));
        select(buttons[document.querySelector('#dang-ky .error') || location.hash === '#dang-ky' ? 1 : 0]);
    }

    function browseable(url) {
        return url.origin === location.origin && /^\/khach(?:\/\d+|\/xem\/(?:lich|bap|ve))?\/?$/i.test(url.pathname);
    }

    async function navigate(url, push) {
        pending?.abort();
        const request = pending = new AbortController();
        const main = document.getElementById('main');
        main.setAttribute('aria-busy', 'true');
        try {
            const response = await fetch(url, { signal: request.signal, cache: 'no-store' });
            if (!response.ok || response.redirected || !response.headers.get('content-type')?.includes('text/html')) throw new Error();
            const next = new DOMParser().parseFromString(await response.text(), 'text/html');
            const content = next.querySelector('main#main');
            const bar = next.querySelector('header .topbar');
            if (!content || !bar) throw new Error();
            if (request.signal.aborted) return;
            lifecycle.abort();
            lifecycle = new AbortController();
            if (push) history.pushState({ browse: true }, '', url);
            document.title = next.title;
            document.body.className = next.body.className;
            document.querySelector('header .topbar').replaceWith(bar);
            main.replaceWith(content);
            prepareAccount();
            prepareCombos();
            prepareFilms(lifecycle.signal);
            const target = document.getElementById(url.hash.slice(1)) || content;
            target.tabIndex = -1;
            target.focus({ preventScroll: true });
            if (target === content) window.scrollTo(0, 0);
            else target.scrollIntoView({ block: 'start' });
        } catch {
            if (!request.signal.aborted) location.assign(url.href);
        } finally {
            if (pending === request) main.removeAttribute('aria-busy');
        }
    }

    prepareAccount();
    prepareFilms(lifecycle.signal);
    document.addEventListener('click', event => {
        const link = event.target.closest('header a, main a');
        if (!link || event.defaultPrevented || event.button !== 0 || event.ctrlKey || event.metaKey ||
            event.shiftKey || event.altKey || link.target || link.hasAttribute('download')) return;
        const url = new URL(link.href);
        if (!browseable(url)) return;
        if (url.pathname === location.pathname && url.search === location.search && url.hash) {
            pending?.abort();
            return;
        }
        event.preventDefault();
        navigate(url, true);
    });
    document.addEventListener('submit', event => {
        const form = event.target;
        if (event.defaultPrevented || form.method !== 'get' || !form.matches('.date-filter, #combo-picker')) {
            pending?.abort();
            return;
        }
        const url = new URL(form.action);
        if (!browseable(url)) return;
        event.preventDefault();
        url.search = new URLSearchParams(new FormData(form));
        if (form.closest('.detail-schedule')) url.hash = 'schedule-title';
        navigate(url, true);
    });
    window.addEventListener('popstate', () => navigate(new URL(location.href), false));
    window.addEventListener('pagehide', () => pending?.abort());
})();
