"""Build or verify the SteveBench review archive using the Python standard library."""
import argparse
from contextlib import contextmanager
import hashlib
from io import BytesIO
import json
import os
from pathlib import Path, PurePosixPath
import re
import shutil
from tempfile import NamedTemporaryFile
from zipfile import ZIP_DEFLATED, ZIP_STORED, ZipFile, ZipInfo


ROOT = Path(__file__).resolve().parent.parent
MANIFEST = "SHA256SUMS.txt"


def digest(stream):
    value = hashlib.sha256()
    for block in iter(lambda: stream.read(1024 * 1024), b""):
        value.update(block)
    return value.hexdigest()


def file_hash(path):
    with path.open("rb") as stream:
        return digest(stream)


def valid_names(names):
    seen = set()
    for name in names:
        parts = PurePosixPath(name).parts
        if (not parts or name != "/".join(parts) or name.startswith("/") or ".." in parts
                or any(c in name for c in "\\:\r\n\x00") or name.casefold() in seen):
            raise ValueError(f"Invalid or duplicate payload path {name!r}")
        seen.add(name.casefold())


def verify_entries(names, open_entry):
    valid_names(names)
    with open_entry(MANIFEST) as manifest:
        lines = manifest.read().decode("utf-8").splitlines()
    records = []
    for line in lines:
        match = re.fullmatch(r"([0-9a-f]{64})  (.+)", line)
        if not match:
            raise ValueError("Malformed payload manifest")
        records.append(match.groups())
    expected = [name for _, name in records] + [MANIFEST]
    valid_names(expected)
    if set(names) != set(expected):
        missing = sorted(set(expected) - set(names))
        extra = sorted(set(names) - set(expected))
        raise ValueError(f"Payload differs from manifest. Missing {missing}. Extra {extra}.")
    for checksum, name in records:
        with open_entry(name) as stream:
            if digest(stream) != checksum:
                raise ValueError(f"Checksum mismatch for {name}")
    print(f"Verified {len(records)} payload files.")


def verify(path):
    if path.is_dir():
        entries = {}
        for item in path.rglob("*"):
            if item.is_symlink():
                raise ValueError(f"Unexpected symbolic link {item}")
            if item.is_file():
                entries[item.relative_to(path).as_posix()] = item
        verify_entries(list(entries), lambda name: entries[name].open("rb"))
        return
    with ZipFile(path) as archive:
        verify_entries(archive.namelist(), archive.open)


def release_files(executable):
    docs = ROOT / "distribution"
    if not docs.is_dir() and (ROOT / MANIFEST).is_file():
        docs = ROOT
    evidence = docs if docs != ROOT else ROOT / "evidence"
    record = evidence / "smoke-result.json"
    calibration = evidence / "calibration-result.json"
    files = {
        "SteveBenchmark.exe": executable,
        "README.md": docs / "README.md",
        "AUDIT.md": docs / "AUDIT.md",
        "STUDIO.md": docs / "STUDIO.md",
        "evidence/smoke-result.json": record,
        "evidence/calibration-result.json": calibration,
    }
    for mask in ("src/*.cs", "src/Dashboard.xaml", "src/SteveBenchmark.csproj",
                 "src/Assets/*.ttf", "src/Assets/*-LICENSE.txt", "src/Assets/sunrise.png",
                 "src/Assets/first-light.wav", "src/Assets/stevebench.ico", "src/Assets/catalog.json",
                 "src/Assets/llama-architectures.txt", "evidence/freecad-release.json",
                 "examples/line-commissioning.json", "examples/paired-pilot-seed17.json", "tests/check_pilot.py", "tests/check_desktop.py",
                 "tests/check_studio.py", "tests/studio_reference.py", "tests/desktop/*.cs",
                 "tests/desktop/DesktopCheck.csproj", "tools/build-release.ps1",
                 "tools/score.py", "tools/audit_bundle.py", "tools/studio_results.py"):
        matched = list(ROOT.glob(mask))
        if not matched:
            raise FileNotFoundError(mask)
        files.update((p.relative_to(ROOT).as_posix(), p) for p in matched)
    for name in ("dotnet-runtime-LICENSE.txt", "dotnet-runtime-THIRD-PARTY-NOTICES.txt",
                 "dotnet-windowsdesktop-LICENSE.txt", "llama-cpp-LICENSE.txt"):
        files["notices/" + name] = docs / "notices" / name
    expected_hash = file_hash(executable)
    if json.loads(record.read_text(encoding="utf-8"))["executableSha256"] != expected_hash:
        raise ValueError("The smoke result belongs to a different executable.")
    pilot = json.loads(calibration.read_text(encoding="utf-8"))
    if pilot["studioPackSha256"] != file_hash(files["examples/paired-pilot-seed17.json"]):
        raise ValueError("The historical comparison belongs to a different frozen pilot.")
    return files


