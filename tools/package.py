"""Build one mod of this repository into the release ZIP that LocalExile Archives discovery expects.

    python -I tools/package.py atlasascendancy --localexile ../LocalExile --client-sdk path/to/LocalExile.Client.Sdk.dll

Writes <out>/<id>-<version>.zip and <id>-<version>.zip.sha256 (default out: out/package/ in this repository).
The ZIP holds, at its top level: mod.json, the built server assembly and the files the server build copies beside it
(definitions.json, settings.json, icon.png, Leagues/, sql/), README.md, and for a mod with a client half the
nativeClient assembly plus every payload file: those mod.json declares and those in the mod's own Mods/<id>/ folders,
which LECE installs without a declaration. Rules: catalogue/AUTHORS.md in https://github.com/LocalExile/Archives.

--localexile is the LocalExile checkout the server half compiles against. Its referenced projects (GameServer.*, the
Game module and modules such as Atlas) are built inside that checkout, so do not point it at a checkout whose Gateway
is running: use another checkout or an exported copy (git archive). --archives runs the Archives checker on the result;
the Python running this script then needs jsonschema (Archives catalogue/requirements.txt).
"""
import argparse
import hashlib
import json
import os
import re
import shutil
import subprocess
import sys
import time
import zipfile
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
MAX_BYTES = 64 << 20  # zipped and unpacked
MAX_ENTRIES = 2000
MAX_PATH = 240
MAX_DEPTH = 32
RESERVED = re.compile(r"^(?:con|prn|aux|nul|com[1-9]|lpt[1-9])(?:\.|$)", re.I)
BAD_CHARS = set('<>:"|?*\\\x7f')
CLIENT_FILES = ("replaces", "overlays", "datPatches", "textPatches", "animationPatches")  # relative to payloadDir


def fail(message):
    sys.exit(f"package: {message}")


def read_json(path):
    try:
        return json.loads(path.read_text("utf-8-sig"))
    except (OSError, ValueError) as error:
        fail(f"cannot read {path}: {error}")


def find_mod(mod_id):
    """The mod's folder and mod.json, after checking that mods.json agrees with it."""
    index = read_json(ROOT / "mods.json")
    rows = [row for row in index.get("mods", []) if isinstance(row, dict) and row.get("id") == mod_id]
    if index.get("version") != 1 or len(rows) != 1:
        fail(f'mods.json must be {{"version": 1, "mods": [...]}} and list {mod_id} exactly once')
    folder = ROOT / "mods" / mod_id
    if rows[0].get("path") != f"mods/{mod_id}" or not (folder / "mod.json").is_file():
        fail(f"mods.json must give the path mods/{mod_id}, a folder holding mod.json")
    manifest = read_json(folder / "mod.json")
    for field in ("id", "version", "compatibleClientVersions"):
        if rows[0].get(field) != manifest.get(field):
            fail(f"mods.json and mods/{mod_id}/mod.json disagree on {field}")
    return folder, manifest


def run(command, cwd=None):
    command = [str(part) for part in command]
    print("+ " + " ".join(command), flush=True)
    return subprocess.run(command, cwd=cwd).returncode


def only_project(folder):
    projects = sorted(folder.glob("*.csproj"))
    if len(projects) != 1:
        fail(f"expected one .csproj in {folder}, found {len(projects)}")
    return projects[0]


