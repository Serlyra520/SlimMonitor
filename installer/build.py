"""使用 .NET 8 SDK 和 NSIS 3 构建 Windows x64 安装包。"""
import argparse
import json
import os
from pathlib import Path
import shutil
import subprocess
import tempfile
import zipfile
import xml.etree.ElementTree as ET

ROOT = Path(__file__).resolve().parents[1]
PROJECT = ROOT / "SlimMonitor.csproj"


def publish(destination, offline):
    subprocess.run(["dotnet", "publish", str(PROJECT), "-c", "Release", "-r", "win-x64",
                    "--self-contained", str(offline).lower(), "-p:SlimMonitorInstalled=true",
                    "-o", str(destination)], check=True)
    config = json.loads((destination / "SlimMonitor.runtimeconfig.json").read_text(encoding="utf-8"))["runtimeOptions"]
    frameworks = config["includedFrameworks" if offline else "frameworks"]
    if not config["configProperties"].get("SlimMonitor.Installed"):
        raise SystemExit("安装版数据目录开关未启用。")
    if not any(f["name"] == "Microsoft.WindowsDesktop.App" and f["version"].startswith("8.0.") for f in frameworks):
        raise SystemExit("请同步更新安装程序的桌面运行时检测规则。")
    if not offline:
        # TraceEvent 的 PDB 符号解析器不参与实时 TCP/UDP 计数。
        (destination / "amd64" / "msdia140.dll").unlink(missing_ok=True)
        return

    packages = Path(os.environ.get("NUGET_PACKAGES", Path.home() / ".nuget" / "packages"))
    for framework in frameworks:
        name = framework["name"]
        package = packages / (name.lower() + ".runtime.win-x64") / framework["version"]
        for notice in ("LICENSE", "LICENSE.TXT", "THIRD-PARTY-NOTICES.TXT"):
            if (package / notice).is_file():
                target = destination / "resources" / "licenses" / (name + "-" + notice.removesuffix(".TXT") + ".txt")
                shutil.copyfile(package / notice, target)


def removal_macro(f, name, paths):
    print(f"!macro {name}", file=f)
    for path in sorted(paths):
        relative = str(path).replace("/", "\\").replace("$", "$$")
        print(f'Delete "$INSTDIR\\{relative}"', file=f)
    directories = {parent for path in paths for parent in path.parents if parent != Path(".")}
    for path in sorted(directories, key=lambda p: (-len(p.parts), p)):
        relative = str(path).replace("/", "\\").replace("$", "$$")
        print(f'RMDir "$INSTDIR\\{relative}"', file=f)
    print("!macroend", file=f)


def prepare(stage, offline):
    payload = stage / "app"
    publish(payload, offline)
    files = {p.relative_to(payload) for p in payload.rglob("*") if p.is_file()}
    size_kb = sum(((payload / p).stat().st_size + 1023) // 1024 for p in files)
    shutil.copyfile(ROOT / "resources/assets/app.ico", stage / "app.ico")
    shutil.copyfile(ROOT / "installer/setup.nsi", stage / "setup.nsi")
    version = ET.parse(PROJECT).findtext("PropertyGroup/Version")
    with (stage / "package.nsh").open("w", encoding="utf-8-sig") as f:
        print(f'!define VERSION "{version}"', file=f)
        print(f'!define SIZE_KB {size_kb}', file=f)
        print(f'!define FILE_VERSION "{ET.parse(PROJECT).findtext("PropertyGroup/FileVersion")}"', file=f)
        removal_macro(f, "RemoveFiles", files)
        if not offline:
            print("!define LIGHT", file=f)
            # 仅取文件名差集，避免切换版本时误删个人文件。离线文件不打入轻量包。
            reference = stage / "offline"
            publish(reference, True)
            full = {p.relative_to(reference) for p in reference.rglob("*") if p.is_file()}
            removal_macro(f, "RemoveOfflineFiles", full - files)
        # 旧版只清理安装清单中已知的程序文件，保留用户放入目录的其他文件。
        legacy = {Path(str(p).replace("SlimMonitor", "LiteMonitor")) for p in (files if offline else full) if p.name != "LICENSE.txt"}
        removal_macro(f, "RemoveLegacyFiles", legacy)
        # 旧离线包的语言资源与简中共用 DLL 文件名。只删除这些已知文件，保留其他内容。
        runtime = payload if offline else reference
        locales = "cs de es fr it ja ko pl pt-BR ru tr zh-Hant".split()
        obsolete = {Path(locale) / dll.name for dll in (runtime / "zh-Hans").glob("*.resources.dll")
                    for locale in locales}
        removal_macro(f, "RemoveOldLocales", obsolete)


def portable():
    output = ROOT / "bin" / "SlimMonitor-win-x64.zip"
    output.parent.mkdir(exist_ok=True)
    with tempfile.TemporaryDirectory(dir=output.parent) as folder:
        stage = Path(folder)
        payload = stage / "app"
        subprocess.run(["dotnet", "publish", str(PROJECT), "-c", "Release", "-r", "win-x64",
                        "--self-contained", "false", "-o", str(payload)], check=True)
        archive = stage / output.name
        with zipfile.ZipFile(archive, "w", zipfile.ZIP_DEFLATED, compresslevel=9) as z:
            for file in sorted(payload.rglob("*")):
                if file.is_file():
                    z.write(file, "SlimMonitor/" + file.relative_to(payload).as_posix())
            for file in ["README.md", "README.en.md", "LICENSE", "docs/metrics.md", "docs/install.md",
                         "docs/build.md", "resources/assets/app.svg"]:
                z.write(ROOT / file, "SlimMonitor/" + file)
            for image in sorted((ROOT / "resources/screenshots").iterdir()):
                if image.suffix in (".png", ".svg"):
                    z.write(image, "SlimMonitor/resources/screenshots/" + image.name)
        archive.replace(output)
    print(output)


def build(offline=False):
    compiler = os.getenv("MAKENSIS") or shutil.which("makensis") or shutil.which("makensis.exe")
    if not compiler:
        raise SystemExit("请将 NSIS 3 的 makensis 加入 PATH，或用 MAKENSIS 指定编译器路径。")
    output = ROOT / "bin" / ("SlimMonitor-Setup-Offline-x64.exe" if offline else "SlimMonitor-Setup-x64.exe")
    output.parent.mkdir(exist_ok=True)
    with tempfile.TemporaryDirectory(dir=output.parent) as folder:
        stage = Path(folder)
        prepare(stage, offline)
        prefix = "/" if str(compiler).lower().endswith(".exe") or os.name == "nt" else "-"
        subprocess.run([compiler, prefix + "V2", prefix + "INPUTCHARSET", "UTF8", "setup.nsi"], cwd=stage, check=True)
        (stage / output.name).replace(output)
    print(output)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    mode = parser.add_mutually_exclusive_group()
    mode.add_argument("--portable", action="store_true", help="生成便携版 ZIP")
    mode.add_argument("--offline", action="store_true", help="内置运行时，生成完整离线版")
    args = parser.parse_args()
    if args.portable:
        portable()
    else:
        build(args.offline)