@contextmanager
def staged_output(destination):
    with NamedTemporaryFile(dir=destination.parent, delete=False) as temp:
        path = Path(temp.name)
    try:
        yield path
        os.replace(path, destination)
    finally:
        path.unlink(missing_ok=True)


def pack(executable, destination):
    files = release_files(executable)
    valid_names(files)
    destination.parent.mkdir(parents=True, exist_ok=True)
    sums = []
    with staged_output(destination) as stage:
        with ZipFile(stage, "w") as archive:
            def add(name, stream):
                entry = ZipInfo(name, date_time=(1980, 1, 1, 0, 0, 0))
                entry.create_system = 3
                entry.external_attr = 0o100644 << 16
                entry.compress_type = ZIP_STORED if name.endswith((".exe", ".png")) else ZIP_DEFLATED
                with archive.open(entry, "w") as output:
                    shutil.copyfileobj(stream, output, 1024 * 1024)

            for name, path in sorted(files.items()):
                if path.is_symlink():
                    raise ValueError(f"Unexpected symbolic link {name}")
                sums.append(f"{file_hash(path)}  {name}\n")
                with path.open("rb") as stream:
                    add(name, stream)
            add(MANIFEST, BytesIO("".join(sums).encode("utf-8")))
        verify(stage)
    outer = file_hash(destination)
    checksum_path = destination.with_suffix(destination.suffix + ".sha256")
    with staged_output(checksum_path) as stage:
        stage.write_bytes(f"{outer}  {destination.name}\n".encode("utf-8"))
    print(f"{outer}  {destination.name}  ({destination.stat().st_size:,} bytes)")


def review(archive_path, destination):
    verify(archive_path)
    with ZipFile(archive_path) as archive:
        record = json.loads(archive.read("evidence/smoke-result.json"))
        version = record["applicationVersion"]
        sections = [f"# SteveBench {version} agent review",
                    "Review whether each grade would justify handing the corresponding job to a model. "
                    "Trace each finding to a file and line, describe the smallest independent check, and state what evidence would change the conclusion.",
                    f"Verified archive `{archive_path.name}`  \nSHA-256 `{file_hash(archive_path)}`  \n"
                    f"Windows EXE SHA-256 `{record['executableSha256']}`"]
        front = ["AUDIT.md", "STUDIO.md", "README.md", "evidence/smoke-result.json", "evidence/calibration-result.json", "examples/line-commissioning.json", "examples/paired-pilot-seed17.json"]
        suffixes = {".cs", ".csproj", ".xaml", ".py", ".ps1"}
        code = sorted(n for n in archive.namelist() if PurePosixPath(n).suffix in suffixes)
        for name in front + code:
            content = archive.read(name).decode("utf-8-sig").rstrip()
            sections.append(f"## {name}\n\n~~~~\n{content}\n~~~~")
        destination.parent.mkdir(parents=True, exist_ok=True)
        with staged_output(destination) as stage:
            stage.write_bytes(("\n\n".join(sections) + "\n").encode("utf-8"))
    print(f"Wrote {destination.name} with {len(front + code)} review files.")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    commands = parser.add_subparsers(dest="command", required=True)
    check = commands.add_parser("verify", help="Verify an original extraction or a ZIP without extracting it.")
    check.add_argument("path", nargs="?", type=Path, default=ROOT)
    make = commands.add_parser("pack", help="Package a tested executable with matching source and evidence.")
    make.add_argument("--exe", type=Path, default=ROOT / "build" / "portable" / "SteveBenchmark.exe")
    make.add_argument("--out", type=Path, default=ROOT / "share" / "SteveBench-0.5.0-win-x64-audit.zip")
    brief = commands.add_parser("review", help="Create a single Markdown audit packet from a verified release ZIP.")
    brief.add_argument("archive", type=Path)
    brief.add_argument("out", type=Path)
    args = parser.parse_args()
    if args.command == "verify":
        verify(args.path)
    elif args.command == "review":
        review(args.archive, args.out)
    else:
        pack(args.exe, args.out)
