"""Synthetic star-field renderer (truth frames) for the plate-solve oracle and
the C# tests. numpy + pillow only; independent of tetra3rs and of the C# port.

usage:
  render.py <out_dir> [--set synth20] [--only NAME ...] [--gaia PATH] [--force]
  render.py <out_dir> --spec '<json frame spec>'      (one custom frame)

Each frame writes <name>.png (lossless 8-bit, mode L) and <name>.truth.json;
the set writes manifest.json (frame names, PNG and truth sha256s, gaia sha256).

Conventions
- Catalog: GDR3 v1 file read directly ('<qddfff' records); non-finite records
  are skipped as in catalogs/gaia.rs; proper motion is applied as in
  star_from_gaia (src/star.rs) at `epoch` (default 2026.0), positions rounded
  to f32 radians exactly like the crate.
- Attitude: R (ICRS -> camera) built like tests/common/mod.rs
  rotation_from_ra_dec_roll, in f64: rows are camera +X (right), +Y (down),
  +Z (boresight). Without roll, +X = normalize(north x boresight). `roll_deg`
  is the renderer's rotation parameter, NOT the oracle's roll_deg (position
  angle of +Y East of North); compare attitudes through the matrix.
- Pinhole: f = (W/2)/tan(fov/2); x = f*vx/vz, y = f*vy/vz (centre origin,
  +X right, +Y down). Pixel (col,row) has centre (col-(W-1)/2, row-(H-1)/2) and
  spans +-0.5 px around it. parity_flip negates x after projection.
- PSF: pixel-integrated circular Gaussian (separable erf differences, exact
  math.erf), true centre = projected point. Flux F = F0*10^(-0.4(G-G0)) e-.
- Sky: bg + gx*x + gy*y (e-/px), times vignetting 1 - vig*(r/r_corner)^2
  (applied to stars and sky).
- Noise: per pixel, an independent xorshift64* stream (Rng in
  tests/common/mod.rs) whose state is splitmix64(seed + (i+1)*0x9E3779B97F4A7C15)
  for pixel index i = row*W + col (0 replaced by 1). Each pixel draws exactly
  five values in this order: u0 for Poisson inversion (lambda < 50),
  u1,u2 Box-Muller normal for the Poisson normal approximation (lambda >= 50),
  u3,u4 Box-Muller normal for read noise. unit_f64 = (next>>11)/2^53;
  gauss = sqrt(-2 ln max(u,1e-12)) * cos(2 pi u'). Scene randomness (dot
  positions, hot pixels) uses one scalar xorshift64* seeded with
  splitmix64(seed ^ 0xD1B54A32D192ED03).
- DN = round_half_away(e/gain + bias + read_noise*z), clipped to [0, 255].
Byte-identical PNGs are guaranteed only on the same machine/numpy/pillow stack.
"""
import argparse, hashlib, json, math, os, struct, sys

import numpy as np
import PIL
from PIL import Image

REPO = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
DEFAULT_GAIA = os.path.join(REPO, "data", "raw", "gaia_merged.bin")
M64 = (1 << 64) - 1
GOLDEN = 0x9E3779B97F4A7C15

DEFAULTS = dict(
    kind="sky",            # sky | noise | dots | few | overexposed
    ra_deg=0.0, dec_deg=0.0, roll_deg=0.0, fov_deg=8.9,
    width=1280, height=800, epoch=2026.0, mag_limit=10.0, parity_flip=False,
    psf_sigma=1.5, F0=1500.0, G0=8.0, bg=30.0, grad_x=0.0, grad_y=0.0,
    vignette=0.0, gain=1.0, bias=10.0, read_noise=3.0,
    hot_pixels=0, hot_value=255, trail=None,      # trail: [x0,y0,x1,y1,e_per_px]
    n_dots=0, few_n=3, seed=1,
)

