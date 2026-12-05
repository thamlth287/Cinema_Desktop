// Trợ lý đặt vé: gửi câu hỏi bằng fetch và hiển thị dần từng bước (NDJSON) thay vì chờ tải lại cả trang.
// Không có JavaScript hoặc trình duyệt không hỗ trợ stream: form vẫn gửi theo cách thường.
(() => {
    const form = document.getElementById('latest');
    if (!form || !window.fetch || !window.ReadableStream || !window.TextDecoder) return;
    const status = form.querySelector('[role=status]');
    const button = form.querySelector('button[type=submit]');
    const input = form.querySelector('#question');

    function bubble(question) {
        const article = document.createElement('article');
        article.className = 'panel streaming';
        const q = document.createElement('p');
        q.className = 'question';
        q.innerHTML = '<strong>Bạn</strong> · ';
        q.append(question);
        const steps = document.createElement('div');
        steps.className = 'answer';
        const live = document.createElement('p');
        live.className = 'live';
        live.setAttribute('role', 'status');
        article.append(q, steps, live);
        form.before(article);
        return { steps, live };
    }

    // Nút chọn nhanh: điền câu hỏi vào ô chat rồi gửi qua luồng stream như khách tự gõ
    document.querySelectorAll('form.chips').forEach(chips => chips.addEventListener('submit', event => {
        const value = event.submitter && event.submitter.value;
        if (!value || button.disabled) return;
        event.preventDefault();
        input.value = value;
        chips.querySelectorAll('button').forEach(b => b.disabled = true);
        if (form.requestSubmit) form.requestSubmit(); else form.dispatchEvent(new Event('submit', { cancelable: true }));
    }));

    form.addEventListener('submit', async event => {
        const question = input.value.trim();
        if (!question) return;
        event.preventDefault();
        button.disabled = true;
        status.textContent = '';
        const view = bubble(question);
        view.live.textContent = 'Đang gửi…';
        const url = new URL(form.action || location.href, location.href);
        url.searchParams.set('handler', 'Stream');
        let finished = false;
        try {
            const response = await fetch(url, { method: 'POST', body: new FormData(form), credentials: 'same-origin' });
            if (!response.ok || !response.body) {
                view.live.textContent = response.status === 429
                    ? 'Bạn đã gửi quá nhiều tin nhắn. Hãy thử lại sau một phút.'
                    : 'Trợ lý chưa phản hồi được. Bạn có thể thử lại hoặc đặt vé từ danh sách phim.';
                button.disabled = false;
                return;
            }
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
                    const message = JSON.parse(line);
                    if (message.type === 'status') view.live.textContent = message.text;
                    else if (message.type === 'step') {
                        const p = document.createElement('p');
                        p.textContent = message.text;
                        view.steps.append(p);
                        view.live.textContent = 'Đang kiểm tra bước tiếp theo…';
                    } else if (message.type === 'done') finished = true;
                    else if (message.type === 'error') view.live.textContent = message.text;
                }
            }
        } catch {
            view.live.textContent = 'Mất kết nối với trợ lý. Hãy tải lại trang để xem kết quả mới nhất.';
        }
        if (finished) {
            // Tải lại để hiện nút "Mở sơ đồ ghế" / "Xem đơn và xác nhận" của tin nhắn vừa lưu
            view.live.textContent = 'Xong.';
            location.replace(location.pathname + '?t=' + Date.now() + '#latest');
        } else {
            button.disabled = false;
        }
    });
})();
