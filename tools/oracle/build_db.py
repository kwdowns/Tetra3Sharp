"""Build an oracle tetra3rs database (dev only) for the C# gates (TETRA3_ORACLE_DB_DIR).

usage: build_db.py <gaia.bin> <out.t3db> <mag_limit> [max_fov] [min_fov]
Writes <out>.json with build parameters, counts, timings and provenance.
"""
import hashlib, json, os, platform, sys, time
import tetra3rs

gaia, out, mag = sys.argv[1], sys.argv[2], float(sys.argv[3])
max_fov = float(sys.argv[4]) if len(sys.argv) > 4 else 9.5
min_fov = float(sys.argv[5]) if len(sys.argv) > 5 else 7.8
sha = hashlib.sha256(open(gaia, "rb").read()).hexdigest()
params = dict(max_fov_deg=max_fov, min_fov_deg=min_fov, star_max_magnitude=mag,
              epoch_proper_motion_year=2026.0)
t0 = time.perf_counter()
db = tetra3rs.SolverDatabase.generate_from_gaia(catalog_path=gaia, **params)
t1 = time.perf_counter()
db.save_to_file(out)
meta = dict(params=params, gaia_sha256=sha, build_s=round(t1 - t0, 2),
            num_stars=db.num_stars, num_patterns=db.num_patterns,
            file_bytes=os.path.getsize(out),
            tetra3rs_version=tetra3rs.__version__,
            tetra3rs_git=getattr(tetra3rs, "__git_hash__", None),
            machine=platform.machine(), os=platform.platform())
json.dump(meta, open(out + ".json", "w"), indent=1)
print(json.dumps(meta))
