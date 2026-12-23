"""Exercise the rendered Razor pages against an isolated Windows LocalDB."""
import os
from pathlib import Path
import subprocess
import time
from urllib.request import urlopen
from urllib.error import URLError

from playwright.sync_api import sync_playwright, expect

BASE = "http://127.0.0.1:5298"


def verify(page):
    errors = []
    page.emulate_media(reduced_motion="reduce")
    page.on("pageerror", lambda error: errors.append(str(error)))
    page.on("response", lambda res: print(res.status, res.url) if res.request.resource_type in ("document", "fetch") else None)
    page.route("**/*", lambda route: route.continue_() if route.request.url.startswith(BASE + "/") else route.abort())
    page.goto(BASE + "/khach", wait_until="domcontentloaded")
    page.evaluate("window.portalLoaded = true")
    nav = page.locator(".customer-nav")
    for width in [1366, 768, 390, 320]:
        page.set_viewport_size({"width": width, "height": 820})
        expect(nav.locator("a")).to_have_count(4)
        assert nav.evaluate("n => n.scrollWidth <= n.clientWidth + 1"), width
        print("Navigation width OK", width)

    login = page.locator("header .actions a")
    assert "login=true" in login.get_attribute("href")
    login.click()
    page.locator('.account-switch [aria-controls="dang-ky"]').click()
    expect(page.locator("#dang-nhap")).to_be_hidden()
    expect(page.locator("#dang-ky")).to_be_visible()
    page.set_viewport_size({"width": 1366, "height": 850})
    nav.get_by_text("Bắp & nước").click()
    # HN01 has stock in the demo dataset. Exercise the cinema filter first.
    page.locator("#cinema").select_option(label="Bỏng Ngô Hà Đông")
    page.locator(".date-filter button").click()
    page.wait_for_function("location.search.includes('cinemaId=')")
    quantity = page.locator("#combo-picker [data-product]").first
    quantity.fill("1")
    page.locator("#combo-picker button").click()
    expect(page.locator("main h1")).to_have_text("Lịch chiếu")
    page.go_back()
    expect(quantity).to_have_value("1")
    nav.get_by_text("Vé của tôi").click()
    expect(nav.locator('[aria-current="page"]')).to_have_text("Vé của tôi")
    nav.get_by_text("Phim").click()
    expect(page.locator("#phim")).to_be_visible()
    assert page.evaluate("window.portalLoaded"), "The document was replaced"
    nav.get_by_text("Lịch chiếu").click()
    page.locator("#date").wait_for()
    page.locator("#date").evaluate("""input => {
        input.stepUp();
        input.dispatchEvent(new Event('change', { bubbles: true }));
    }""")
    page.locator(".date-filter button").click()
    page.wait_for_function("location.search.includes('date=')")
    page.locator('.times button[name="showtimeId"], .times a[href*="/khach/ghe/"]').first.click()
    seats = page.locator('#seat-map button[data-status="Available"]')
    seats.first.click()
    held = page.locator('#seat-map button[data-status="HeldByMe"]')
    expect(held.first).to_be_visible()
    expect(held.first).to_have_css("background-color", "rgb(21, 90, 202)")
    assert held.first.evaluate("n => getComputedStyle(n).backgroundColor") != seats.first.evaluate(
        "n => getComputedStyle(n).backgroundColor")
    held.first.click()
    expect(held).to_have_count(0)
    assert not errors, errors
    print("Inline browsing, account forms, combo persistence and seat selection OK")


def main():
    env = dict(os.environ, ASPNETCORE_ENVIRONMENT="Development", ASPNETCORE_URLS=BASE,
               SeedDemoData="true", ConnectionStrings__Default=(
                   r"Server=(localdb)\MSSQLLocalDB;Database=CinemaHub_PortalSmoke;"
                   "Trusted_Connection=True;TrustServerCertificate=True"))
    api = subprocess.Popen(["dotnet", "bin/Release/net10.0/CinemaPOS.Api.dll"],
                           cwd=Path(__file__).resolve().parents[1] / "CinemaPOS.Api", env=env)
    try:
        for _ in range(90):
            if api.poll() is not None:
                raise RuntimeError("API exited before the portal was ready")
            try:
                with urlopen(BASE + "/customer/portal.css", timeout=2):
                    break
            except URLError:
                time.sleep(1)
        else:
            raise TimeoutError("API did not start")
        with sync_playwright() as playwright:
            browser = playwright.chromium.launch(channel="msedge")
            try:
                verify(browser.new_page())
            finally:
                browser.close()
    finally:
        if api.poll() is None:
            api.terminate()
            api.wait(timeout=15)


if __name__ == "__main__":
    main()
