"""Golden for star_from_gaia (src/star.rs) + load_gaia_binary (catalogs/gaia.rs).

usage: gaia_stars.py [--epoch 2026.0] [--force]

Replicates, record by record, the crate's casts: file f64 degrees -> f32
(loader) -> f64 -> * (pi/180) -> proper motion in f64 (skipped when
|cos dec| <= 0.05) -> f32 radians. cos is math.cos (the platform CRT, as
Rust's f64::cos). Two samples over the *finite* records (the ones the loader
keeps), in file order:
  first  : the first 2000
  spaced : 2000 evenly spaced, k = floor(i*(n-1)/1999), i = 0..1999
Each row: [raw_file_index, source_id, ra_f64_bits, dec_f64_bits, mag_f32_bits,
pmra_f32_bits, pmdec_f32_bits, out_ra_rad_f32_bits, out_dec_rad_f32_bits,
pole_branch(0/1)]. Inputs are stored as bits so the C# test needs no catalog
file. Cross-checked against the oracle (db.get_star_by_id on band-g8.0) for
sampled stars present in that database.
"""
import argparse, math, os, struct, sys

import numpy as np

sys.path.insert(0, os.path.dirname(__file__))
import _common as C  # noqa: E402

N = 2000


def row(rec, raw_i, epoch):
    r = rec[raw_i]
    ra32, dec32, pole = C.star_from_gaia(float(r["ra"]), float(r["dec"]),
                                         np.float32(r["pmra"]), np.float32(r["pmdec"]), epoch)
    return [int(raw_i), int(r["id"]), C.f64_bits(r["ra"]), C.f64_bits(r["dec"]),
            C.f32_bits(r["mag"]), C.f32_bits(r["pmra"]), C.f32_bits(r["pmdec"]),
            C.f32_bits(ra32), C.f32_bits(dec32), int(pole)]


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--epoch", type=float, default=2026.0)
    ap.add_argument("--db", default=os.path.join(C.REPO, "data", "db", "band-g8.0.t3db"))
    ap.add_argument("--out", default="gaia_stars.json")
    ap.add_argument("--force", action="store_true")
    a = ap.parse_args()
    C.check_machine()
    C.check_gaia()
    rec, finite = C.read_gaia_raw()
    n = len(finite)
    first = [row(rec, int(finite[i]), a.epoch) for i in range(N)]
    spaced_k = [(i * (n - 1)) // (N - 1) for i in range(N)]
    spaced = [row(rec, int(finite[k]), a.epoch) for k in spaced_k]

    # cross-check with the oracle database (stars it kept, epoch must match)
    import tetra3rs
    db = tetra3rs.SolverDatabase.load_from_file(a.db)
    if float(db.parameters.get("epoch_proper_motion_year", a.epoch)) != a.epoch:
        print("warning: db epoch differs; cross-check skipped")
    # The binding reports CatalogStar.ra_deg/dec_deg as f32 rad * f32 to_degrees
    # constant (Rust f32::to_degrees), so the comparison is exact.
    k32 = np.float32(57.2957795130823208767981548141051703)
    h2f = lambda h: np.float32(struct.unpack(">f", bytes.fromhex(h))[0])
    checked = mismatched = 0
    for rw in first + spaced:
        s = db.get_star_by_id(rw[1])
        if s is None:
            continue
        ra_deg = float(h2f(rw[7]) * k32)
        dec_deg = float(h2f(rw[8]) * k32)
        if not (s.ra_deg in (ra_deg, ra_deg % 360.0) and s.dec_deg == dec_deg):
            mismatched += 1
            print(f"mismatch id {rw[1]}: oracle ({s.ra_deg!r},{s.dec_deg!r}) ours ({ra_deg!r},{dec_deg!r})")
        checked += 1
    print(f"oracle cross-check: {checked} stars, {mismatched} mismatches (exact)")
    if checked == 0 or mismatched:
        sys.exit("oracle cross-check failed")

    poles = sum(r[9] for r in first + spaced)
    golden = dict(
        schema="gaia_stars/1",
        provenance=C.provenance({"gaia": C.GAIA_PATH, "db_crosscheck": a.db}),
        epoch_year=a.epoch, num_records_header=int(len(rec)), num_finite=int(n),
        row=["raw_index", "source_id", "ra_deg_f64", "dec_deg_f64", "mag_f32", "pmra_f32",
             "pmdec_f32", "out_ra_rad_f32", "out_dec_rad_f32", "pole_branch"],
        bits="big-endian hex (struct.pack('>f') / '>d')",
        oracle_crosscheck=dict(stars=checked, mismatches=mismatched, rule="bit-exact: CatalogStar deg == f32(rad)*f32(180/pi)"),
        pole_branch_rows=poles, first=first, spaced=spaced)
    C.write_golden(a.out, golden, a.force)


if __name__ == "__main__":
    main()
