"""Run from the repository root. Requires Python 3.10+."""
import json
from pathlib import Path
import re
import subprocess
import sys
import tempfile
import xml.etree.ElementTree as ET


def require(ok, message):
    if not ok:
        raise SystemExit(message)


def contrast(source):
    # Test label tokens on the reading panel over the brightest galaxy base.
    key = "{http://schemas.microsoft.com/winfx/2006/xaml}Key"
    tokens = {node.get(key): node for node in ET.fromstring(source).iter() if node.get(key)}

    def luminance(color):
        raw = bytes.fromhex(color.lstrip("#"))
        alpha = raw[0] / 255 if len(raw) == 4 else 1
        rgb = [(v * alpha + base * (1 - alpha)) / 255
               for v, base in zip(raw[-3:], (11, 27, 68))]
        linear = [v / 12.92 if v <= .04045 else ((v + .055) / 1.055) ** 2.4 for v in rgb]
        return sum(v * k for v, k in zip(linear, (.2126, .7152, .0722)))

    def check(label, fg, bg):
        a, b = sorted([luminance(fg), luminance(bg)])
        require((b + .05) / (a + .05) >= 4.5, f"Low text contrast for {label}")

    for label in ("WebText", "WebMuted", "WebHeading", "WebTitle", "WebBlue", "WebWarn"):
        check(label, tokens[label].get("Color"), tokens["Surface"].get("Color"))
    # Theme changes must preserve readable text on interactive controls,
    # selected tabs, navigation, chat bubbles and tinted reading surfaces.
    for fg, bg in (
        ("HeaderTitle", "Topbar"), ("HeaderCopy", "Topbar"),
        ("HeaderCaption", "ControlGlass"), ("HeaderTitle", "ChatQuestion"),
        ("FeatureCopy", "CardGlass"), ("LogoText", "Topbar"),
        ("WebText", "ActiveNav"), ("WebText", "Soft"),
        ("WebMuted", "Soft"), ("WebBlue", "Soft"),
        ("WebText", "Hover"), ("WebBlue", "Hover"),
        ("WarningText", "WarningBar"),
    ):
        if fg in tokens and bg in tokens:
            check(f"{fg} on {bg}", tokens[fg].get("Color"), tokens[bg].get("Color"))
    if "LoginBrush" in tokens:
        for stop in tokens["LoginBrush"]:
            check("WebPrimary", "FFFFFF", stop.get("Color"))


def lint(staged):
    files = subprocess.check_output(["git", "ls-files", "CinemaPOS.Customer"], text=True)
    for name in files.splitlines():
        path = Path(name)
        if path.suffix not in (".cs", ".xaml"):
            continue
        source = (subprocess.check_output(["git", "show", ":" + name]).decode("utf-8-sig")
                  if staged else path.read_text(encoding="utf-8-sig"))
        if path.name in ("App.xaml", "Light.xaml"):
            contrast(source)
        if path.name not in ("App.xaml", "Light.xaml", "GalaxyTokens.cs"):
            require(not re.search(r"#[a-fA-F0-9]{6,8}\b", source), f"Non-token color in {name}")
        require(not re.search(r'(?:TargetProperty="[^"]*|BeginAnimation\([^,]*)(?:Top|Left|Width|Height|BlurRadius|RadiusProperty)', source),
                f"Layout or blur animation in {name}")
        if path.suffix == ".xaml":
            for parent in ET.fromstring(source).iter():
                keys = [n.get("{http://schemas.microsoft.com/winfx/2006/xaml}Key") for n in parent]
                keys = list(filter(None, keys))
                require(len(keys) == len(set(keys)), f"Duplicate resource in {name}")


def coverage(file):
    classes = ET.parse(file).findall(".//class")
    for name in ("PricingService", "BenefitService", "SeatSpacing", "ProductService", "CheckoutService"):
        hits = {}
        for cls in classes:
            if cls.get("filename").replace("\\", "/").split("/")[-1] == name + ".cs":
                for line in cls.findall("lines/line"):
                    number = line.get("number")
                    hits[number] = hits.get(number, False) or int(line.get("hits")) > 0
        print(name, sum(hits.values()), "/", len(hits))
        require(hits and sum(hits.values()) >= .85 * len(hits), f"Coverage below 85% for {name}")


def verify():
    def run(*args):
        subprocess.run(["dotnet", *args], check=True)

    run("restore", "CinemaPOS.slnx", "-p:NuGetAuditMode=all", "-warnaserror")
    run("build", "CinemaPOS.slnx", "-c", "Release", "--no-restore", "-warnaserror")
    audit = json.loads(subprocess.check_output([
        "dotnet", "list", "CinemaPOS.slnx", "package", "--vulnerable",
        "--include-transitive", "--no-restore", "--format", "json"]))
    require(len(audit["projects"]) >= 5 and not audit.get("problems")
            and not any(p.get("frameworks") for p in audit["projects"]), "Review NuGet audit")
    with tempfile.TemporaryDirectory() as folder:
        for project in ("CinemaPOS.Tests", "CinemaPOS.Customer.Tests"):
            dest = Path(folder) / project
            collect = ["--collect:XPlat Code Coverage"] if project == "CinemaPOS.Tests" else []
            run("test", project, "-c", "Release", "--no-build", "--results-directory", str(dest),
                "--logger", "trx;LogFileName=result.trx", *collect)
            counts = ET.parse(dest / "result.trx").find(".//{*}Counters")
            require(int(counts.get("total")) > 0 and counts.get("passed") == counts.get("total"),
                    f"{project} has missing, skipped or failed tests")
            if collect:
                coverage(next(dest.rglob("coverage.cobertura.xml")))


if __name__ == "__main__":
    if sys.argv[1] == "coverage":
        coverage(sys.argv[2])
    else:
        require(sys.argv[1] in ("lint", "staged", "verify"), "Unknown check")
        lint(sys.argv[1] == "staged")
        if sys.argv[1] == "verify":
            verify()