# --- the 20-frame set (deterministic named manifest) -----------------------
SYNTH20 = [
    dict(name="s01_clean_ra10_dec20", ra_deg=10.0, dec_deg=20.0, roll_deg=0.0, seed=101),
    dict(name="s02_clean_orion", ra_deg=83.8, dec_deg=-5.4, roll_deg=30.0, seed=102),
    dict(name="s03_clean_rawrap_hi", ra_deg=0.3, dec_deg=45.0, roll_deg=90.0, seed=103),
    dict(name="s04_clean_rawrap_lo", ra_deg=359.8, dec_deg=-30.0, roll_deg=200.0, seed=104),
    dict(name="s05_clean_npole", ra_deg=0.0, dec_deg=89.5, roll_deg=10.0, seed=105),
    dict(name="s06_clean_spole", ra_deg=120.0, dec_deg=-89.7, roll_deg=300.0, seed=106),
    dict(name="s07_clean_cygnus", ra_deg=305.0, dec_deg=40.0, roll_deg=45.0, seed=107),
    dict(name="s08_clean_ngp_sparse", ra_deg=192.9, dec_deg=27.1, roll_deg=135.0, seed=108),
    dict(name="s09_clean_galcentre", ra_deg=266.4, dec_deg=-29.0, roll_deg=250.0,
         seed=109, grad_x=0.01, grad_y=-0.008, vignette=0.25),
    dict(name="s10_noisy_rn8", ra_deg=150.0, dec_deg=10.0, roll_deg=60.0, seed=110,
         read_noise=8.0, bg=60.0),
    dict(name="s11_noisy_bright_sky", ra_deg=45.0, dec_deg=-60.0, roll_deg=330.0,
         seed=111, bg=120.0, grad_x=0.03, vignette=0.3),
    dict(name="s12_lowsnr", ra_deg=230.0, dec_deg=55.0, roll_deg=15.0, seed=112,
         F0=500.0, read_noise=5.0),
    dict(name="s13_fov_minus0p3", ra_deg=20.0, dec_deg=-15.0, roll_deg=100.0,
         seed=113, fov_deg=8.6),
    dict(name="s14_fov_plus0p3", ra_deg=290.0, dec_deg=5.0, roll_deg=170.0,
         seed=114, fov_deg=9.2),
    dict(name="s15_parity_flip", ra_deg=110.0, dec_deg=30.0, roll_deg=75.0,
         seed=115, parity_flip=True),
    dict(name="s16_hotpix_trail", ra_deg=180.0, dec_deg=-45.0, roll_deg=20.0,
         seed=116, hot_pixels=40, trail=[-600.0, -300.0, 550.0, 380.0, 120.0],
         psf_sigma=2.2),
    dict(name="u01_pure_noise", kind="noise", seed=201),
    dict(name="u02_random_dots", kind="dots", n_dots=60, seed=202),
    dict(name="u03_three_stars", kind="few", few_n=3, ra_deg=60.0, dec_deg=25.0,
         roll_deg=0.0, seed=203),
    dict(name="u04_overexposed", kind="overexposed", ra_deg=200.0, dec_deg=0.0,
         roll_deg=0.0, seed=204, bg=235.0),
]
# --- sizes10: other frame sizes for the centroid gate (tools/oracle/extract_sizes.py) ---
# f stays the 1280-wide 8.9 deg focal length (8223.7 px): 1024x640 and 999x601 are sensor crops.
SIZES10 = [
    dict(name="z01_720_clean", width=1280, height=720, ra_deg=30.0, dec_deg=10.0,
         roll_deg=15.0, seed=301),
    dict(name="z02_720_noisy_grad", width=1280, height=720, ra_deg=140.0, dec_deg=-20.0,
         roll_deg=80.0, seed=302, bg=90.0, grad_x=0.02, grad_y=0.01, vignette=0.3,
         read_noise=6.0),
    dict(name="z03_720_hotpix_trail", width=1280, height=720, ra_deg=250.0, dec_deg=60.0,
         roll_deg=200.0, seed=303, hot_pixels=30, trail=[-500.0, -200.0, 400.0, 250.0, 150.0]),
    dict(name="z04_720_saturated", width=1280, height=720, ra_deg=84.0, dec_deg=-1.5,
         roll_deg=0.0, seed=304, F0=6000.0, mag_limit=9.0),
    dict(name="z05_640_clean", width=1024, height=640, fov_deg=7.1264, ra_deg=200.0,
         dec_deg=-60.0, roll_deg=40.0, seed=305, mag_limit=9.5),
    dict(name="z06_640_bright_sky", width=1024, height=640, fov_deg=7.1264, ra_deg=10.0,
         dec_deg=41.0, roll_deg=120.0, seed=306, bg=150.0, read_noise=5.0, grad_y=0.04,
         vignette=0.2),
    dict(name="z07_640_lowsnr_defocus", width=1024, height=640, fov_deg=7.1264, ra_deg=330.0,
         dec_deg=-10.0, roll_deg=250.0, seed=307, F0=600.0, psf_sigma=2.4),
    dict(name="z08_800_undersampled", width=1280, height=800, ra_deg=280.0, dec_deg=-20.0,
         roll_deg=10.0, seed=308, psf_sigma=0.9, mag_limit=9.5),
    dict(name="z09_odd_999x601", width=999, height=601, fov_deg=6.9518, ra_deg=100.0,
         dec_deg=5.0, roll_deg=300.0, seed=309, grad_x=-0.02),
    dict(name="z10_640_dots", width=1024, height=640, kind="dots", n_dots=80, seed=310),
]
SETS = {"synth20": SYNTH20, "sizes10": SIZES10}


