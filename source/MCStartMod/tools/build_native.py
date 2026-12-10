"""Build the fixed AI Mogul economy adapter with MSVC x64 and SafetyHook v0.7.0."""
from pathlib import Path
import argparse
import hashlib
import os
import subprocess
import tempfile
from zipfile import ZipFile

project = Path(__file__).resolve().parents[1]
parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument("safetyhook_zip", type=Path)
parser.add_argument("output", type=Path)
args = parser.parse_args()
source = args.safetyhook_zip.resolve()
if hashlib.sha256(source.read_bytes()).hexdigest() != "505d4c07ec1c5b94a17f3906ca86afbe1264e738d8becaa244866694c6200c2c":
    raise SystemExit("SafetyHook release digest mismatch")
env = dict(os.environ)
pf = Path(os.environ["ProgramFiles(x86)"])
locator = pf / "Microsoft Visual Studio/Installer/vswhere.exe"
vs = subprocess.check_output([str(locator), "-latest", "-products", "*", "-requires",
                               "Microsoft.VisualStudio.Component.VC.Tools.x86.x64", "-property", "installationPath"], text=True).strip()
toolsets = list((Path(vs) / "VC/Tools/MSVC").glob("*")) if vs else list(pf.glob("Microsoft Visual Studio/*/*/VC/Tools/MSVC/*"))
if not toolsets:
    raise SystemExit("Install the x64 MSVC build tools.")
vc = max(toolsets, key=lambda p: tuple(map(int,p.name.split("."))))
env["PATH"] = str(vc / "bin/Hostx64/x64") + os.pathsep + env["PATH"]
sdk = Path(os.environ.get("WindowsSdkDir", str(pf / "Windows Kits/10")))
if (sdk / "Include").is_dir():
    inc = max((p for p in (sdk / "Include").iterdir() if (p/"um/Windows.h").exists()),
              key=lambda p: tuple(map(int, p.name.split("."))))
    lib = sdk / "Lib" / inc.name
else:
    cache = Path(os.environ.get("MCSTART_WINDOWS_SDK", str(Path(os.environ["USERPROFILE"]) / "AppData/Local/Temp/MCStartMod-WindowsSDK")))
    inc = cache / "microsoft.windows.sdk.cpp/c/Include/10.0.26100.0"
    lib = cache / "microsoft.windows.sdk.cpp.x64/c"
if not (inc / "um/windows.h").is_file():
    raise SystemExit("Install the Windows SDK headers and x64 libraries or set MCSTART_WINDOWS_SDK (see README).")
env["INCLUDE"] = os.pathsep.join(map(str,[vc/"include",inc/"ucrt",inc/"shared",inc/"um",inc/"winrt"]))
env["LIB"] = os.pathsep.join(map(str,[vc/"lib/x64",lib/"um/x64",lib/"ucrt/x64"]))
dest = args.output.resolve()
dest.parent.mkdir(parents=True, exist_ok=True)
with tempfile.TemporaryDirectory() as work:
    with ZipFile(source) as archive:
        for name in ("safetyhook.cpp","safetyhook.hpp","Zydis.c","Zydis.h"):
            (Path(work) / name).write_bytes(archive.read(name))
    def run(args):
        subprocess.run(args, cwd=work, env=env, check=True)
    cl = str(vc / "bin/Hostx64/x64/cl.exe")
    run([cl,"/nologo","/O2","/MT","/c","/I.","Zydis.c"])
    run([cl,"/nologo","/O2","/MT","/std:c++latest","/EHsc","/I.","/LD",
         str(project/"src/MCStartMod.Runtime/StaffEconomy.cpp"),"safetyhook.cpp","Zydis.obj",
         "/link",f"/OUT:{dest}","/IMPLIB:MCStartMod.Economy.lib"])