def build(folder, manifest, args, work):
    """Build the server half (and the client half, when mod.json declares one) into folders under work/."""
    server_out, client_out = work / "server", work / "client"
    localexile = Path(args.localexile).resolve()
    if not (localexile / "src" / "GameServer.Modding" / "GameServer.Modding.csproj").is_file():
        fail(f"{localexile} is not a LocalExile checkout")
    if run(["dotnet", "build", only_project(folder / "Server"), "-c", "Release", "-nologo",
            f"-p:LocalExileRoot={localexile}", f"-p:ModReleaseOutput={server_out}", "-p:Precompile=false"]):
        fail("the server build failed")
    client = manifest.get("nativeClient")
    if isinstance(client, dict) and client.get("assembly"):
        if args.client_sdk:
            sdk = [f"-p:_LocalHostSdkPath={Path(args.client_sdk).resolve()}"]
        elif args.client_sdk_feed:
            sdk = [f"-p:ClientSdkFeed={Path(args.client_sdk_feed).resolve()}"]
        elif args.native_mods:
            sdk = [f"-p:NativeModsRoot={Path(args.native_mods).resolve()}"]
        elif (localexile / "Client" / "nativemods-host" / "LocalExile.Client.Sdk.dll").is_file():
            sdk = [f"-p:LocalExileRoot={localexile}"]
        else:
            fail("the mod has a client half: pass --client-sdk, --client-sdk-feed or --native-mods")
        if run(["dotnet", "build", only_project(folder / "Client"), "-c", "Release", "-nologo",
                f"-p:ModClientOutput={client_out}", *sdk]):
            fail("the client build failed")
        if not (client_out / client["assembly"]).is_file():
            fail(f"the client build made no {client['assembly']} (LocalExile.Client.Sdk not found?)")
    return server_out, client_out


def collect(folder, manifest, mod_id, server_out, client_out):
    """ZIP entry name -> file to store."""
    assembly = manifest.get("assembly") or f"{mod_id}.dll"
    entries, left_out = {}, []
    for path in sorted(server_out.rglob("*")):
        if not path.is_file():
            continue
        name = path.relative_to(server_out).as_posix()
        low = name.lower()
        # Debug symbols and the assemblies the Gateway already has (GameServer.*, modules) stay out.
        if low.endswith(".pdb") or (low.endswith(".dll") and name != assembly):
            left_out.append(name)
            continue
        entries[name] = path
    if assembly not in entries:
        fail(f"the server build made no {assembly}")
    # mod.json and settings.json exactly as in the repository (the checker compares them), and the README.
    for name in ("mod.json", "settings.json", "README.md"):
        if (folder / name).is_file():
            entries[name] = folder / name
        elif name in entries:
            fail(f"the build output has {name}, but mods/{mod_id}/ has none")
    # The repository's license and notice go with every package (Apache License 2.0, section 4 (a) and (d)).
    root = folder.parent.parent
    for name in ("LICENSE", "NOTICE"):
        if not (root / name).is_file():
            fail(f"the repository has no {name}")
        entries[name] = root / name
    client = manifest.get("nativeClient")
    if isinstance(client, dict):
        if client.get("assembly"):
            entries[client["assembly"]] = client_out / client["assembly"]
        payload = client.get("payloadDir", "client")
        for field in CLIENT_FILES:
            for rel in client.get(field, []):
                source = folder / payload / rel
                if not source.is_file():
                    fail(f"nativeClient {field} names {rel}, which is not in mods/{mod_id}/{payload}/")
                entries[f"{payload}/{rel}"] = source
        if client.get("bundleFile"):
            entries[client["bundleFile"]] = folder / client["bundleFile"]
        if (folder / payload).is_dir():
            for path in sorted((folder / payload).rglob("*")):
                name = f"{payload}/{path.relative_to(folder / payload).as_posix()}"
                if not path.is_file() or name in entries:
                    continue
                # LECE refuses a payload file that is neither declared nor under Mods/<id>/ (PAY003).
                if f"/mods/{mod_id}/".lower() not in name.lower():
                    fail(f"{name} is neither declared in nativeClient nor under a Mods/{mod_id}/ folder")
                entries[name] = path
    for name in left_out:
        print(f"  left out: {name}")
    return entries


def check_names(entries):
    total = 0
    if not 0 < len(entries) <= MAX_ENTRIES:
        fail(f"the ZIP must hold 1 to {MAX_ENTRIES} entries")
    for name, path in entries.items():
        parts = name.split("/")
        if (len(name) > MAX_PATH or len(parts) - 1 > MAX_DEPTH or name.startswith("/")
                or any(not part or part in (".", "..") or part[-1] in ". " or RESERVED.match(part)
                       or any(ch in BAD_CHARS or ord(ch) < 32 for ch in part) for part in parts)):
            fail(f"unsafe ZIP entry name: {name!r}")
        total += path.stat().st_size
    if total > MAX_BYTES:
        fail("the ZIP would unpack to more than 64 MiB")


