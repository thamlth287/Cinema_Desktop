// Trợ lý đặt vé CinemaHub: widget nổi trên mọi trang Cổng khách.
// - Gọi API /khach/api/tro-ly (cookie phiên khách + antiforgery token); hội thoại lưu ở server theo phiên nên chuyển trang/đóng mở vẫn giữ.
// - Văn bản AI hiển thị bằng Markdown tối giản dựng qua DOM (textContent), không dùng innerHTML để chống XSS.
// - Thẻ và nút do Backend dựng; liên kết chỉ được mở nếu là trang nội bộ (/khach/…, /api/movies/…).
(() => {
    'use strict';
    const root = document.getElementById('cinemahub-assistant');
    if (!root || !window.fetch || !window.TextDecoder) return;

    const api = root.dataset.api;
    const $ = selector => root.querySelector(selector);
    const toggle = $('#assistant-toggle');
    const panel = $('#assistant-window');
    const log = $('.assistant-log');
    const form = $('.assistant-form');
    const input = $('#assistant-input');
    const sendButton = $('.assistant-send');
    const progressBar = $('.assistant-progress');
    const subtitle = $('.assistant-subtitle');
    const dot = $('.assistant-dot');
    const STATE_KEY = 'cinemahub.assistant.view';
    const reduceMotion = window.matchMedia?.('(prefers-reduced-motion: reduce)').matches;

    let token = '';
    let loaded = false;
    let loading = null;
    let busy = false;
    let signedIn = false;
    let starters = [];
    let hasMessages = false;
    let holdingSeats = false;

    // ===== Dựng DOM an toàn =====
    function el(tag, className, text) {
        const node = document.createElement(tag);
        if (className) node.className = className;
        if (text !== undefined && text !== null) node.textContent = text;
        return node;
    }

    function inline(parent, text) {
        const pattern = /\*\*([^*]+)\*\*|\*([^*\s][^*]*)\*/g;
        let last = 0;
        for (const match of text.matchAll(pattern)) {
            parent.append(text.slice(last, match.index));
            parent.append(el(match[1] !== undefined ? 'strong' : 'em', null, match[1] ?? match[2]));
            last = match.index + match[0].length;
        }
        parent.append(text.slice(last));
    }

    function markdown(text) {
        const fragment = document.createDocumentFragment();
        for (const block of String(text || '').trim().split(/\n{2,}/)) {
            const lines = block.split('\n').filter(line => line.trim() !== '');
            if (lines.length === 0) continue;
            const bullet = /^\s*[-*•]\s+/, numbered = /^\s*\d+[.)]\s+/;
            if (lines.every(line => bullet.test(line)) || lines.every(line => numbered.test(line))) {
                const list = el(bullet.test(lines[0]) ? 'ul' : 'ol');
                for (const line of lines) {
                    const item = el('li');
                    inline(item, line.replace(bullet, '').replace(numbered, ''));
                    list.append(item);
                }
                fragment.append(list);
                continue;
            }
            const paragraph = el('p');
            lines.forEach((line, i) => {
                if (i > 0) paragraph.append(el('br'));
                inline(paragraph, line);
            });
            fragment.append(paragraph);
        }
        return fragment;
    }

    function safePath(value) {
        try {
            const url = new URL(value, location.origin);
            if (url.origin !== location.origin || !/^\/(khach|api\/movies)\//.test(url.pathname)) return null;
            return url.pathname + url.search + url.hash;
        } catch {
            return null;
        }
    }

    const safeImage = value => typeof value === 'string' && /^\/customer\/posters\/[\w.-]+\.jpg$/.test(value) ? value : null;

    function actionElement(action, className) {
        if (action.kind === 'link') {
            const href = safePath(action.value);
            if (!href) return null;
            const link = el('a', className, action.label);
            link.href = href;
            if (href.startsWith('/api/movies/')) {
                link.target = '_blank';
                link.rel = 'noopener';
            } else {
                // Sang trang đặt vé/thanh toán: thu nhỏ để không che nội dung, hội thoại vẫn giữ
                link.addEventListener('click', () => remember('min'));
            }
            return link;
        }
        if (action.kind !== 'ask') return null;
        const button = el('button', className, action.label);
        button.type = 'button';
        button.addEventListener('click', () => ask(action.value));
        return button;
    }

    function card(data, type) {
        const article = el('article', 'assistant-card assistant-card-' + type);
        const image = safeImage(data.image);
        if (image) {
            const img = el('img', 'assistant-poster');
            img.src = image;
            img.alt = '';
            img.loading = 'lazy';
            article.append(img);
        }
        const body = el('div', 'assistant-card-body');
        body.append(el('h4', 'assistant-card-title', data.title));
        if (data.subtitle) body.append(el('p', 'assistant-card-subtitle', data.subtitle));
        if (data.text) body.append(el('p', 'assistant-card-text', data.text));
        if (data.lines?.length) {
            const list = el('ul', 'assistant-card-lines');
            data.lines.forEach(line => list.append(el('li', null, line)));
            body.append(list);
        }
        if (data.highlight) body.append(el('p', 'assistant-card-highlight', data.highlight));
        const actions = (data.actions || []).map(a => actionElement(a, 'assistant-card-action')).filter(Boolean);
        if (actions.length) {
            const row = el('div', 'assistant-card-actions');
            row.append(...actions);
            body.append(row);
        }
        article.append(body);
        return article;
    }

    function renderBlocks(container, blocks) {
        for (const block of blocks || []) {
            const type = ['movies', 'showtimes', 'summary', 'list'].includes(block.type) ? block.type : 'list';
            const section = el('section', 'assistant-block assistant-block-' + type);
            if (block.title) section.append(el('h3', 'assistant-block-title', block.title));
            const cards = el('div', 'assistant-cards');
            block.cards.forEach(c => cards.append(card(c, type)));
            section.append(cards);
            container.append(section);
        }
    }

    function renderActions(container, actions) {
        log.querySelectorAll('.assistant-actions').forEach(old => old.remove());   // nút gợi ý chỉ giữ ở tin nhắn mới nhất
        const buttons = (actions || []).map(a => actionElement(a, 'assistant-chip')).filter(Boolean);
        if (!buttons.length) return;
        const row = el('div', 'assistant-actions');
        row.setAttribute('aria-label', 'Gợi ý tiếp theo');
        row.append(...buttons);
        container.append(row);
    }

    function botMessage() {
        const item = el('div', 'assistant-msg assistant-msg-bot');
        item.append(el('span', 'assistant-msg-avatar', 'AI'));
        const bubble = el('div', 'assistant-bubble');
        item.append(bubble);
        log.append(item);
        return { item, bubble };
    }

    function addUser(text) {
        const item = el('div', 'assistant-msg assistant-msg-user');
        item.append(el('div', 'assistant-bubble', text));
        log.append(item);
    }

    function addBot(message) {
        const { item, bubble } = botMessage();
        bubble.append(markdown(message.text));
        renderBlocks(item, message.blocks);
        renderActions(item, message.actions);
        setProgress(message.progress);
        hasMessages = true;
    }

    function addNotice(text, retry) {
        const { item, bubble } = botMessage();
        bubble.classList.add('assistant-bubble-error');
        bubble.append(el('p', null, text));
        const actions = [{ label: 'Xem danh sách phim', kind: 'link', value: '/khach' }];
        if (retry) actions.unshift({ label: 'Thử lại', kind: 'ask', value: retry });
        renderActions(item, actions);
    }

    function welcome() {
        const { item, bubble } = botMessage();
        bubble.append(el('p', null, 'Xin chào! Mình là trợ lý CinemaHub. Mình có thể gợi ý phim, xem lịch chiếu, giá vé, khuyến mãi và giữ ghế giúp bạn.'));
        bubble.append(el('p', 'assistant-hint', 'Bạn có thể hỏi tự nhiên, kể cả gõ không dấu. Câu hỏi thường gặp:'));
        renderActions(item, starters);
    }

    function setProgress(progress) {
        holdingSeats = Boolean(progress?.seats);
        if (!progress) {
            progressBar.hidden = true;
            progressBar.textContent = '';
            return;
        }
        const parts = [progress.movie, progress.showtime, progress.tickets ? progress.tickets + ' vé' : null,
            progress.seats ? 'Ghế ' + progress.seats : null, progress.total ? 'Tạm tính ' + progress.total : null].filter(Boolean);
        progressBar.replaceChildren(el('strong', null, progress.step === 'draft' ? 'Đơn nháp: ' : 'Đang đặt: '), parts.join(' · '));
        progressBar.hidden = parts.length === 0;
    }

    let typingNode = null;
    function showTyping(text) {
        if (!typingNode) {
            typingNode = el('div', 'assistant-msg assistant-msg-bot assistant-typing');
            typingNode.append(el('span', 'assistant-msg-avatar', 'AI'));
            const bubble = el('div', 'assistant-bubble');
            const dots = el('span', 'assistant-dots');
            dots.setAttribute('aria-hidden', 'true');
            dots.append(el('i'), el('i'), el('i'));
            bubble.append(dots, el('span', 'assistant-typing-text'));
            typingNode.append(bubble);
        }
        typingNode.querySelector('.assistant-typing-text').textContent = text || 'Đang trả lời…';
        log.append(typingNode);
        scrollToEnd();
    }

    function hideTyping() {
        typingNode?.remove();
    }

    function scrollToEnd() {
        requestAnimationFrame(() => log.scrollTo({ top: log.scrollHeight, behavior: reduceMotion ? 'auto' : 'smooth' }));
    }

    // ===== Gọi API =====
    async function post(path, body) {
        return fetch(api + path, {
            method: 'POST',
            credentials: 'same-origin',
            headers: { 'Content-Type': 'application/json', 'RequestVerificationToken': token },
            body: JSON.stringify(body || {}),
        });
    }

    async function load() {
        if (loaded) return;
        if (loading) return loading;
        loading = (async () => {
            showTyping('Đang tải hội thoại…');
            try {
                const response = await fetch(api, { credentials: 'same-origin', headers: { Accept: 'application/json' } });
                if (!response.ok) throw new Error(String(response.status));
                const data = await response.json();
                token = data.token || '';
                signedIn = Boolean(data.signedIn);
                starters = data.starters || [];
                hideTyping();
                log.replaceChildren();
                if (data.messages?.length) {
                    for (const message of data.messages) {
                        addUser(message.question);
                        addBot(message);
                    }
                } else {
                    welcome();
                }
                if (data.name) subtitle.textContent = 'Xin chào ' + data.name;
                loaded = true;
            } catch {
                hideTyping();
                addNotice('Chưa kết nối được trợ lý. Bạn vẫn có thể xem lịch chiếu và đặt vé từ danh sách phim.');
            } finally {
                loading = null;
                scrollToEnd();
            }
        })();
        return loading;
    }

    // Antiforgery token gắn với danh tính hiện tại: sau khi tạo phiên (hoặc phiên đổi) lấy lại token mới
    async function refreshToken() {
        const response = await fetch(api, { credentials: 'same-origin', headers: { Accept: 'application/json' } });
        if (!response.ok) return false;
        const data = await response.json();
        token = data.token || token;
        signedIn = Boolean(data.signedIn);
        return true;
    }

    async function ensureSession() {
        if (signedIn) return true;
        let response = await post('/phien');
        if (response.status === 400 && await refreshToken()) response = await post('/phien');
        if (!response.ok) return false;
        await refreshToken();
        return signedIn;
    }

    async function ask(text) {
        const question = String(text || '').trim().slice(0, 600);
        if (!question || busy) return;
        open();
        await load();
        busy = true;
        input.value = '';
        autosize();
        setBusy(true);
        addUser(question);
        showTyping('Trợ lý đang đọc yêu cầu…');
        let received = false;
        let preview = null;   // thẻ dữ liệu hiện trước trong lúc trợ lý soạn lời tư vấn
        try {
            if (!await ensureSession()) throw new Error('session');
            let response = await post('/tin-nhan', { question });
            if (response.status === 400 && await refreshToken()) response = await post('/tin-nhan', { question });
            if (response.status === 401) {
                signedIn = false;
                hideTyping();
                addNotice('Phiên đặt vé đã hết hạn. Bấm “Thử lại” để bắt đầu phiên mới (ghế giữ trước đó sẽ được giải phóng).', question);
                return;
            }
            if (response.status === 429) {
                hideTyping();
                addNotice('Bạn đang gửi hơi nhanh. Hãy thử lại sau một phút nhé.', question);
                return;
            }
            if (!response.ok || !response.body) throw new Error(String(response.status));
            const reader = response.body.getReader();
            const decoder = new TextDecoder();
            let buffer = '';
            for (;;) {
                const { value, done } = await reader.read();
                if (done) break;
                buffer += decoder.decode(value, { stream: true });
                let newline;
                while ((newline = buffer.indexOf('\n')) >= 0) {
                    const line = buffer.slice(0, newline).trim();
                    buffer = buffer.slice(newline + 1);
                    if (!line) continue;
                    let event;
                    try { event = JSON.parse(line); } catch { continue; }
                    if (event.type === 'status' || event.type === 'step') showTyping(event.type === 'status' ? event.text : 'Đang kiểm tra bước tiếp theo…');
                    else if (event.type === 'cards' && Array.isArray(event.blocks)) {
                        preview?.remove();
                        const { item, bubble } = botMessage();
                        bubble.append(markdown(event.text || 'Kết quả từ hệ thống:'));
                        renderBlocks(item, event.blocks);
                        preview = item;
                        showTyping('Đang soạn lời tư vấn…');
                    } else if (event.type === 'message') {
                        received = true;
                        hideTyping();
                        preview?.remove();
                        addBot(event.message);
                    } else if (event.type === 'error') {
                        received = true;
                        hideTyping();
                        addNotice(event.text || 'Trợ lý chưa trả lời được.', question);
                    }
                }
            }
            if (!received) throw new Error('incomplete');
        } catch {
            hideTyping();
            if (!received) addNotice('Mất kết nối với trợ lý. Bạn thử lại nhé.', question);
        } finally {
            busy = false;
            setBusy(false);
            scrollToEnd();
            if (panel.hidden || root.classList.contains('minimized')) dot.hidden = false;
            else input.focus({ preventScroll: true });
        }
    }

    function setBusy(value) {
        sendButton.disabled = value;
        input.setAttribute('aria-busy', String(value));
        log.querySelectorAll('.assistant-chip, .assistant-card-action').forEach(button => {
            if (button.tagName === 'BUTTON') button.disabled = value;
        });
    }

    async function newConversation() {
        if (busy) return;
        if (holdingSeats && !window.confirm('Bắt đầu cuộc trò chuyện mới? Ghế trợ lý đang giữ cho bạn sẽ được giải phóng.')) return;
        await load();
        if (signedIn) {
            let response = await post('/moi');
            if (response.status === 400 && await refreshToken()) response = await post('/moi');
            if (response.status === 401) signedIn = false;
        }
        log.replaceChildren();
        setProgress(null);
        hasMessages = false;
        welcome();
        input.focus();
    }

    // ===== Mở / thu nhỏ / đóng =====
    function remember(view) {
        try { sessionStorage.setItem(STATE_KEY, view); } catch { }
    }

    function open() {
        panel.hidden = false;
        root.classList.add('open');
        root.classList.remove('minimized');
        toggle.setAttribute('aria-expanded', 'true');
        dot.hidden = true;
        remember('open');
        load().then(() => {
            scrollToEnd();
            if (!busy) input.focus({ preventScroll: true });
        });
    }

    function minimize() {
        root.classList.add('minimized');
        remember('min');
        toggle.setAttribute('aria-expanded', 'false');
    }

    function close() {
        panel.hidden = true;
        root.classList.remove('open', 'minimized');
        toggle.setAttribute('aria-expanded', 'false');
        remember('closed');
        toggle.focus();
    }

    function autosize() {
        input.style.height = 'auto';
        input.style.height = Math.min(input.scrollHeight, 120) + 'px';
    }

    toggle.addEventListener('click', () => panel.hidden || root.classList.contains('minimized') ? open() : close());
    // Tải sẵn lịch sử và token khi khách sắp bấm (rê chuột, chạm, focus) để cửa sổ mở ra là có nội dung ngay
    const prefetch = () => { if (!loaded && !loading) load(); };
    for (const name of ['pointerenter', 'touchstart', 'focus']) toggle.addEventListener(name, prefetch, { once: true, passive: true });
    $('#assistant-expand').addEventListener('click', () => root.classList.contains('minimized') ? open() : null);
    $('#assistant-minimize').addEventListener('click', minimize);
    $('#assistant-close').addEventListener('click', close);
    $('#assistant-new').addEventListener('click', newConversation);
    form.addEventListener('submit', event => {
        event.preventDefault();
        ask(input.value);
    });
    input.addEventListener('input', autosize);
    input.addEventListener('keydown', event => {
        if (event.key === 'Enter' && !event.shiftKey && !event.isComposing) {
            event.preventDefault();
            ask(input.value);
        }
    });
    panel.addEventListener('keydown', event => {
        if (event.key === 'Escape') minimize();
    });

    // Các nút khác trên trang có thể mở trợ lý: <a data-assistant-open> hoặc data-assistant-ask="câu hỏi"
    document.addEventListener('click', event => {
        const trigger = event.target.closest?.('[data-assistant-open], [data-assistant-ask]');
        if (!trigger || root.contains(trigger)) return;
        event.preventDefault();
        if (trigger.dataset.assistantAsk) ask(trigger.dataset.assistantAsk);
        else open();
    });
    window.CinemaHubAssistant = { open, ask };

    // Giữ trạng thái mở/thu nhỏ khi chuyển trang trong cùng phiên trình duyệt
    let view = null;
    try { view = sessionStorage.getItem(STATE_KEY); } catch { }
    if (view === 'open' && !root.classList.contains('compact')) open();
    else if (view === 'open' || view === 'min') {
        open();
        minimize();
    }
})();
