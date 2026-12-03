"""Oracle for the lens-distortion models and the CameraModel postcard bytes.

usage: distortion.py [--out distortion.json] [--force]

Records, bit for bit (f64 as hex):
  * models: radial (pure, tangential, off-centre, pincushion) and polynomial (orders 2..6,
    seeded coefficients) -> distort / undistort over a point grid that reaches past the
    image corners;
  * cameras: each model inside a CameraModel (with CRPIX and parity variants) ->
    pixel_to_tanplane over the pixel grid and tanplane_to_pixel over the resulting tangent-plane
    points;
  * centroids: Centroid.distort / Centroid.undistort (f32 results) for a few positions;
  * bytes: the postcard bytes of a camera model with no distortion, radial and polynomial
    distortion (pickle bytes == save_to_file bytes, checked), and what the binding says when it
    decodes damaged bytes.
Needs no input data.
"""
import argparse, os, sys, tempfile

import numpy as np

sys.path.insert(0, os.path.dirname(__file__))
import _common as C  # noqa: E402
import tetra3rs  # noqa: E402

W, H = 1280, 720
FOCAL = 4200.0


def grid():
    xs = np.linspace(-900.0, 900.0, 13)
    ys = np.linspace(-560.0, 560.0, 9)
    pts = [(float(x), float(y)) for y in ys for x in xs]
    pts += [(0.0, 0.0), (0.25, -0.75), (640.0, 360.0), (-640.0, 360.0), (1500.0, -1200.0)]
    return pts


def poly_model(order, seed):
    rng = np.random.default_rng(seed)
    n = (order + 1) * (order + 2) // 2
    a = rng.normal(0.0, 1.0, n)
    b = rng.normal(0.0, 1.0, n)
    # scale the terms by order: ~1e-3 at order 0-1, falling with the order
    k = 0
    for s in range(order + 1):
        for _ in range(s + 1):
            f = 2e-3 / (1 + s * s)
            a[k] *= f
            b[k] *= f
            k += 1
    return tetra3rs.PolynomialDistortion(order, W / 2.0, a.tolist(), b.tolist())


def models():
    out = [
        ("radial_k1", tetra3rs.RadialDistortion(k1=-7e-9)),
        ("radial_k123", tetra3rs.RadialDistortion(k1=-7e-9, k2=2e-15, k3=-1e-21)),
        ("radial_tangential", tetra3rs.RadialDistortion(k1=-7e-9, k2=2e-15, p1=5e-7, p2=-3e-7)),
        ("radial_offcenter", tetra3rs.RadialDistortion(k1=-5e-9, k2=1e-15, p1=1e-7, p2=-2e-7,
                                                       center=(-1100.0, -1080.0))),
        ("radial_pincushion", tetra3rs.RadialDistortion(k1=4e-8, k2=-3e-15)),
    ]
    for order, seed in ((2, 11), (3, 12), (4, 13), (5, 14), (6, 15)):
        out.append((f"poly{order}", poly_model(order, seed)))
    return out


def model_dump(m):
    if isinstance(m, tetra3rs.RadialDistortion):
        return dict(kind="radial", k=[C.f64_bits(v) for v in (m.k1, m.k2, m.k3, m.p1, m.p2)],
                    center=[C.f64_bits(v) for v in m.center])
    return dict(kind="polynomial", order=m.order, scale=C.f64_bits(m.scale),
                a=[C.f64_bits(v) for v in m.a_coeffs], b=[C.f64_bits(v) for v in m.b_coeffs])


def pair(p):
    return [C.f64_bits(p[0]), C.f64_bits(p[1])]


def cam_bytes(cam):
    b = cam.__reduce__()[1][0]
    with tempfile.TemporaryDirectory() as d:
        path = os.path.join(d, "cam.bin")
        cam.save_to_file(path)
        fb = open(path, "rb").read()
        loaded = tetra3rs.CameraModel.load_from_file(path)
    if fb != b:
        sys.exit("save_to_file bytes differ from the pickle bytes")
    if loaded.__reduce__()[1][0] != b:
        sys.exit("load_from_file did not round-trip")
    return b


