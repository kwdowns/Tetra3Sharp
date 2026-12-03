"""Format-1 (legacy) database files written by old tetra3rs wheels, and what
tetra3rs 0.14.1 makes of them.

tetra3rs 0.13.0 writes format 1 behind the `T3DB` + version-1 header; 0.12.0
and earlier write the bare format-1 payload with no header. 0.14 still loads
both (deprecated). This script builds one small database with each old wheel
(same parameters), saves it as a fixture under the Oracle folder, then loads
each fixture with 0.14.1, re-saves it (format 2) and records the sha256 of the
re-saved bytes. The C# gate checks `LoadFromFile(fixture).ToBytes()` hashes to
the same value, byte for byte.

    uv run --no-project --with tetra3rs==0.14.1 --with numpy \\
      python tools/oracle/legacy_db.py [--force]

The old wheels are run through `uv run --with tetra3rs==<version>` in a
subprocess (this script's `--generate` mode), so `uv` must be on PATH. The
Gaia catalog comes from `$TETRA3_GAIA_CATALOG` or `data/raw/gaia_merged.bin`.
"""
import argparse, hashlib, os, subprocess, sys, tempfile

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import _common as C  # noqa: E402

OLD_VERSIONS = ("0.12.0", "0.13.0")

# Small on purpose (a few thousand stars, ~170 KB): the fixtures are committed.
GEN_KWARGS = dict(max_fov_deg=40.0, star_max_magnitude=5.0, verification_stars_per_fov=20,
                  patterns_per_lattice_field=10, lattice_field_oversampling=10,
                  epoch_proper_motion_year=2026.0, catalog_nside=8)


def fixture_name(version):
    return f"legacy_db_{version}.t3db"


def generate(version, out):
    """Runs under the old wheel: build the database and save it."""
    import tetra3rs
    if tetra3rs.__version__ != version:
        sys.exit(f"tetra3rs {tetra3rs.__version__} != requested {version}")
    db = tetra3rs.SolverDatabase.generate_from_gaia(C.GAIA_PATH, **GEN_KWARGS)
    db.save_to_file(out)
    print(f"tetra3rs {version}: {db.num_stars} stars, {db.num_patterns} patterns -> {out}")


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--generate", nargs=2, metavar=("VERSION", "OUT"), help=argparse.SUPPRESS)
    ap.add_argument("--out", default="legacy_db.json")
    ap.add_argument("--force", action="store_true")
    a = ap.parse_args()
    if a.generate:
        generate(*a.generate)
        return

    C.check_machine()
    gaia_sha = C.check_gaia()
    import tetra3rs

    rows = {}
    inputs = {}
    for version in OLD_VERSIONS:
        path = os.path.join(C.ORACLE_DIR, fixture_name(version))
        if os.path.exists(path) and not a.force:
            sys.exit(f"{path} exists; pass --force to regenerate it deliberately")
        subprocess.run(["uv", "run", "--no-project", "--with", f"tetra3rs=={version}", "--with", "numpy",
                        "python", "-I", os.path.abspath(__file__), "--generate", version, path], check=True)
        raw = open(path, "rb").read()
        db = tetra3rs.SolverDatabase.load_from_file(path)
        with tempfile.TemporaryDirectory() as tmp:
            resaved = os.path.join(tmp, "resaved.t3db")
            db.save_to_file(resaved)
            v2 = open(resaved, "rb").read()
        rows[version] = dict(
            file=fixture_name(version),
            header=raw[:6].hex() if raw[:4] == b"T3DB" else None,
            num_stars=db.num_stars,
            num_patterns=db.num_patterns,
            resaved_bytes=len(v2),
            resaved_sha256=hashlib.sha256(v2).hexdigest(),
        )
        inputs[f"fixture_{version}"] = path

    golden = dict(
        description="Format-1 databases from old tetra3rs wheels (0.12.0: headerless; 0.13.0: T3DB v1 header), "
                    "loaded and re-saved (format 2) by tetra3rs 0.14.1",
        generate_kwargs=GEN_KWARGS,
        gaia_sha256=gaia_sha,
        fixtures=rows,
        provenance=C.provenance(inputs),
    )
    C.write_golden(a.out, golden, force=a.force)


if __name__ == "__main__":
    main()
