"""Create a local source snapshot using explicit, reviewed relative paths."""
import gzip
import hashlib
from pathlib import Path, PurePosixPath
import re
import sys
import xml.etree.ElementTree as ET
import zipfile

ROOT = Path(__file__).resolve().parents[2]
LIST = ROOT / "tools/build/source-files.txt"
FORBIDDEN = re.compile(
    rb"sk-(?:proj-|svcacct-)?[A-Za-z0-9_-]{36,}|AIza[\w-]{35}|gh[pousr]_\w{30,}|"
    rb"github_pat_\w{50,}|-----BEGIN [A-Z ]*PRIVATE KEY-----|"
    rb"[A-Z]:[\\/](?:Users|translate)[\\/]|SQLite format 3\x00|"
    rb"(?i:jobba\s+kap\s+[123]|bryggan[-]i[-]bjorkhamn)|(?m:^<<<<<<< |^>>>>>>> )"
)
BANNED = {".git", ".codex", ".tools", "output", "obj", "bin", "sample", "dist", ".vs"}


def reviewed_files():
    seen = set()
    for item in LIST.read_text(encoding="utf-8-sig").splitlines():
        p = PurePosixPath(item)
        if (p.as_posix() != item or p.is_absolute() or ":" in item or "\\" in item
                or ".." in p.parts or BANNED.intersection(s.lower() for s in p.parts)
                or item.lower() in seen or p.suffix.lower() in {
                    ".pdf", ".log", ".exe", ".dll", ".db", ".pfx", ".key", ".sqlite", ".zip", ".wav"
                } or (p.suffix.lower() == ".json" and item != "global.json")):
            raise ValueError(f"Unapproved path: {item}")
        seen.add(item.lower())
        src = ROOT / item
        if not src.is_file() or src.resolve() != src or src.is_symlink():
            raise ValueError(f"Missing file or link: {item}")
        data = src.read_bytes()
        raw = gzip.decompress(data) if item.endswith(".gz") else data
        if FORBIDDEN.search(raw) or FORBIDDEN.search(raw.replace(b"\0", b"")):
            raise ValueError(f"Possible private or unresolved content: {item}")
        yield item, data


def main():
    version = ET.parse(ROOT / "Directory.Build.props").findtext(".//Version")
    if not version or not re.fullmatch(r"\d+\.\d+\.\d+", version):
        raise ValueError("Invalid project version")
    out = Path(sys.argv[1]) if len(sys.argv) > 1 else ROOT / "output" / "installer"
    out.mkdir(parents=True, exist_ok=True)
    path = out / f"Margin-{version}-Source.zip"
    checksum = path.with_suffix(".zip.sha256")
    if path.exists() or checksum.exists():
        raise FileExistsError("Choose a fresh output directory")
    files = dict(reviewed_files())
    for name in ("LICENSE", "README.md", "tools/build/source-files.txt", "packaging/installer/Margin.iss"):
        if name not in files:
            raise ValueError(f"Missing release input: {name}")
    with zipfile.ZipFile(path, "x", zipfile.ZIP_DEFLATED) as archive:
        for name, data in files.items():
            archive.writestr(name, data)
    with zipfile.ZipFile(path) as archive:
        if archive.namelist() != list(files) or any(archive.read(k) != v for k, v in files.items()):
            raise ValueError("Archive verification failed")
    digest = hashlib.sha256(path.read_bytes()).hexdigest()
    checksum.write_text(f"{digest}  {path.name}\n", encoding="ascii")
    print(f"Checked {len(files)} source inputs. {path}  {digest}")


if __name__ == "__main__":
    main()