def decode_error(b):
    try:
        tetra3rs.CameraModel._from_pickle_bytes(bytes(b))
        return None
    except Exception as e:  # noqa: BLE001
        return f"{type(e).__name__}: {e}"


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--out", default="distortion.json")
    ap.add_argument("--force", action="store_true")
    a = ap.parse_args()
    C.check_machine()
    pts = grid()
    ms = models()

    model_rows = []
    for name, m in ms:
        model_rows.append(dict(name=name, model=model_dump(m),
                               distort=[pair(m.distort(x, y)) for x, y in pts],
                               undistort=[pair(m.undistort(x, y)) for x, y in pts]))

    cam_rows = []
    variants = [("plain", [0.0, 0.0], False), ("crpix", [3.25, -7.5], False), ("crpix_parity", [-2.0, 1.5], True)]
    for name, m in [("none", None)] + ms:
        for vname, crpix, parity in variants:
            cam = tetra3rs.CameraModel(FOCAL, W, H, crpix=crpix, parity_flip=parity, distortion=m)
            tan = [cam.pixel_to_tanplane(x, y) for x, y in pts]
            back = [cam.tanplane_to_pixel(xi, eta) for xi, eta in tan]
            cam_rows.append(dict(model=name, variant=vname, crpix=crpix, parity_flip=parity,
                                 pixel_to_tanplane=[pair(t) for t in tan],
                                 tanplane_to_pixel=[pair(p) for p in back]))

    cents = [(0.0, 0.0, 1.0), (412.25, -300.5, 7.0), (-640.0, 359.75, None), (1000.0, 1000.0, 2.5)]
    cent_rows = []
    for name, m in ms:
        for x, y, br in cents:
            c = tetra3rs.Centroid(x, y, br)
            d, u = c.distort(m), c.undistort(m)
            cent_rows.append(dict(model=name, x=C.f32_bits(x), y=C.f32_bits(y),
                                  distort=[C.f32_bits(d.x), C.f32_bits(d.y)],
                                  undistort=[C.f32_bits(u.x), C.f32_bits(u.y)]))

    byte_rows = []
    by_name = dict(ms)
    for name, m, crpix, parity in [("none", None, [0.0, 0.0], False),
                                   ("radial", by_name["radial_offcenter"], [1.5, -2.25], True),
                                   ("polynomial", by_name["poly4"], [-3.0, 4.0], False)]:
        cam = tetra3rs.CameraModel(FOCAL, W, H, crpix=crpix, parity_flip=parity, distortion=m)
        byte_rows.append(dict(name=name, model=None if m is None else model_dump(m),
                              focal_length_px=C.f64_bits(FOCAL), image_width=W, image_height=H,
                              crpix=[C.f64_bits(v) for v in crpix], parity_flip=parity,
                              hex=cam_bytes(cam).hex()))

    radial = bytes.fromhex(byte_rows[1]["hex"])
    poly = bytearray.fromhex(byte_rows[2]["hex"])
    bad_bool = bytearray(radial)
    bad_bool[8 + 2 + 2 + 16] = 2
    bad_variant = bytearray(radial)
    bad_variant[8 + 2 + 2 + 16 + 1] = 3
    zero_focal = bytearray(radial)
    zero_focal[0:8] = bytes(8)
    long_vec = bytearray(poly)
    long_vec[8 + 2 + 2 + 16 + 1 + 1 + 1 + 8] = 0x7F
    damaged = [("short", radial[:-8]), ("bad_bool", bad_bool), ("bad_variant", bad_variant),
               ("zero_focal", zero_focal), ("long_vec", long_vec),
               ("trailing", radial + b"\xff")]
    errors = [dict(name=n, hex=bytes(b).hex(), error=decode_error(b)) for n, b in damaged]

    golden = dict(schema="distortion/1", provenance=C.provenance({}),
                  image=[W, H], focal_length_px=C.f64_bits(FOCAL),
                  points=[pair(p) for p in pts], models=model_rows, cameras=cam_rows,
                  centroids=cent_rows, camera_bytes=byte_rows, decode_errors=errors)
    C.write_golden(a.out, golden, a.force)


if __name__ == "__main__":
    main()
