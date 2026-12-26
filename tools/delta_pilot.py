"""
Stage 3 (P2): Lossless Base + 32x32 Tile RGBA Delta Pilot (Grenadia_Stand_ 20 portraits)
& image/09_boss Resolution/Storage Audit.

Meets A02 acceptance criteria:
  - Fixed base portrait per pose (independent of previous frame -> random access for forward,
    reverse, jump, and fast-forward!).
  - Full RGBA stored for every changed 32x32 tile (including transparent erase pixels).
  - High-change poses kept as full frames.
  - Bit-exact verification (0 pixel diff across all 4 RGBA channels) for every portrait in
    forward, reverse, and random order.
  - Reports raw RGBA reduction, LZ4-compressed reduction (base + deltas + index),
    and per-frame CPU reconstruction latency, checking the >= 40% threshold.
"""
import csv
import json
import random
import struct
import sys
import time
from pathlib import Path

ROOT = Path(r'G:\game\GOS2 improve')
sys.path.insert(0, str(ROOT / 'audit' / 'lib'))

import lz4.block
import numpy as np

RESS_UNPACKED = Path(r'G:\game\Guns of Succubus 2\Guns_of_Succubus2_Data\data.unity3d_unpacked\resources.assets.resS')
TEX_CSV = ROOT / 'plan' / 'data' / 'textures.csv'
OUT_DIR = ROOT / 'bench'
OUT_DELTA_BIN = OUT_DIR / 'grenadia_stand_pilot.gdelta'
OUT_REPORT = OUT_DIR / 'stage3_delta_pilot_report.json'

TILE = 32
FULL_FRAME_THRESHOLD = 0.55  # If >55% tiles differ from base, keep as full frame


def load_textures():
    with TEX_CSV.open(encoding='utf-8-sig') as f:
        return list(csv.DictReader(f))


def read_rgba32(fd, offset, w, h):
    fd.seek(offset)
    buf = fd.read(w * h * 4)
    return np.frombuffer(buf, dtype='<u4').reshape(h, w).copy()


