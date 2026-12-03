"""Oracle centroid extraction over every image dtype the binding accepts.

usage: extract_dtypes.py [--out extract_dtypes.json] [--force]

Builds a few synthetic frames deterministically (integer xorshift32 noise and
integer star profiles, no files, no floating-point transcendental functions),
so the C# test rebuilds identical pixels from the parameters stored in the
golden. Each frame's integer field V (0..50000) becomes:

  u8   : V * 255 // 50000
  u16  : V
  i16  : V - 20000                         (negative values)
  f32  : float32(V) / float32(3)
  f64  : float64(V) / 3.0 + (x % 7) * 2^-40 (not representable in f32)
  rgb8 / rgba8   : integer channels around u8, grey by the image crate's
                   to_luma8 of image 0.25.10 (tetra3 0.14.0's lockfile):
                   channels * (1/255) in f32, luma = ((0 + r*kr) + g*kg) + b*kb
                   in f32 (x86-64: no FMA) with moxcms's BT.709/D65 weights,
                   then (luma * 255).round() half away from zero
  rgb16 / rgba16 : u16 channels, grey 0.2126 r + 0.7152 g + 0.0722 b in f32
  rgb32f / rgba32f : f32 channels, the same f32 formula

The binding takes 2-D greyscale arrays only (u8, u16, i16, f32, f64, each
converted with `as f32`). The colour arms are not covered by the binding: the
script converts them to grey in numpy with tetra3's `to_grayscale_f32_into`
rules (the crate's `image` feature, not built into the wheel) and runs the
binding on that f32 grey. The golden records each input array's sha256
(C-contiguous little-endian bytes) and the grey's, so the C# side checks it
rebuilt the same pixels and the same grey before comparing centroids.

Per centroid the golden stores f32 bit strings [x, y, brightness, cxx, cxy, cyy]
as extract.py does.
"""
import argparse, hashlib, os, sys

import numpy as np

sys.path.insert(0, os.path.dirname(__file__))
import _common as C  # noqa: E402
import tetra3rs  # noqa: E402

VMAX = 50000

FRAMES = [
    dict(name="f160x120", width=160, height=120, seed=0x1234567, stars=14),
    dict(name="f203x97", width=203, height=97, seed=0x0BADF00D, stars=10),
    dict(name="f256x192", width=256, height=192, seed=0x2468ACE, stars=22),
]

ARMS = {
    "local64": ("extract_centroids", dict(
        sigma_threshold=5.0, min_pixels=3, max_pixels=10000, max_centroids=None,
        local_bg_block_size=64, max_elongation=3.0, matched_filter_sigma=1.5,
        max_sharpness=0.9, saturation_level=None, deblend="off", border_margin=0,
        threads=1)),
    "global_unf": ("extract_centroids", dict(
        sigma_threshold=5.0, min_pixels=3, max_pixels=10000, max_centroids=None,
        local_bg_block_size=None, max_elongation=3.0, matched_filter_sigma=None,
        max_sharpness=0.9, saturation_level=None, deblend="off", border_margin=0,
        threads=1)),
    "fast": ("extract_centroids_fast", dict(
        sigma_threshold=5.0, bg_grid=32, min_pixels=2, threads=1)),
}

GREY = ["u8", "u16", "i16", "f32", "f64"]
COLOUR = ["rgb8", "rgba8", "rgb16", "rgba16", "rgb32f", "rgba32f"]


class XorShift32:
    """Marsaglia xorshift32 (13, 17, 5) on a non-zero 32-bit state."""

    def __init__(self, seed):
        self.s = (seed & 0xFFFFFFFF) or 1

    def next(self):
        s = self.s
        s ^= (s << 13) & 0xFFFFFFFF
        s ^= s >> 17
        s ^= (s << 5) & 0xFFFFFFFF
        self.s = s
        return s


