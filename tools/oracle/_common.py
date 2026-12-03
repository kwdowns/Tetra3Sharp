"""Shared helpers for the oracle scripts (dev only, never shipped).

Every golden carries a `provenance` block: tetra3rs version and git hash,
machine, OS, Python/numpy versions and the sha256 of every input. Goldens are
written byte-reproducibly (sorted keys, compact separators, no timestamps, no
wall-clock values) and are never silently overwritten (pass --force).
"""
import hashlib, json, math, os, platform, struct, sys

import numpy as np

REPO = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
ORACLE_DIR = os.path.join(REPO, "tests", "Tetra3Sharp.Tests", "Oracle")
# The gaia-catalog==0.1.3 file: $TETRA3_GAIA_CATALOG, else data/raw/gaia_merged.bin (data/ is gitignored).
GAIA_PATH = os.environ.get("TETRA3_GAIA_CATALOG") or os.path.join(REPO, "data", "raw", "gaia_merged.bin")
GAIA_SHA256 = "bd65c23c14798175851682f2192b4698bc147162feea937a21a371184c1b8a90"
TETRA3RS_VERSION = "0.14.1"
MAX_GOLDEN_BYTES = 2 * 1024 * 1024


def sha256_file(path):
    h = hashlib.sha256()
    with open(path, "rb") as f:
        for chunk in iter(lambda: f.read(1 << 20), b""):
            h.update(chunk)
    return h.hexdigest()


def check_machine():
    m = platform.machine().lower()
    if m not in ("amd64", "x86_64"):
        sys.exit(f"bit-level goldens must be made on x86-64 (this is {platform.machine()})")


def check_gaia(path=GAIA_PATH):
    sha = sha256_file(path)
    if sha != GAIA_SHA256:
        sys.exit(f"{path}: sha256 {sha} != pinned {GAIA_SHA256}")
    return sha


def provenance(inputs, tetra=True):
    """inputs: {label: path}. Paths are recorded repo-relative with their sha256."""
    p = dict(machine=platform.machine(), os=platform.platform(),
             python=platform.python_version(), numpy=np.__version__,
             inputs={k: dict(path=os.path.relpath(v, REPO).replace("\\", "/"),
                             sha256=sha256_file(v)) for k, v in sorted(inputs.items())})
    if tetra:
        import tetra3rs
        if tetra3rs.__version__ != TETRA3RS_VERSION:
            sys.exit(f"tetra3rs {tetra3rs.__version__} != pinned {TETRA3RS_VERSION}")
        p["tetra3rs_version"] = tetra3rs.__version__
        p["tetra3rs_git"] = tetra3rs.__git_hash__
    return p


def f32_bits(v):
    """Exact IEEE-754 single bits as 8 hex chars (little-endian bytes reversed
    to the usual big-endian reading, e.g. 1.0 -> '3f800000')."""
    f = np.float32(v)
    if isinstance(v, float) and not math.isnan(v) and float(f) != v:
        raise ValueError(f"{v!r} is not exactly representable as f32")
    return struct.pack(">f", float(f)).hex()


def f64_bits(v):
    return struct.pack(">d", float(v)).hex()


def write_golden(name, obj, force=False):
    os.makedirs(ORACLE_DIR, exist_ok=True)
    path = os.path.join(ORACLE_DIR, name)
    if os.path.exists(path) and not force:
        sys.exit(f"{path} exists; pass --force to regenerate it deliberately")
    data = json.dumps(obj, sort_keys=True, separators=(",", ":"), allow_nan=False)
    if len(data) > MAX_GOLDEN_BYTES:
        sys.exit(f"{name}: {len(data)} bytes exceeds the 2 MB golden budget")
    with open(path, "w", encoding="utf-8", newline="\n") as f:
        f.write(data + "\n")
    print(f"wrote {path} ({len(data)} bytes)")
    return path


def read_gaia_raw(path=GAIA_PATH):
    """GDR3 v1 reader mirroring catalogs/gaia.rs: returns the raw structured
    array (all records, file order) and the indices of finite records (the
    ones load_gaia_binary keeps)."""
    with open(path, "rb") as f:
        hdr = f.read(16)
        if hdr[:4] != b"GDR3":
            raise ValueError("expected magic GDR3")
        ver, n = struct.unpack("<IQ", hdr[4:16])
        if ver != 1:
            raise ValueError(f"unsupported GDR3 version {ver}")
        dt = np.dtype([("id", "<i8"), ("ra", "<f8"), ("dec", "<f8"),
                       ("mag", "<f4"), ("pmra", "<f4"), ("pmdec", "<f4")])
        rec = np.frombuffer(f.read(n * 36), dtype=dt, count=n)
    finite = (np.isfinite(rec["ra"]) & np.isfinite(rec["dec"]) & np.isfinite(rec["mag"])
              & np.isfinite(rec["pmra"]) & np.isfinite(rec["pmdec"]))
    return rec, np.nonzero(finite)[0]


# star_from_gaia (src/star.rs), replicated with the same casts and order.
GAIA_EPOCH_YEAR = 2016.0
MAS_PER_YR_TO_RAD_PER_YR = 2.0 * math.pi / (3600.0 * 1000.0 * 360.0)
DEG_TO_RAD_F64 = math.pi / 180.0          # Rust f64::to_radians constant


def star_from_gaia(ra_deg_f64, dec_deg_f64, pmra_f32, pmdec_f32, epoch_year):
    """Scalar replication. Returns (ra_rad_f32, dec_rad_f32, pole_branch)."""
    ra_deg = float(np.float32(ra_deg_f64))       # loader: ra as f32
    dec_deg = float(np.float32(dec_deg_f64))
    ra_rad = ra_deg * DEG_TO_RAD_F64             # (ra_deg as f64).to_radians()
    dec_rad = dec_deg * DEG_TO_RAD_F64
    if epoch_year is None:
        return np.float32(ra_rad), np.float32(dec_rad), False
    dt = epoch_year - GAIA_EPOCH_YEAR
    cos_dec = math.cos(dec_rad)                  # CRT cos, like Rust's f64::cos
    pole = not (abs(cos_dec) > 0.05)
    if not pole:
        mu_ra = (float(pmra_f32) * MAS_PER_YR_TO_RAD_PER_YR) / cos_dec
        mu_dec = float(pmdec_f32) * MAS_PER_YR_TO_RAD_PER_YR
    else:
        mu_ra = mu_dec = 0.0
    ra = ra_rad + mu_ra * dt
    dec = dec_rad + mu_dec * dt
    return np.float32(ra), np.float32(dec), pole


def star_from_gaia_vec(rec, epoch_year):
    """Vectorised version for the renderer (numpy cos; not used for goldens)."""
    ra_rad = rec["ra"].astype(np.float32).astype(np.float64) * DEG_TO_RAD_F64
    dec_rad = rec["dec"].astype(np.float32).astype(np.float64) * DEG_TO_RAD_F64
    dt = epoch_year - GAIA_EPOCH_YEAR
    cos_dec = np.cos(dec_rad)
    ok = np.abs(cos_dec) > 0.05
    mu_ra = np.where(ok, rec["pmra"].astype(np.float64) * MAS_PER_YR_TO_RAD_PER_YR
                     / np.where(ok, cos_dec, 1.0), 0.0)
    mu_dec = np.where(ok, rec["pmdec"].astype(np.float64) * MAS_PER_YR_TO_RAD_PER_YR, 0.0)
    return ((ra_rad + mu_ra * dt).astype(np.float32),
            (dec_rad + mu_dec * dt).astype(np.float32))