def encode_delta(base_img, target_img):
    """Return list of (ty, tx, tile_bytes) for all 32x32 tiles where ANY RGBA channel differs."""
    h, w = target_img.shape
    diff = (target_img != base_img)
    tiles = []
    for ty in range(0, h, TILE):
        th = min(TILE, h - ty)
        for tx in range(0, w, TILE):
            tw = min(TILE, w - tx)
            if diff[ty:ty + th, tx:tx + tw].any():
                tile_u4 = target_img[ty:ty + th, tx:tx + tw]
                tiles.append((ty, tx, th, tw, tile_u4.tobytes()))
    total_tiles = ((h + TILE - 1) // TILE) * ((w + TILE - 1) // TILE)
    return tiles, total_tiles


def decode_delta(base_img, entry):
    """Random-access lossless reconstruction from fixed base + tile list."""
    if entry['is_full']:
        raw = lz4.block.decompress(entry['payload'], entry['raw_bytes'])
        return np.frombuffer(raw, dtype='<u4').reshape(entry['h'], entry['w']).copy()
    out = base_img.copy()
    raw = lz4.block.decompress(entry['payload'], entry['raw_bytes'])
    mv = memoryview(raw)
    pos = 0
    for ty, tx, th, tw in entry['coords']:
        nbytes = th * tw * 4
        tile = np.frombuffer(mv[pos:pos + nbytes], dtype='<u4').reshape(th, tw)
        out[ty:ty + th, tx:tx + tw] = tile
        pos += nbytes
    return out


def run_grenadia_pilot(tex_rows):
    grenadia = [
        r for r in tex_rows
        if r['path'].lower().startswith('image/01_scenario/grenadia_stand_')
        and r['fmt'] == 'RGBA32'
        and r['stream'] == 'resources.assets.resS'
    ]
    grenadia.sort(key=lambda r: r['path'].lower())
    assert len(grenadia) > 0, 'No Grenadia_Stand_ portraits found'

    images = {}
    dims = set()
    with RESS_UNPACKED.open('rb') as fd:
        for r in grenadia:
            w, h = int(r['width']), int(r['height'])
            dims.add((w, h))
            images[r['path']] = read_rgba32(fd, int(r['offset']), w, h)

    # Pick fixed base per dimension (first portrait with minimal average changed-tile ratio)
    by_dim = {}
    for r in grenadia:
        by_dim.setdefault((int(r['width']), int(r['height'])), []).append(r)

    entries = []
    base_map = {}
    raw_orig_total = 0
    lz4_orig_total = 0
    raw_delta_total = 0
    lz4_delta_total = 0
    index_overhead_bytes = 0

    for (w, h), items in by_dim.items():
        # Pick medoid base that minimizes total changed tiles across this dimension group
        best_base = items[0]
        best_score = None
        for cand in items:
            c_img = images[cand['path']]
            score = 0
            for other in items:
                if other is cand:
                    continue
                score += int((images[other['path']] != c_img).sum())
            if best_score is None or score < best_score:
                best_score = score
                best_base = cand

        base_path = best_base['path']
        base_img = images[base_path]
        base_raw = base_img.tobytes()
        base_lz4 = lz4.block.compress(base_raw, store_size=False)
        base_map[(w, h)] = (base_path, base_img)

        # Store base once
        raw_delta_total += len(base_raw)
        lz4_delta_total += len(base_lz4)
        index_overhead_bytes += 32

        for r in items:
            p = r['path']
            img = images[p]
            raw_bytes = img.nbytes
            raw_orig_total += raw_bytes
            lz4_orig_total += len(lz4.block.compress(img.tobytes(), store_size=False))

            if p == base_path:
                entries.append({
                    'path': p, 'w': w, 'h': h, 'base': base_path,
                    'is_base': True, 'is_full': True,
                    'raw_bytes': raw_bytes, 'payload': base_lz4,
                    'changed_tiles': 0, 'total_tiles': ((h + TILE - 1) // TILE) * ((w + TILE - 1) // TILE),
                    'coords': [], 'orig_raw': raw_bytes,
                })
                continue

            tiles, total_tiles = encode_delta(base_img, img)
            ratio = len(tiles) / float(total_tiles)
            if ratio > FULL_FRAME_THRESHOLD:
                # High change -> keep as full frame
                comp = lz4.block.compress(img.tobytes(), store_size=False)
                raw_delta_total += raw_bytes
                lz4_delta_total += len(comp)
                index_overhead_bytes += 24
                entries.append({
                    'path': p, 'w': w, 'h': h, 'base': base_path,
                    'is_base': False, 'is_full': True,
                    'raw_bytes': raw_bytes, 'payload': comp,
                    'changed_tiles': len(tiles), 'total_tiles': total_tiles,
                    'coords': [], 'orig_raw': raw_bytes,
                })
            else:
                coords = [(ty, tx, th, tw) for ty, tx, th, tw, _ in tiles]
                concat_raw = b''.join(tb for _, _, _, _, tb in tiles)
                comp = lz4.block.compress(concat_raw, store_size=False)
                raw_delta_total += len(concat_raw)
                lz4_delta_total += len(comp)
                index_overhead_bytes += 24 + len(coords) * 8
                entries.append({
                    'path': p, 'w': w, 'h': h, 'base': base_path,
                    'is_base': False, 'is_full': False,
                    'raw_bytes': len(concat_raw), 'payload': comp,
                    'changed_tiles': len(tiles), 'total_tiles': total_tiles,
                    'coords': coords, 'orig_raw': raw_bytes,
                })

    # Write compact binary .gdelta pilot artifact (base + index + payloads)
    OUT_DIR.mkdir(parents=True, exist_ok=True)
    with OUT_DELTA_BIN.open('wb') as out_f:
        out_f.write(b'GDLT')
        out_f.write(struct.pack('<II', 1, len(entries)))
        for e in entries:
            pb = e['path'].encode('utf-8')
            out_f.write(struct.pack('<HIIBBII', len(pb), e['w'], e['h'],
                                    1 if e['is_base'] else 0,
                                    1 if e['is_full'] else 0,
                                    len(e['coords']), len(e['payload'])))
            out_f.write(pb)
            for ty, tx, th, tw in e['coords']:
                out_f.write(struct.pack('<HHHH', ty, tx, th, tw))
            out_f.write(e['payload'])

    gdelta_file_bytes = OUT_DELTA_BIN.stat().st_size

    # A02 Bit-exact verification: forward, reverse, and random access!
    exact_matches = 0
    mismatches = 0
    recon_times_ms = []

    orders = [
        ('forward', list(range(len(entries)))),
        ('reverse', list(range(len(entries) - 1, -1, -1))),
        ('random', random.Random(20261226).sample(range(len(entries)), len(entries))),
    ]
    for order_name, idxs in orders:
        for idx in idxs:
            e = entries[idx]
            _, base_img = base_map[(e['w'], e['h'])]
            t0 = time.perf_counter()
            recon = decode_delta(base_img, e)
            dt_ms = (time.perf_counter() - t0) * 1000.0
            recon_times_ms.append(dt_ms)
            if np.array_equal(recon, images[e['path']]):
                exact_matches += 1
            else:
                mismatches += 1

    raw_reduction_pct = (1.0 - (raw_delta_total + index_overhead_bytes) / float(raw_orig_total)) * 100.0
    lz4_reduction_pct = (1.0 - gdelta_file_bytes / float(lz4_orig_total)) * 100.0

    return {
        'portrait_count': len(entries),
        'dimensions': [list(d) for d in sorted(dims)],
        'bases_selected': {f'{k[0]}x{k[1]}': v[0] for k, v in base_map.items()},
        'orig_raw_rgba_mib': round(raw_orig_total / 1048576, 3),
        'delta_raw_plus_index_mib': round((raw_delta_total + index_overhead_bytes) / 1048576, 3),
        'raw_reduction_pct': round(raw_reduction_pct, 2),
        'orig_lz4_mib': round(lz4_orig_total / 1048576, 3),
        'gdelta_file_mib': round(gdelta_file_bytes / 1048576, 3),
        'lz4_reduction_pct': round(lz4_reduction_pct, 2),
        'meets_40pct_threshold_raw': raw_reduction_pct >= 40.0,
        'meets_40pct_threshold_lz4': lz4_reduction_pct >= 40.0,
        'a02_bit_exact_checks': exact_matches,
        'a02_mismatches': mismatches,
        'recon_median_ms': round(float(np.median(recon_times_ms)), 3),
        'recon_p95_ms': round(float(np.percentile(recon_times_ms, 95)), 3),
        'recon_max_ms': round(float(np.max(recon_times_ms)), 3),
        'per_portrait': [
            {
                'path': e['path'],
                'is_base': e['is_base'],
                'is_full': e['is_full'],
                'changed_tiles': e['changed_tiles'],
                'total_tiles': e['total_tiles'],
                'changed_tile_pct': round(100.0 * e['changed_tiles'] / max(1, e['total_tiles']), 2),
                'orig_raw_kb': round(e['orig_raw'] / 1024, 1),
                'delta_raw_kb': round(e['raw_bytes'] / 1024, 1),
                'delta_lz4_kb': round(len(e['payload']) / 1024, 1),
            }
            for e in entries
        ],
    }


def audit_boss_images(tex_rows):
    """Audit image/09_boss (102 x 1570x2048 RGBA32) storage & delta/thumbnail potential."""
    boss = [
        r for r in tex_rows
        if r['path'].lower().startswith('image/09_boss/')
    ]
    total_bytes = sum(int(r['bytes']) for r in boss)
    dims = {}
    for r in boss:
        k = f"{r['width']}x{r['height']} ({r['fmt']})"
        dims[k] = dims.get(k, 0) + 1

    # Measure LZ4 compressed size of image/09_boss in resources.assets.resS
    lz4_total = 0
    with RESS_UNPACKED.open('rb') as fd:
        for r in boss:
            if r['stream'] == 'resources.assets.resS':
                fd.seek(int(r['offset']))
                raw = fd.read(int(r['bytes']))
                lz4_total += len(lz4.block.compress(raw, store_size=False))

    return {
        'count': len(boss),
        'dimensions': dims,
        'total_raw_mib': round(total_bytes / 1048576, 2),
        'total_lz4_mib': round(lz4_total / 1048576, 2),
        'recommendation': (
            'image/09_boss textures are 1570x2048 RGBA32 (12.27 MiB uncompressed each). '
            'Keep full resolution for zoomed CG/gallery view; generate 512px-height thumbnails '
            '(~1.0 MiB RGBA32 each -> ~92% RAM savings) only for list/thumbnail UI when displayed small.'
        ),
    }


def main():
    tex_rows = load_textures()
    print('Running Stage 3 (P2) Grenadia_Stand_ 20-portrait lossless delta pilot...')
    pilot = run_grenadia_pilot(tex_rows)
    print('Auditing image/09_boss...')
    boss = audit_boss_images(tex_rows)

    report = {
        'grenadia_stand_pilot': pilot,
        'boss_09_audit': boss,
    }
    OUT_REPORT.write_text(json.dumps(report, ensure_ascii=False, indent=2), encoding='utf-8')

    print('=== Stage 3 (P2) Delta Pilot Summary ===')
    summary = {k: v for k, v in pilot.items() if k != 'per_portrait'}
    print(json.dumps({'grenadia_stand_pilot': summary, 'boss_09_audit': boss}, ensure_ascii=False, indent=2))

    if pilot['a02_mismatches'] > 0:
        print('ERROR: A02 bit-exact verification failed!')
        sys.exit(1)


if __name__ == '__main__':
    main()