def field(fr):
    """The integer field V[y][x] in [0, VMAX], row-major."""
    w, h = fr["width"], fr["height"]
    rng = XorShift32(fr["seed"])
    v = [[0] * w for _ in range(h)]
    # Background: 2000 + horizontal gradient + uniform noise 0..399.
    for y in range(h):
        for x in range(w):
            v[y][x] = 2000 + (x * 600) // w + rng.next() % 400
    # Stars: centre in quarter pixels, amplitude 3000..42999; profile
    # A * 4096 // (4096 + d2 * d2) with d2 in 1/16 px^2 (FWHM about 4 px).
    for _ in range(fr["stars"]):
        cx4 = 24 + rng.next() % (4 * w - 48)
        cy4 = 24 + rng.next() % (4 * h - 48)
        amp = 3000 + rng.next() % 40000
        for y in range(h):
            dy = 4 * y - cy4
            if abs(dy) > 64:
                continue
            for x in range(w):
                dx = 4 * x - cx4
                if abs(dx) > 64:
                    continue
                d2 = dx * dx + dy * dy
                v[y][x] += amp * 4096 // (4096 + d2 * d2)
    # One hot pixel.
    hx, hy = rng.next() % w, rng.next() % h
    v[hy][hx] += 30000
    return np.array([[min(p, VMAX) for p in row] for row in v], dtype=np.int64)


def arrays(V):
    """Every input array (name -> numpy array) and the grey f32 the extractor sees."""
    h, w = V.shape
    xs = np.arange(w, dtype=np.int64)[None, :].repeat(h, 0)
    ys = np.arange(h, dtype=np.int64)[:, None].repeat(w, 1)
    v8 = V * 255 // VMAX
    out = {}
    out["u8"] = v8.astype(np.uint8)
    out["u16"] = V.astype(np.uint16)
    out["i16"] = (V - 20000).astype(np.int16)
    out["f32"] = V.astype(np.float32) / np.float32(3)
    out["f64"] = V.astype(np.float64) / 3.0 + (xs % 7).astype(np.float64) * 2.0 ** -40

    r8 = np.clip(v8 + xs % 5, 0, 255)
    g8 = v8
    b8 = np.clip(v8 - ys % 3, 0, 255)
    a8 = (xs * 7 + ys) & 255
    out["rgb8"] = np.stack([r8, g8, b8], axis=-1).astype(np.uint8)
    out["rgba8"] = np.stack([r8, g8, b8, a8], axis=-1).astype(np.uint8)

    r16 = V
    g16 = np.minimum(V + xs % 11, 65535)
    b16 = V ^ (ys & 15)
    a16 = (xs * 131 + ys * 7) & 0xFFFF
    out["rgb16"] = np.stack([r16, g16, b16], axis=-1).astype(np.uint16)
    out["rgba16"] = np.stack([r16, g16, b16, a16], axis=-1).astype(np.uint16)

    vf = V.astype(np.float32)
    rf = vf / np.float32(3)
    gf = vf / np.float32(5)
    bf = vf / np.float32(7)
    af = (xs % 13).astype(np.float32)
    out["rgb32f"] = np.stack([rf, gf, bf], axis=-1).astype(np.float32)
    out["rgba32f"] = np.stack([rf, gf, bf, af], axis=-1).astype(np.float32)

    grey = {k: out[k] for k in GREY}  # the binding converts these itself
    for k in COLOUR:
        a = out[k]
        if a.dtype == np.uint8:
            grey[k] = luma8(a).astype(np.float32)
        else:
            # tetra3 to_grayscale_f32_into for Rgb16/Rgba16/Rgb32F/Rgba32F: f32, left to right.
            c = a.astype(np.float32)
            grey[k] = ((np.float32(0.2126) * c[..., 0] + np.float32(0.7152) * c[..., 1])
                       + np.float32(0.0722) * c[..., 2]).astype(np.float32)
    return out, grey


def luminance_coefficients():
    """moxcms 0.8.1 ColorPrimaries::BT_709.transform_to_xyz(D65).v[1] (image 0.25.10
    CicpRgb::derived_luminance), step for step in f32 / f64."""
    f = np.float32
    one = f(1.0)
    rx, ry = f(0.64), f(0.33)
    gx, gy = f(0.30), f(0.60)
    bx, by = f(0.15), f(0.06)
    rz, gz, bz = one - rx - ry, one - gx - gy, one - bx - by
    wx, wy = float(f(0.31272)), float(f(0.32903))  # f32 widened to f64 (to_xyyb)
    rec = 1.0 / wy * 1.0
    w = [f(wx * rec), f(1.0), f((1.0 - wx - wy) * rec)]
    a, b, c, d, e, g_, h, i = rx, gx, bx, ry, gy, rz, gz, bz
    ff = by
    j = a * e * i + b * ff * g_ + c * d * h - c * e * g_ - b * d * i - a * ff * h
    det = one / j
    inv = [[(e * i - ff * h) * det, (c * h - b * i) * det, (b * ff - c * e) * det],
           [(ff * g_ - d * i) * det, (a * i - c * g_) * det, (c * d - a * ff) * det],
           [(d * h - e * g_) * det, (b * g_ - a * h) * det, (a * e - b * d) * det]]
    sx = inv[0][1] * w[1] + inv[0][2] * w[2] + inv[0][0] * w[0]
    sy = inv[1][0] * w[0] + inv[1][1] * w[1] + inv[1][2] * w[2]
    sz = inv[2][0] * w[0] + inv[2][1] * w[1] + inv[2][2] * w[2]
    out = (d * sx, e * sy, ff * sz)
    assert all(isinstance(v, np.float32) for v in out)
    return out