# --- RNG -------------------------------------------------------------------
def splitmix64(z):
    z = (z + 0) & M64
    z = ((z ^ (z >> 30)) * 0xBF58476D1CE4E5B9) & M64
    z = ((z ^ (z >> 27)) * 0x94D049BB133111EB) & M64
    return z ^ (z >> 31)


class Rng:
    """Scalar xorshift64* (identical to tests/common/mod.rs Rng)."""

    def __init__(self, seed):
        self.s = seed & M64 or 1

    def next_u64(self):
        x = self.s
        x ^= x >> 12
        x ^= (x << 25) & M64
        x ^= x >> 27
        self.s = x
        return (x * 0x2545F4914F6CDD1D) & M64

    def unit_f64(self):
        return (self.next_u64() >> 11) / float(1 << 53)

    def gauss(self):
        u1 = max(self.unit_f64(), 1e-12)
        u2 = self.unit_f64()
        return math.sqrt(-2.0 * math.log(u1)) * math.cos(2.0 * math.pi * u2)


class LaneRng:
    """One xorshift64* stream per pixel, advanced in lockstep (numpy uint64)."""

    def __init__(self, seed, n):
        i = np.arange(1, n + 1, dtype=np.uint64)
        with np.errstate(over="ignore"):
            z = np.uint64(seed & M64) + i * np.uint64(GOLDEN)
            z = (z ^ (z >> np.uint64(30))) * np.uint64(0xBF58476D1CE4E5B9)
            z = (z ^ (z >> np.uint64(27))) * np.uint64(0x94D049BB133111EB)
            z = z ^ (z >> np.uint64(31))
        z[z == 0] = np.uint64(1)
        self.s = z

    def unit_f64(self):
        x = self.s
        x = x ^ (x >> np.uint64(12))
        x = x ^ (x << np.uint64(25))
        x = x ^ (x >> np.uint64(27))
        self.s = x
        with np.errstate(over="ignore"):
            r = x * np.uint64(0x2545F4914F6CDD1D)
        return (r >> np.uint64(11)).astype(np.float64) / float(1 << 53)

    def gauss(self):
        u1 = np.maximum(self.unit_f64(), 1e-12)
        u2 = self.unit_f64()
        return np.sqrt(-2.0 * np.log(u1)) * np.cos(2.0 * math.pi * u2)


# --- catalog ---------------------------------------------------------------
_CAT = {}


def load_catalog(path, epoch):
    key = (path, epoch)
    if key in _CAT:
        return _CAT[key]
    raw = open(path, "rb").read()
    if raw[:4] != b"GDR3":
        sys.exit("gaia: expected magic GDR3")
    ver, n = struct.unpack("<IQ", raw[4:16])
    if ver != 1:
        sys.exit(f"gaia: unsupported version {ver}")
    dt = np.dtype([("id", "<i8"), ("ra", "<f8"), ("dec", "<f8"),
                   ("mag", "<f4"), ("pmra", "<f4"), ("pmdec", "<f4")])
    rec = np.frombuffer(raw, dtype=dt, count=n, offset=16)
    ok = (np.isfinite(rec["ra"]) & np.isfinite(rec["dec"]) & np.isfinite(rec["mag"])
          & np.isfinite(rec["pmra"]) & np.isfinite(rec["pmdec"]))
    rec = rec[ok]
    d2r = math.pi / 180.0
    ra = rec["ra"].astype(np.float32).astype(np.float64) * d2r
    dec = rec["dec"].astype(np.float32).astype(np.float64) * d2r
    dty = epoch - 2016.0
    k = 2.0 * math.pi / (3600.0 * 1000.0 * 360.0)
    c = np.cos(dec)
    pm_ok = np.abs(c) > 0.05
    mu_ra = np.where(pm_ok, rec["pmra"].astype(np.float64) * k / np.where(pm_ok, c, 1.0), 0.0)
    mu_dec = np.where(pm_ok, rec["pmdec"].astype(np.float64) * k, 0.0)
    ra32 = (ra + mu_ra * dty).astype(np.float32).astype(np.float64)
    dec32 = (dec + mu_dec * dty).astype(np.float32).astype(np.float64)
    uv = np.stack([np.cos(dec32) * np.cos(ra32), np.cos(dec32) * np.sin(ra32),
                   np.sin(dec32)], axis=1)
    cat = dict(id=rec["id"].copy(), mag=rec["mag"].astype(np.float64), uv=uv,
               sha256=hashlib.sha256(raw).hexdigest())
    _CAT[key] = cat
    return cat


