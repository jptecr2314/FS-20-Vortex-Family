"""Package the output of build.ps1 for NOMM; optionally include the committed sources."""
import datetime
import argparse
import hashlib
import json
from pathlib import Path
import subprocess
from zipfile import ZIP_DEFLATED, ZipFile, ZipInfo


PROJECT = Path(__file__).resolve().parents[1]
ROOT_FILES = ("Install.ps1", "README.md", "RELEASE_NOTES.md", "LICENSE", "THIRD_PARTY_NOTICES.md")
PLUGIN_DOCS = ("README.md", "THIRD_PARTY_NOTICES.md", "AI_ASSISTANCE.md", "CHANGELOG.md",
               "RELEASE_NOTES.md", "QA.md", "meta.json", "LICENSE")


def sha(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


def plugin_files():
    spec = json.loads((PROJECT / "build-spec.json").read_text())
    meta = json.loads((PROJECT / "meta.json").read_text())
    if meta["artifact"]["version"] != spec["version"] or meta["id"] != "fs20vortexfamily":
        raise ValueError("Build and NOMM metadata disagree")
    folder = Path("BepInEx/plugins") / spec["folder"]
    build = PROJECT / "build" / folder
    files = [(name, PROJECT / name) for name in ROOT_FILES]
    for name in PLUGIN_DOCS:
        if (build / name).read_bytes() != (PROJECT / name).read_bytes():
            raise ValueError(f"Outdated build document {name}. Run build.ps1 again.")
        files.append(((folder / name).as_posix(), build / name))
    files.append(((folder / spec["dll"]).as_posix(), build / spec["dll"]))
    catalog_path = build / "BuiltinPaints/catalog.json"
    catalog = json.loads(catalog_path.read_text(encoding="utf-8-sig"))
    bundles = [(catalog["basisFile"], catalog["basisSha256"])]
    bundles.extend((row["bundleFile"], row["bundleSha256"]) for row in catalog["paints"])
    files.append(((folder / "BuiltinPaints/catalog.json").as_posix(), catalog_path))
    for name, checksum in bundles:
        if Path(name).name != name or not name.endswith(".bundle"):
            raise ValueError(f"Invalid catalog entry {name}")
        asset = catalog_path.parent / name
        if sha(asset) != checksum.lower():
            raise ValueError(f"Paint hash mismatch {name}")
        files.append(((folder / "BuiltinPaints" / name).as_posix(), asset))
    if len(files) != len({name for name, _ in files}):
        raise ValueError("Repeated package entry")
    return meta["artifact"], sorted(files)


def archive(output, sources):
    artifact, files = plugin_files()
    output.mkdir(parents=True, exist_ok=True)
    target = output / artifact["fileName"]
    temp = target.with_suffix(".partial")
    with ZipFile(temp, "w", ZIP_DEFLATED, compresslevel=6) as z:
        for name, path in files:
            data = path.read_bytes()
            if path.suffix.lower() in (".md", ".json", ".ps1") or path.name == "LICENSE":
                data = data.replace(b"\r\n", b"\n")
            entry = ZipInfo(name, (1980, 1, 1, 0, 0, 0))
            if path.suffix.lower() == ".dll":
                # BepInEx caches plugin metadata by file modification time.
                digest = int.from_bytes(hashlib.sha256(data).digest()[:4], "big")
                stamp = datetime.datetime(2000, 1, 1) + datetime.timedelta(seconds=2 * (digest % (30 * 365 * 43200)))
                entry.date_time = stamp.timetuple()[:6]
            entry.compress_type = ZIP_DEFLATED
            entry.create_system = 3
            entry.external_attr = 0o100644 << 16
            z.writestr(entry, data)
    with ZipFile(temp) as z:
        if z.testzip() is not None:
            raise ValueError("Invalid package CRC")
    temp.replace(target)
    print(f"{sha(target)}  {target}")
    if sources:
        git = ["git", "-C", str(PROJECT)]
        if subprocess.check_output([*git, "status", "--porcelain"]):
            raise ValueError("Commit the source snapshot before producing its archive")
        target = output / f"FS-20-Vortex-Family-{artifact['version']}-source.zip"
        subprocess.run([*git, "archive", "--format=zip", "-o", str(target), "HEAD"], check=True)
        print(f"{sha(target)}  {target}")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("output", type=Path)
    parser.add_argument("--sources", action="store_true", help="Also archive the clean Git revision")
    args = parser.parse_args()
    archive(args.output.resolve(), args.sources)