KR, KG, KB = luminance_coefficients()


def luma8(a):
    """image 0.25.10 to_luma8 for Rgb8 / Rgba8 (alpha dropped), x86-64 (no FMA)."""
    rec = np.float32(1.0) / np.float32(255.0)
    c = a[..., :3].astype(np.float32) * rec
    luma = np.float32(0.0) + c[..., 0] * KR
    luma = luma + c[..., 1] * KG
    luma = luma + c[..., 2] * KB
    v = (luma * np.float32(255.0)).astype(np.float32)
    fl = np.floor(v)
    r = fl + (v - fl >= np.float32(0.5)).astype(np.float32)  # round half away from zero (v >= 0)
    return np.clip(r, 0, 255).astype(np.uint8)


def sha(a):
    return hashlib.sha256(np.ascontiguousarray(a).astype(a.dtype.newbyteorder("<")).tobytes()).hexdigest()


def centroid_bits(c):
    b = c.brightness
    row = [C.f32_bits(c.x), C.f32_bits(c.y), None if b is None else C.f32_bits(b)]
    cov = c.cov
    if cov is None:
        row += [None, None, None]
    else:
        cov = np.asarray(cov, dtype=np.float64)
        row += [C.f32_bits(float(cov[0, 0])), C.f32_bits(float(cov[0, 1])),
                C.f32_bits(float(cov[1, 1]))]
    return row


def scalar(v):
    return dict(v=float(v), f32=C.f32_bits(float(v)))


def dump_result(r):
    return dict(background_mean=scalar(r.background_mean),
                background_sigma=scalar(r.background_sigma),
                threshold=scalar(r.threshold), num_blobs_raw=int(r.num_blobs_raw),
                n=len(r.centroids), centroids=[centroid_bits(c) for c in r.centroids])


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--out", default="extract_dtypes.json")
    ap.add_argument("--force", action="store_true")
    a = ap.parse_args()
    C.check_machine()
    # The f32 literals of the colour formula, as Rust parses them.
    consts = {k: C.f32_bits(float(np.float32(k))) for k in ("0.2126", "0.7152", "0.0722")}
    luma8_coefficients = [C.f32_bits(float(v)) for v in (KR, KG, KB)]
    print("luma8 coefficients", [float(v) for v in (KR, KG, KB)], luma8_coefficients)
    frames = []
    for fr in FRAMES:
        V = field(fr)
        arrs, grey = arrays(V)
        entry = dict(fr, field_sha256=sha(V), inputs={}, arms={})
        for kind in GREY + COLOUR:
            entry["inputs"][kind] = dict(dtype=str(arrs[kind].dtype), shape=list(arrs[kind].shape),
                                         sha256=sha(arrs[kind]), grey_sha256=sha(grey[kind].astype(np.float32)))
        for arm, (fn, kw) in ARMS.items():
            res = {}
            for kind in GREY + COLOUR:
                img = arrs[kind] if kind in GREY else grey[kind]
                r = getattr(tetra3rs, fn)(img, **kw)
                assert r.image_width == fr["width"] and r.image_height == fr["height"]
                res[kind] = dump_result(r)
            entry["arms"][arm] = res
            print(f"{fr['name']:10s} {arm:10s} " + " ".join(f"{k}={res[k]['n']}" for k in GREY + COLOUR))
        frames.append(entry)
    golden = dict(provenance=C.provenance({}), vmax=VMAX, colour_constants=consts, luma8_coefficients=luma8_coefficients, image_crate="0.25.10",
                  arms={k: dict(function=fn, kwargs=kw) for k, (fn, kw) in ARMS.items()},
                  frames=frames)
    C.write_golden(a.out, golden, force=a.force)


if __name__ == "__main__":
    main()
