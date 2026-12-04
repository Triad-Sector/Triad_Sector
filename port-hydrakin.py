
import json
import subprocess
import sys
from pathlib import Path, PurePosixPath

SOURCE = "FETCH_HEAD"
ROOT = "Resources/Textures"
APPLY = "--apply" in sys.argv

def git_bytes(*args):
    return subprocess.check_output(["git", *args])

def local_path(git_path):
    return Path(*PurePosixPath(git_path).parts)

files = set(
    git_bytes(
        "ls-tree", "-r", "--name-only", SOURCE, "--", ROOT
    ).decode("utf-8").splitlines()
)

meta_files = [
    p for p in files if p.endswith(".rsi/meta.json")
]

copied = 0
added_states = 0
skipped = 0

for meta_path in sorted(meta_files):
    try:
        source_meta = json.loads(
            git_bytes("show", f"{SOURCE}:{meta_path}")
        )
    except Exception:
        continue

    hydrakin_states = [
        state for state in source_meta.get("states", [])
        if "hydrakin" in state.get("name", "").lower()
    ]

    if not hydrakin_states:
        continue

    target_meta_path = local_path(meta_path)

    if target_meta_path.exists():
        try:
            target_meta = json.loads(
                target_meta_path.read_text(encoding="utf-8")
            )
        except Exception:
            print(f"SKIP invalid metadata: {meta_path}")
            skipped += 1
            continue
    else:
        target_meta = {
            key: value
            for key, value in source_meta.items()
            if key != "states"
        }
        target_meta["states"] = []

    existing_names = {
        state.get("name")
        for state in target_meta.get("states", [])
    }

    changed = False

    for state in hydrakin_states:
        name = state.get("name")
        if not name:
            continue

        png_path = str(
            PurePosixPath(meta_path).parent / f"{name}.png"
        )

        if png_path not in files:
            print(f"SKIP missing source PNG: {png_path}")
            skipped += 1
            continue

        target_png = local_path(png_path)

        if not target_png.exists():
            print(f"{'COPY' if APPLY else 'WOULD COPY'} {png_path}")

            if APPLY:
                target_png.parent.mkdir(parents=True, exist_ok=True)
                target_png.write_bytes(
                    git_bytes("show", f"{SOURCE}:{png_path}")
                )

            copied += 1

        if name not in existing_names:
            print(f"{'ADD' if APPLY else 'WOULD ADD'} {meta_path}: {name}")

            if APPLY:
                target_meta.setdefault("states", []).append(state)

            added_states += 1
            changed = True

    if APPLY and changed:
        target_meta_path.parent.mkdir(parents=True, exist_ok=True)
        target_meta_path.write_text(
            json.dumps(target_meta, indent=2) + "\n",
            encoding="utf-8"
        )

print("\n--- SUMMARY ---")
print(f"PNG files: {copied}")
print(f"Metadata states: {added_states}")
print(f"Skipped: {skipped}")
print("Mode:", "APPLY" if APPLY else "DRY RUN")