def stamp(folder):
    """The time of the last commit touching the mod, so a rebuild of the same commit gives the same entry dates."""
    try:
        seconds = int(subprocess.run(["git", "-C", str(ROOT), "log", "-1", "--format=%ct", "--", str(folder)],
                                     capture_output=True, text=True, check=True).stdout.strip())
    except (OSError, ValueError, subprocess.CalledProcessError):
        return (1980, 1, 1, 0, 0, 0)
    return time.gmtime(max(seconds, 315532800))[:6]


def write_zip(entries, target, date_time):
    temp = target.with_name(target.name + ".tmp")
    # mod.json first, then by name; forward slashes, regular-file mode, no folder entries, no ZIP64.
    with zipfile.ZipFile(temp, "w", zipfile.ZIP_DEFLATED, compresslevel=9) as archive:
        for name in sorted(entries, key=lambda n: (n != "mod.json", n.lower(), n)):
            info = zipfile.ZipInfo(name, date_time=date_time)
            info.compress_type = zipfile.ZIP_DEFLATED
            info.create_system = 3
            info.external_attr = 0o100644 << 16
            archive.writestr(info, entries[name].read_bytes())
    if not 0 < temp.stat().st_size <= MAX_BYTES:
        temp.unlink()
        fail("the ZIP must be between 1 byte and 64 MiB")
    os.replace(temp, target)


def main():
    parser = argparse.ArgumentParser(description=__doc__.split("\n\n")[0])
    parser.add_argument("id", help="the mod's id, as in mods.json")
    parser.add_argument("--localexile", required=True, help="LocalExile checkout to compile the server half against")
    parser.add_argument("--client-sdk", help="LocalExile.Client.Sdk.dll to compile the client half against")
    parser.add_argument("--client-sdk-feed", help="folder holding the LocalExile.Client.Sdk .nupkg")
    parser.add_argument("--native-mods", help="LocalExile-ClientExtender checkout (builds its SDK project there)")
    parser.add_argument("--out", type=Path, default=ROOT / "out" / "package", help="folder for the ZIP")
    parser.add_argument("--archives", type=Path, help="LocalExile/Archives checkout: run its checker on the ZIP")
    args = parser.parse_args()

    folder, manifest = find_mod(args.id)
    version = manifest["version"]
    out = args.out.resolve()
    work = out / f".work-{args.id}"
    shutil.rmtree(work, ignore_errors=True)
    work.mkdir(parents=True)
    try:
        server_out, client_out = build(folder, manifest, args, work)
        entries = collect(folder, manifest, args.id, server_out, client_out)
        check_names(entries)
        target = out / f"{args.id}-{version}.zip"
        write_zip(entries, target, stamp(folder))
    finally:
        shutil.rmtree(work, ignore_errors=True)

    digest = hashlib.sha256(target.read_bytes()).hexdigest()
    (out / f"{target.name}.sha256").write_text(f"{digest}  {target.name}\n", encoding="ascii", newline="\n")
    with zipfile.ZipFile(target) as archive:
        for info in archive.infolist():
            print(f"  {info.file_size:>9}  {info.filename}")
    print(f"{target} ({target.stat().st_size} bytes)\nSHA-256 {digest}")

    if args.archives:
        checker = args.archives.resolve() / "catalogue" / "discover.py"
        # -E -s, not -I: -I implies -P, which keeps discover.py from importing its sibling modules. Run from the
        # output folder, not from the Archives folder.
        if run([sys.executable, "-E", "-s", checker, "check", "--local", folder, "--zip", target], cwd=out):
            fail("the Archives check failed")


if __name__ == "__main__":
    main()
