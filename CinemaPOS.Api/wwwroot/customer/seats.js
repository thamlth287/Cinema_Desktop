const form = document.querySelector("#seat-map");
const panel = form.querySelector("fieldset");
const message = document.querySelector("#seat-message");
const expiry = document.querySelector("#hold-expiry");
const cart = document.querySelector("#seat-cart");
const buttons = new Map(Array.from(panel.querySelectorAll(".seat"), button => [Number(button.value), button]));
let generation = 0;
let refreshing = false;
const reconnecting = "Chưa cập nhật được sơ đồ. Đang thử kết nối lại.";

async function update(button) {
    const version = generation;
    const options = { headers: { Accept: "application/json" }, cache: "no-store", signal: AbortSignal.timeout(15000) };
    if (button) {
        options.method = "POST";
        options.body = new FormData(form);
        options.body.set("seatIds", button.value);
    }
    const response = await fetch(button ? button.formAction : form.dataset.state, options);
    if (version !== generation) return;
    if (response.redirected) {
        location.assign(response.url);
        return;
    }
    if (!response.ok && response.status !== 409) throw new Error();
    const state = await response.json();
    if (version !== generation) return;
    for (const seat of state.seats) {
        const control = buttons.get(seat.id);
        const mine = seat.status === "HeldByMe";
        control.dataset.status = seat.status;
        control.disabled = !state.canHold || (!mine && seat.status !== "Available");
        control.setAttribute("aria-pressed", String(mine));
        control.setAttribute("aria-label", seat.label);
        control.title = seat.label;
        control.formAction = mine ? form.dataset.release : form.dataset.hold;
    }
    expiry.hidden = !state.expires;
    expiry.querySelector("strong").textContent = state.expires ?? "";
    cart.hidden = !state.canHold || !state.expires;
    document.querySelector("#show-started").hidden = state.canHold;
    if (state.message) message.textContent = state.message;
    else if (message.textContent === reconnecting) message.textContent = "";
}

form.addEventListener("submit", async event => {
    event.preventDefault();
    if (!event.submitter || panel.disabled) return;
    generation++;
    panel.disabled = true;
    cart.hidden = true;
    message.textContent = "Đang cập nhật ghế…";
    try {
        await update(event.submitter);
    } catch {
        message.textContent = "Chưa xác nhận được thao tác. Vui lòng kiểm tra trạng thái ghế khi sơ đồ cập nhật.";
    } finally {
        panel.disabled = false;
    }
});

async function refresh() {
    if (document.hidden || refreshing || panel.disabled) return;
    const version = generation;
    refreshing = true;
    try {
        await update();
    } catch {
        if (version === generation) message.textContent = reconnecting;
    } finally {
        refreshing = false;
    }
}

setInterval(refresh, 3000);
document.addEventListener("visibilitychange", refresh);
