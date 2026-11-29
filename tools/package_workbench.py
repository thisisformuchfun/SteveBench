"""Package a source revision with the built Windows desktop and its Python workbench."""
import argparse
import hashlib
from pathlib import Path
import subprocess
import tempfile
from zipfile import ZIP_DEFLATED, ZipFile

ROOT = Path(__file__).resolve().parents[1]


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--revision", default="HEAD")
    parser.add_argument("--exe", type=Path, default=ROOT / "share/SteveBenchmark.exe")
    parser.add_argument("--out", required=True, type=Path)
    args = parser.parse_args()
    if not args.exe.is_file():
        parser.error("Build the desktop first with tools/build-release.ps1.")
    dest = args.out.resolve()
    dest.parent.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory(dir=dest.parent) as tmp:
        draft = Path(tmp) / "workbench.zip"
        subprocess.run(["git", "archive", "--format=zip", "--prefix=SteveBench/",
                        "-o", str(draft), args.revision], cwd=ROOT, check=True)
        with ZipFile(draft, "a", compression=ZIP_DEFLATED, compresslevel=6) as archive:
            archive.write(args.exe, "SteveBench/share/SteveBenchmark.exe")
            for path in ("Open SteveBench.cmd", "benchmark/run.py", "benchmark/judge.py", "benchmark/suite.json",
                         "examples/career-finetunes/agent/harnesses.py", "examples/career-finetunes/profiles.json"):
                archive.getinfo("SteveBench/" + path)
        with ZipFile(draft) as archive:
            if bad := archive.testzip():
                raise ValueError("Invalid ZIP member: " + bad)
        draft.replace(dest)
    with dest.open("rb") as stream:
        digest = hashlib.file_digest(stream, "sha256").hexdigest()
    dest.with_suffix(dest.suffix + ".sha256").write_text(f"{digest}  {dest.name}\n", encoding="ascii")
    print(f"{dest.name}  {digest}")


if __name__ == "__main__":
    main()
