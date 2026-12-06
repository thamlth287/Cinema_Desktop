const form = document.querySelector("#seat-map");
const panel = form.querySelector("fieldset");
const message = document.querySelector("#seat-message");
const expiry = document.querySelector("#hold-expiry");
const comboForm = document.querySelector("#combo-cart");
const checkout = document.querySelector("#bill-checkout");
const billLines = document.querySelector("#bill-lines");
const billEmpty = document.querySelector("#bill-empty");
const billError = document.querySelector("#bill-error");
const billTotal = document.querySelector("#bill-total");
const ticketNote = document.querySelector("#ticket-note");
const money = new Intl.NumberFormat("vi-VN", { maximumFractionDigits: 0 });
const formatMoney = value => money.format(value) + " ₫";
function setCheckoutEnabled(enabled) {
    checkout.disabled = !enabled;
}
comboForm.addEventListener("submit", event => {
    if (checkout.disabled || panel.disabled) event.preventDefault();
});

function renderBill(state) {
    const rows = state.bill ?? [];
    const items = rows.map(line => {
        const li = document.createElement("li");
        const info = document.createElement("span");
        const seats = document.createElement("strong");
        const name = document.createElement("small");
        const price = document.createElement("strong");
        seats.textContent = line.seats;
        name.textContent = line.name;
        price.textContent = formatMoney(line.price);
        info.append(seats);
        const choices = line.choices ?? [];
        if (choices.length > 1) {
            // Loại vé cho ghế này (cặp ghế đôi): Adult / U22 / Children hoặc Couple / Couple U22
            const select = document.createElement("select");
            select.className = "ticket-type";
            select.dataset.seat = line.seatId;
            select.setAttribute("aria-label", "Loại vé cho ghế " + line.seats);
            for (const choice of choices) {
                const option = document.createElement("option");
                option.value = choice.code;
                option.textContent = choice.name + " · " + formatMoney(choice.price);
                option.selected = choice.code === line.code;
                select.append(option);
            }
            info.append(select);
        } else {
            info.append(name);
        }
        li.append(info, price);
        return li;
    });
    // Khách đang mở danh sách loại vé: không vẽ lại dòng vé để khỏi đóng danh sách giữa chừng
    const choosing = document.activeElement?.matches?.("select.ticket-type") && billLines.contains(document.activeElement);
    if (!choosing) billLines.replaceChildren(...items);
    billEmpty.hidden = rows.length > 0 || !!state.billError;
    billError.hidden = !state.billError;
    billError.textContent = state.billError ?? "";
    billTotal.textContent = state.billError ? "—" : formatMoney(state.ticketTotal ?? 0);
    ticketNote.hidden = !state.ticketNote;
    ticketNote.textContent = state.ticketNote ?? "";
    comboForm.dataset.ticketTotal = state.ticketTotal ?? 0;
    comboForm.dataset.ticketInvalid = state.billError ? "yes" : "no";
    comboForm.dispatchEvent(new Event("ticket-total-changed"));
    setCheckoutEnabled(!!state.canCheckout);
}
const buttons = new Map(Array.from(panel.querySelectorAll(".seat"), button => [Number(button.value), button]));
let generation = 0;
let refreshing = false;
const reconnecting = "Chưa cập nhật được sơ đồ. Đang thử kết nối lại.";

async function update(button, ticketType) {
    const version = generation;
    const options = { headers: { Accept: "application/json" }, cache: "no-store", signal: AbortSignal.timeout(15000) };
    let url = form.dataset.state;
    if (button) {
        options.method = "POST";
        options.body = new FormData(form);
        options.body.set("seatIds", button.value);
        url = button.formAction;
    } else if (ticketType) {
        options.method = "POST";
        options.body = new FormData(form);
        options.body.delete("seatIds");
        options.body.set("seatId", ticketType.seatId);
        options.body.set("code", ticketType.code);
        url = form.dataset.ticketType;
    }
    const response = await fetch(url, options);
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
        if (!control) continue;
        control.dataset.status = seat.status;
        control.disabled = !state.canHold || (!mine && seat.status !== "Available");
        control.setAttribute("aria-pressed", String(mine));
        control.setAttribute("aria-label", seat.label);
        control.title = seat.label;
        control.formAction = mine ? form.dataset.release : form.dataset.hold;
    }
    expiry.hidden = !state.expires;
    expiry.querySelector("strong").textContent = state.expires ?? "";
    renderBill(state);
    document.querySelector(".seat-combos").hidden = !state.canHold;
    document.querySelector("#show-started").hidden = state.canHold;
    if (state.message) message.textContent = state.message;
    else if (message.textContent === reconnecting) message.textContent = "";
}

form.addEventListener("submit", async event => {
    event.preventDefault();
    if (!event.submitter || panel.disabled) return;
    generation++;
    panel.disabled = true;
    setCheckoutEnabled(false);
    message.textContent = "Đang cập nhật ghế…";
    try {
        await update(event.submitter);
    } catch {
        message.textContent = "Chưa xác nhận được thao tác. Vui lòng kiểm tra trạng thái ghế khi sơ đồ cập nhật.";
    } finally {
        panel.disabled = false;
    }
});

// Đổi loại vé ở hóa đơn: lưu ngay trên Backend (giá tính lại theo bảng giá suất)
billLines.addEventListener("change", async event => {
    const select = event.target.closest("select.ticket-type");
    if (!select || panel.disabled) return;
    generation++;
    panel.disabled = true;
    select.disabled = true;
    setCheckoutEnabled(false);
    message.textContent = "Đang đổi loại vé…";
    try {
        await update(null, { seatId: select.dataset.seat, code: select.value });
    } catch {
        message.textContent = "Chưa đổi được loại vé. Vui lòng thử lại.";
    } finally {
        panel.disabled = false;
        select.disabled = false;
    }
});

async function refresh() {
    if (document.hidden || refreshing || panel.disabled) return;
    const version = generation;
    refreshing = true;
    try {
        await update();
    } catch {
        if (version === generation) {
            message.textContent = reconnecting;
            setCheckoutEnabled(false);
        }
    } finally {
        refreshing = false;
    }
}

setInterval(refresh, 3000);
document.addEventListener("visibilitychange", refresh);