def rotation_from_ra_dec_roll(ra, dec, roll):
    """f64 version of tests/common/mod.rs rotation_from_ra_dec_roll (radians)."""
    z = np.array([math.cos(dec) * math.cos(ra), math.cos(dec) * math.sin(ra), math.sin(dec)])
    z /= np.linalg.norm(z)
    raw_x = np.cross([0.0, 0.0, 1.0], z)
    if np.linalg.norm(raw_x) > 1e-6:
        x0 = raw_x / np.linalg.norm(raw_x)
    else:
        x0 = np.cross([1.0, 0.0, 0.0], z)
        x0 /= np.linalg.norm(x0)
    y0 = np.cross(z, x0)
    x = x0 * math.cos(roll) + y0 * math.sin(roll)
    y = -x0 * math.sin(roll) + y0 * math.cos(roll)
    return np.array([x, y, z])


def quat_from_matrix(m):
    """Hamilton scalar-first quaternion with w >= 0 (truth only)."""
    t = m[0, 0] + m[1, 1] + m[2, 2]
    if t > 0:
        s = math.sqrt(t + 1.0) * 2
        q = [0.25 * s, (m[2, 1] - m[1, 2]) / s, (m[0, 2] - m[2, 0]) / s, (m[1, 0] - m[0, 1]) / s]
    elif m[0, 0] > m[1, 1] and m[0, 0] > m[2, 2]:
        s = math.sqrt(1.0 + m[0, 0] - m[1, 1] - m[2, 2]) * 2
        q = [(m[2, 1] - m[1, 2]) / s, 0.25 * s, (m[0, 1] + m[1, 0]) / s, (m[0, 2] + m[2, 0]) / s]
    elif m[1, 1] > m[2, 2]:
        s = math.sqrt(1.0 + m[1, 1] - m[0, 0] - m[2, 2]) * 2
        q = [(m[0, 2] - m[2, 0]) / s, (m[0, 1] + m[1, 0]) / s, 0.25 * s, (m[1, 2] + m[2, 1]) / s]
    else:
        s = math.sqrt(1.0 + m[2, 2] - m[0, 0] - m[1, 1]) * 2
        q = [(m[1, 0] - m[0, 1]) / s, (m[0, 2] + m[2, 0]) / s, (m[1, 2] + m[2, 1]) / s, 0.25 * s]
    if q[0] < 0:
        q = [-v for v in q]
    return q


# --- rendering ---------------------------------------------------------------
def _erf_profile(lo, n, centre, sigma):
    """Pixel-integrated 1-D Gaussian over pixels lo..lo+n-1 (pixel-centre coords)."""
    s = sigma * math.sqrt(2.0)
    e = [math.erf((lo + k - 0.5 - centre) / s) for k in range(n + 1)]
    return np.array([0.5 * (e[k + 1] - e[k]) for k in range(n)])


def add_psf(img, col, row, flux, sigma):
    """col,row: true centre in array coords (pixel (c,r) centre at (c,r))."""
    H, W = img.shape
    half = int(math.ceil(5.0 * sigma)) + 1
    c0, c1 = max(int(math.floor(col)) - half, 0), min(int(math.floor(col)) + half + 1, W)
    r0, r1 = max(int(math.floor(row)) - half, 0), min(int(math.floor(row)) + half + 1, H)
    if c0 >= c1 or r0 >= r1:
        return
    gx = _erf_profile(c0, c1 - c0, col, sigma)
    gy = _erf_profile(r0, r1 - r0, row, sigma)
    img[r0:r1, c0:c1] += flux * np.outer(gy, gx)


