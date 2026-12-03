"""Golden for the catalog cone query (StarCatalog::query_indices, src/starcatalog.rs).

usage: cone.py [--db data/db/band-g8.0.t3db] [--n 500] [--seed 20261126]
               [--out cone.json] [--force]

Runs db.cone_search(ra_deg, dec_deg, radius_deg) on the oracle database for
a deterministic cone set and records, per cone, the returned stars both as
indices into the database star list (db.get_star(i) order, brightness
order) and as catalog ids. The id -> index map is built from get_star over
the whole database (ids must be unique; checked).

Cone set (all centre/radius values are rounded to f32 first, so the decimal
in the golden is exactly the f32 the C# side passes; their f32 bits are
stored too):
  fixed  : poles (dec +-90 and +-89.x), RA wrap (ra 0, 0.05, 359.95, 359.99,
           a cone straddling 0/360 at several decs), equator, and radius
           extremes 0.5 and 6.0;
  random : the rest from numpy default_rng(seed), uniform on the sphere
           (ra = U[0,360), dec = asin(U[-1,1])), radius = U[0.5, 6.0].
Per cone: [ra_deg, dec_deg, radius_deg, ra_f32, dec_f32, radius_f32,
indices (ascending), ids (same order as indices), edge]. `edge` lists the
indices (returned or not) whose f64 dot product with the centre, from the
binding's ra_deg/dec_deg, is within EDGE_DOT (8 f32 ulps at 1) of
cos(radius): those are f32-rounding-sensitive, so a mismatch on one of them
points at the trig/rounding path rather than the cell walk.

The binding's deg -> rad conversion is not in the vendored crate (python
bindings are not vendored); query_indices takes f32 radians.
"""
import argparse, math, os, sys

import numpy as np

sys.path.insert(0, os.path.dirname(__file__))
import _common as C  # noqa: E402

# The crate tests dot(dir, star) >= cos(radius) in f32; near 1 an f32 ulp is
# 2^-24, so stars whose f64 dot is within 8 ulps of cos(radius) are edge.
EDGE_DOT = 8 * 2.0 ** -24


def f32(v):
    return float(np.float32(v))


def fixed_cones():
    c = []
    for dec in (90.0, -90.0):
        for r in (0.5, 3.0, 6.0):
            c.append((0.0, dec, r))
    c += [(123.4, 89.7, 1.0), (271.0, 89.2, 2.5), (45.0, -89.6, 4.0), (300.0, -88.9, 6.0)]
    for ra in (0.0, 0.05, 359.95, 359.99, 0.3, 359.7):
        for dec in (0.0, 35.0, -62.0):
            c.append((ra, dec, 2.0))
    c += [(180.0, 0.0, 0.5), (90.0, 0.0, 6.0), (0.0, 0.0, 6.0), (359.0, 80.0, 6.0)]
    return c


def uvec(ra_rad, dec_rad):
    return np.stack([np.cos(dec_rad) * np.cos(ra_rad), np.cos(dec_rad) * np.sin(ra_rad),
                     np.sin(dec_rad)], axis=-1)


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--db", default=os.path.join(C.REPO, "data", "db", "band-g8.0.t3db"))
    ap.add_argument("--n", type=int, default=500)
    ap.add_argument("--seed", type=int, default=20261126)
    ap.add_argument("--out", default="cone.json")
    ap.add_argument("--force", action="store_true")
    a = ap.parse_args()
    C.check_machine()

    import tetra3rs
    db = tetra3rs.SolverDatabase.load_from_file(a.db)
    n_stars = db.num_stars
    stars = [db.get_star(i) for i in range(n_stars)]
    id_to_idx = {}
    for i, s in enumerate(stars):
        if s.id in id_to_idx:
            sys.exit(f"duplicate catalog id {s.id} at {id_to_idx[s.id]} and {i}")
        id_to_idx[s.id] = i
    suv = uvec(np.radians(np.array([float(s.ra_deg) for s in stars], dtype=np.float64)),
               np.radians(np.array([float(s.dec_deg) for s in stars], dtype=np.float64)))

    cones = fixed_cones()
    rng = np.random.default_rng(a.seed)
    while len(cones) < a.n:
        ra = rng.uniform(0.0, 360.0)
        dec = math.degrees(math.asin(rng.uniform(-1.0, 1.0)))
        r = rng.uniform(0.5, 6.0)
        cones.append((ra, dec, r))
    cones = cones[:a.n]

    rows, total = [], 0
    for ra, dec, r in cones:
        ra, dec, r = f32(ra), f32(dec), f32(r)
        if ra >= 360.0:
            ra = 0.0
        res = db.cone_search(ra, dec, r)
        ids = [int(s.id) for s in res]
        idx = [id_to_idx[i] for i in ids]
        if idx != sorted(idx):
            sys.exit(f"cone {ra},{dec},{r}: binding order is not ascending index")
        # edge set: brute force over the catalog in f64
        dot = suv @ uvec(math.radians(ra), math.radians(dec))
        edge = [int(j) for j in np.nonzero(np.abs(dot - math.cos(math.radians(r)))
                                           <= EDGE_DOT)[0]]
        total += len(idx)
        rows.append([ra, dec, r, C.f32_bits(ra), C.f32_bits(dec), C.f32_bits(r),
                     idx, ids, edge])

    golden = dict(
        description="db.cone_search per cone: [ra_deg, dec_deg, radius_deg, ra_f32, "
                    "dec_f32, radius_f32, indices(asc), ids, edge]",
        columns=["ra_deg", "dec_deg", "radius_deg", "ra_f32", "dec_f32", "radius_f32",
                 "indices", "ids", "edge"],
        db_num_stars=n_stars, seed=a.seed, n=len(rows), edge_dot=EDGE_DOT,
        total_returned=total, cones=rows,
        provenance=C.provenance({"db": a.db}))
    C.write_golden(a.out, golden, force=a.force)
    print(f"cones={len(rows)} total_returned={total} "
          f"edge_cones={sum(1 for x in rows if x[8])}")


if __name__ == "__main__":
    main()
