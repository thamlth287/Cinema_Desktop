function prepareCombos() {
    const form = document.querySelector("#combo-picker, #combo-cart");
    const receipt = document.querySelector("[data-combo-paid]");
    if (!form && !receipt) return;
    const key = "cinemahub.combos." + (form?.dataset.cinema ?? receipt.dataset.comboPaid);
    if (receipt) {
        try { sessionStorage.removeItem(key); } catch { /* Storage is optional. */ }
        return;
    }
    const inputs = [...form.querySelectorAll("input[data-product]")];
    const quantityOf = input => {
        const value = input.valueAsNumber;
        return Number.isFinite(value) ? Math.max(0, Math.min(Math.trunc(value), Number(input.max))) : 0;
    };
    try {
        const saved = JSON.parse(sessionStorage.getItem(key) || "{}");
        if (form.dataset.prefill !== "no") {
            for (const input of inputs) {
                const quantity = saved?.[input.dataset.product];
                if (Number.isInteger(quantity)) input.value = Math.max(0, Math.min(quantity, Number(input.max)));
            }
        }
    } catch { /* The form remains usable without storage. */ }
    for (const label of form.querySelectorAll("[data-combo-control]")) label.hidden = false;
    const money = new Intl.NumberFormat("vi-VN", { maximumFractionDigits: 0 });
    const subtotal = document.querySelector("#combo-subtotal");
    const estimate = document.querySelector("#cart-estimate");
    const bill = document.querySelector("#bill-combos");
    function render() {
        let comboTotal = 0;
        const lines = [];
        for (const input of inputs) {
            const qty = quantityOf(input);
            const stepper = input.closest(".combo-stepper");
            if (stepper) {
                stepper.querySelector('[data-step="-1"]').disabled = qty <= 0;
                stepper.querySelector('[data-step="1"]').disabled = qty >= Number(input.max);
            }
            const lineTotal = qty * Number(input.dataset.price || 0);
            comboTotal += lineTotal;
            if (bill && qty > 0) {
                const li = document.createElement("li");
                const name = document.createElement("span");
                const price = document.createElement("strong");
                const label = input.labels?.[0]?.textContent.trim() || "Combo";
                name.textContent = label + " × " + qty;
                price.textContent = money.format(lineTotal) + " ₫";
                li.append(name, price);
                lines.push(li);
            }
        }
        if (bill) bill.replaceChildren(...lines);
        if (subtotal) subtotal.textContent = money.format(comboTotal) + " ₫";
        if (estimate) estimate.textContent = form.dataset.ticketInvalid === "yes" ? "—" :
            money.format(Number(form.dataset.ticketTotal || 0) + comboTotal) + " ₫";
    }
    for (const input of inputs) {
        const stepper = input.closest(".combo-stepper");
        if (stepper) {
            for (const button of stepper.querySelectorAll("[data-step]")) {
                button.addEventListener("click", () => {
                    input.value = Math.max(0, Math.min(quantityOf(input) + Number(button.dataset.step), Number(input.max)));
                    render();
                });
            }
        }
        input.addEventListener("input", render);
        input.addEventListener("change", () => { input.value = quantityOf(input); render(); });
    }
    form.addEventListener("ticket-total-changed", render);
    render();
    form.addEventListener("submit", () => {
        const quantities = Object.fromEntries(inputs.map(input => [input.dataset.product, input.valueAsNumber]));
        try { sessionStorage.setItem(key, JSON.stringify(quantities)); } catch { /* The server still receives the form. */ }
    });
}
prepareCombos();

for (const button of document.querySelectorAll("[data-wallet]")) {
    button.addEventListener("click", () => {
        const input = document.getElementById("benefit");
        input.value = button.dataset.wallet;
        input.dispatchEvent(new Event("input", { bubbles: true }));
        if (input.value) input.form.requestSubmit();
        else input.focus();
    });
}