def project(cat, R, f, W, H, mag_limit, parity, margin):
    v = cat["uv"] @ R.T
    sel = (v[:, 2] > 0.01) & (cat["mag"] <= mag_limit)
    idx = np.nonzero(sel)[0]
    x = f * v[idx, 0] / v[idx, 2]
    y = f * v[idx, 1] / v[idx, 2]
    if parity:
        x = -x
    hw, hh = (W - 1) / 2.0, (H - 1) / 2.0
    keep = (np.abs(x) <= hw + margin) & (np.abs(y) <= hh + margin)
    idx, x, y = idx[keep], x[keep], y[keep]
    order = np.argsort(cat["mag"][idx], kind="stable")   # brightest first, file order ties
    return idx[order], x[order], y[order]


def round_half_away(a):
    return np.sign(a) * np.floor(np.abs(a) + 0.5)


def render(spec, gaia_path):
    p = dict(DEFAULTS)
    p.update(spec)
    W, H = int(p["width"]), int(p["height"])
    hw, hh = (W - 1) / 2.0, (H - 1) / 2.0
    fov = math.radians(p["fov_deg"])
    f = (W / 2.0) / math.tan(fov / 2.0)
    R = rotation_from_ra_dec_roll(math.radians(p["ra_deg"]), math.radians(p["dec_deg"]),
                                  math.radians(p["roll_deg"]))
    scene = Rng(splitmix64(p["seed"] ^ 0xD1B54A32D192ED03))
    sig = p["psf_sigma"]
    signal = np.zeros((H, W), dtype=np.float64)
    stars = []
    kind = p["kind"]
    cat_sha = None

    if kind in ("sky", "few", "overexposed"):
        cat = load_catalog(gaia_path, p["epoch"])
        cat_sha = cat["sha256"]
        idx, xs, ys = project(cat, R, f, W, H, p["mag_limit"], p["parity_flip"], 6 * sig)
        if kind == "few":
            inside = (np.abs(xs) <= hw) & (np.abs(ys) <= hh)
            pick = np.nonzero(inside)[0][: int(p["few_n"])]
            idx, xs, ys = idx[pick], xs[pick], ys[pick]
        for i, x, y in zip(idx, xs, ys):
            g = float(cat["mag"][i])
            flux = p["F0"] * 10.0 ** (-0.4 * (g - p["G0"]))
            add_psf(signal, x + hw, y + hh, flux, sig)
            if abs(x) <= hw and abs(y) <= hh:
                stars.append(dict(id=int(cat["id"][i]), x=float(x), y=float(y), G=g, flux=flux))
    elif kind == "dots":
        for _ in range(int(p["n_dots"])):
            x = (scene.unit_f64() * 2.0 - 1.0) * hw
            y = (scene.unit_f64() * 2.0 - 1.0) * hh
            g = 5.0 + 4.0 * scene.unit_f64()
            flux = p["F0"] * 10.0 ** (-0.4 * (g - p["G0"]))
            add_psf(signal, x + hw, y + hh, flux, sig)
            stars.append(dict(id=None, x=x, y=y, G=g, flux=flux))
    elif kind != "noise":
        sys.exit(f"unknown kind {kind}")

    if p["trail"]:
        x0, y0, x1, y1, epp = p["trail"]
        L = math.hypot(x1 - x0, y1 - y0)
        n = max(int(L / 0.5), 1)
        for k in range(n + 1):
            t = k / n
            add_psf(signal, x0 + t * (x1 - x0) + hw, y0 + t * (y1 - y0) + hh, epp * 0.5, sig)

    cols = np.arange(W, dtype=np.float64) - hw
    rows = np.arange(H, dtype=np.float64) - hh
    sky = p["bg"] + p["grad_x"] * cols[None, :] + p["grad_y"] * rows[:, None]
    lam = signal + sky
    if p["vignette"]:
        r2 = (cols[None, :] ** 2 + rows[:, None] ** 2) / (hw * hw + hh * hh)
        lam = lam * (1.0 - p["vignette"] * r2)
    lam = np.maximum(lam, 0.0)

    lanes = LaneRng(p["seed"], W * H)
    lamf = lam.ravel()
    u0 = lanes.unit_f64()
    zp = lanes.gauss()
    zr = lanes.gauss()
    small = lamf < 50.0
    # Poisson by inversion (lambda < 50)
    ls = lamf[small]
    us = u0[small]
    k = np.zeros(ls.shape, dtype=np.float64)
    pk = np.exp(-ls)
    cdf = pk.copy()
    active = us > cdf
    it = 0
    while active.any() and it < 400:
        it += 1
        k = np.where(active, k + 1.0, k)
        pk = np.where(active, pk * ls / np.maximum(k, 1.0), pk)
        cdf = np.where(active, cdf + pk, cdf)
        active = active & (us > cdf)
    e = np.empty_like(lamf)
    e[small] = k
    lb = lamf[~small]
    e[~small] = np.maximum(round_half_away(lb + np.sqrt(lb) * zp[~small]), 0.0)
    dn = e / p["gain"] + p["bias"] + p["read_noise"] * zr
    img = np.clip(round_half_away(dn), 0, 255).astype(np.uint8).reshape(H, W)

    if p["hot_pixels"]:
        for _ in range(int(p["hot_pixels"])):
            c = int(scene.unit_f64() * W)
            r = int(scene.unit_f64() * H)
            img[r, c] = p["hot_value"]

    truth = dict(name=spec["name"], params=p, f_px=f, width=W, height=H,
                 rotation_icrs_to_camera=R.tolist(), quaternion_wxyz=quat_from_matrix(R),
                 boresight_ra_deg=p["ra_deg"], boresight_dec_deg=p["dec_deg"],
                 renderer_roll_deg=p["roll_deg"], parity_flip=bool(p["parity_flip"]),
                 pixel_origin="centre ((W-1)/2,(H-1)/2), +X right, +Y down",
                 noise_rng="per-pixel xorshift64*, state splitmix64(seed+(i+1)*0x9E3779B97F4A7C15)",
                 gaia_sha256=cat_sha, numpy=np.__version__,
                 solvable=kind == "sky", stars=stars)
    return img, truth


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("out_dir")
    ap.add_argument("--set", default="synth20", choices=sorted(SETS))
    ap.add_argument("--only", nargs="*")
    ap.add_argument("--spec")
    ap.add_argument("--gaia", default=DEFAULT_GAIA)
    ap.add_argument("--force", action="store_true")
    a = ap.parse_args()
    specs = [json.loads(a.spec)] if a.spec else SETS[a.set]
    if a.only:
        specs = [s for s in specs if s["name"] in a.only]
    os.makedirs(a.out_dir, exist_ok=True)
    entries = []
    for s in specs:
        png = os.path.join(a.out_dir, s["name"] + ".png")
        tj = os.path.join(a.out_dir, s["name"] + ".truth.json")
        if os.path.exists(png) and not a.force:
            sys.exit(f"{png} exists; pass --force")
        img, truth = render(s, a.gaia)
        Image.fromarray(img).save(png, optimize=False, compress_level=6)
        png_sha = hashlib.sha256(open(png, "rb").read()).hexdigest()
        truth["png_sha256"] = png_sha
        truth["pixel_sha256"] = hashlib.sha256(img.tobytes()).hexdigest()
        with open(tj, "w", encoding="utf-8", newline="\n") as fh:
            json.dump(truth, fh, sort_keys=True, indent=1)
        entries.append(dict(name=s["name"], png=s["name"] + ".png", png_sha256=png_sha,
                            pixel_sha256=truth["pixel_sha256"],
                            truth=s["name"] + ".truth.json", solvable=truth["solvable"],
                            n_truth_stars=len(truth["stars"])))
        print(f"{s['name']}: {len(truth['stars'])} stars, mean {img.mean():.1f} DN")
    if not a.spec and not a.only:
        man = dict(set=a.set, frames=entries, numpy=np.__version__,
                   pillow=PIL.__version__,
                   gaia_sha256=hashlib.sha256(open(a.gaia, "rb").read()).hexdigest())
        with open(os.path.join(a.out_dir, "manifest.json"), "w", encoding="utf-8",
                  newline="\n") as fh:
            json.dump(man, fh, sort_keys=True, indent=1)


if __name__ == "__main__":
    main()
