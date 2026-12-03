(() => {
    const form = document.querySelector("#combo-picker, #combo-cart");
    const receipt = document.querySelector("[data-combo-paid]");
    if (!form && !receipt) return;
    const key = "cinemahub.combos." + (form?.dataset.cinema ?? receipt.dataset.comboPaid);
    try {
        if (receipt) {
            sessionStorage.removeItem(key);
            return;
        }
        const inputs = [...form.querySelectorAll("input[data-product]")];
        const saved = JSON.parse(sessionStorage.getItem(key) || "{}");
        if (form.dataset.prefill !== "no") {
            for (const input of inputs) {
                const quantity = saved?.[input.dataset.product];
                if (Number.isInteger(quantity)) input.value = Math.max(0, Math.min(quantity, Number(input.max)));
            }
        }
        for (const label of form.querySelectorAll("[data-combo-control]")) label.hidden = false;
        form.addEventListener("submit", () => {
            const quantities = Object.fromEntries(inputs.map(input => [input.dataset.product, input.valueAsNumber]));
            try { sessionStorage.setItem(key, JSON.stringify(quantities)); } catch { /* Khách vẫn chọn được combo ở giỏ. */ }
        });
    } catch { /* Bộ nhớ trình duyệt không khả dụng, dùng form thanh toán của máy chủ. */ }
})();
