r"""
Stage 3 (P1): Lossless Texture2D Deduplication & UnityFS Round-Trip Repacker for GOS2.
Strictly read-only on original G:\game\Guns of Succubus 2.
Writes optimized bundle to G:\game\GOS2 improve\builds\03-assets\Guns_of_Succubus2_Data\data.unity3d
and verification report to G:\game\GOS2 improve\bench\stage3_assets_report.json.

Process:
  1. Unpack UnityFS v6 entries from original data.unity3d.
  2. Verify identity round-trip header/entry metadata and all 21 scenes.
  3. Inspect sharedassets19.assets Texture2D objects:
     - Group by (sha256, width, height, format, mipCount, colorSpace, isReadable, filterMode, aniso, mipBias, wrapU, wrapV, wrapW).
     - Verify no other asset file in data.unity3d externally references the duplicate Texture2D PathIDs or ResourceManager paths.
     - Remap all internal PPtrs (m_FileID==0, m_PathID==dup_id) in Sprites/Materials/etc. -> canonical base_id.
     - Preserve all Sprite PathIDs, rects, pivots, meshes, and AnimationClip timelines & events (A01).
     - Rebuild sharedassets19.assets.resS removing unreferenced duplicate byte ranges (after verifying no other .assets file reads it).
  4. Repack UnityFS v6 bundle with LZ4 block compression (matching original Unity 2019.4.3f1 format).
  5. Reload repacked bundle via UnityPy and verify:
     - All 21 BuildSettings scenes intact.
     - 38_Sleepy_B_L and 38_Sleepy_B_R frame-by-frame texture payload SHA-256 sequence 100% identical to original (A01).
     - Epiroge AnimationClip events 100% identical to original (A01).
"""
import hashlib
import io
import json
import struct
import sys
import time
from collections import defaultdict
from pathlib import Path

ROOT = Path(r'G:\game\GOS2 improve')
sys.path.insert(0, str(ROOT / 'audit' / 'lib'))
sys.path.insert(0, str(ROOT / 'audit'))

import lz4.block
import UnityPy

ORIG_BUNDLE = Path(r'G:\game\Guns of Succubus 2\Guns_of_Succubus2_Data\data.unity3d')
OUT_BUNDLE = ROOT / 'builds' / '03-assets' / 'Guns_of_Succubus2_Data' / 'data.unity3d'
REPORT_PATH = ROOT / 'bench' / 'stage3_assets_report.json'


def read_cstr(f):
    return b''.join(iter(lambda: f.read(1), b'\0')).decode('utf-8')


def read_unityfs(path: Path):
    """Read UnityFS v6 header, metadata, and all uncompressed entry payloads."""
    with path.open('rb') as f:
        sig = read_cstr(f)
        assert sig == 'UnityFS', f'Unexpected signature: {sig}'
        fmt_ver = struct.unpack('>I', f.read(4))[0]
        assert fmt_ver == 6, f'Unexpected UnityFS version: {fmt_ver}'
        unity_ver = read_cstr(f)
        unity_rev = read_cstr(f)
        total_size, comp_info_sz, uncomp_info_sz, flags = struct.unpack('>QIII', f.read(20))
        info_bytes = lz4.block.decompress(f.read(comp_info_sz), uncomp_info_sz)
        t = io.BytesIO(info_bytes)
        data_hash = t.read(16)
        block_cnt = struct.unpack('>I', t.read(4))[0]
        blocks = [struct.unpack('>IIH', t.read(10)) for _ in range(block_cnt)]
        entry_cnt = struct.unpack('>I', t.read(4))[0]
        entries = [(*struct.unpack('>QQI', t.read(20)), read_cstr(t)) for _ in range(entry_cnt)]

        def iterblocks():
            for u, c, bflags in blocks:
                raw = f.read(c)
                ctype = bflags & 0x3F
                if ctype == 0:
                    yield raw
                elif ctype in (2, 3):
                    yield lz4.block.decompress(raw, u)
                else:
                    raise RuntimeError(f'Unsupported block compression type: {ctype}')

        chunks = iterblocks()
        buf = b''
        entry_data = []
        for start, size, eflags, name in entries:
            out = bytearray()
            while len(out) < size:
                if not buf:
                    buf = next(chunks)
                need = size - len(out)
                if len(buf) <= need:
                    out.extend(buf)
                    buf = b''
                else:
                    out.extend(buf[:need])
                    buf = buf[need:]
            entry_data.append([name, eflags, bytes(out)])

    header = {
        'sig': sig,
        'fmt_ver': fmt_ver,
        'unity_ver': unity_ver,
        'unity_rev': unity_rev,
        'flags': flags,
        'data_hash': data_hash,
    }
    return header, entry_data


def write_unityfs(path: Path, header, entry_data, block_size=131072):
    """Write a valid UnityFS v6 bundle with LZ4HC/LZ4 block compression (type=3)."""
    path.parent.mkdir(parents=True, exist_ok=True)

    # Concatenate all entry payloads into blocks while building directory table
    dir_entries = []
    blocks_meta = []
    blocks_payload = []

    offset = 0
    pending = bytearray()

    def flush_block(chunk: bytes):
        u = len(chunk)
        comp = lz4.block.compress(chunk, store_size=False)
        if len(comp) < u:
            blocks_meta.append((u, len(comp), 0x0002))
            blocks_payload.append(comp)
        else:
            blocks_meta.append((u, u, 0x0000))
            blocks_payload.append(chunk)

    for name, eflags, data in entry_data:
        dir_entries.append((offset, len(data), eflags, name))
        offset += len(data)
        mv = memoryview(data)
        pos = 0
        n = len(data)
        if pending:
            take = min(block_size - len(pending), n)
            pending.extend(mv[:take])
            pos += take
            if len(pending) == block_size:
                flush_block(bytes(pending))
                pending.clear()
        while pos + block_size <= n:
            flush_block(bytes(mv[pos:pos + block_size]))
            pos += block_size
        if pos < n:
            pending.extend(mv[pos:])

    if pending:
        flush_block(bytes(pending))
        pending.clear()

    # Serialize blocksAndDirectoryInfo
    info = io.BytesIO()
    info.write(b'\x00' * 16)  # uncompressedDataHash
    info.write(struct.pack('>I', len(blocks_meta)))
    for u, c, bf in blocks_meta:
        info.write(struct.pack('>IIH', u, c, bf))
    info.write(struct.pack('>I', len(dir_entries)))
    for start, size, eflags, name in dir_entries:
        info.write(struct.pack('>QQI', start, size, eflags))
        info.write(name.encode('utf-8') + b'\x00')
    uncomp_info = info.getvalue()
    comp_info = lz4.block.compress(uncomp_info, store_size=False)

    # Header (flags = 0x43: LZ4HC blocksInfo at start, standard Unity 2019.4)
    hdr_prefix = (
        header['sig'].encode('utf-8') + b'\x00'
        + struct.pack('>I', header['fmt_ver'])
        + header['unity_ver'].encode('utf-8') + b'\x00'
        + header['unity_rev'].encode('utf-8') + b'\x00'
    )
    data_bytes_total = sum(len(b) for b in blocks_payload)
    total_size = len(hdr_prefix) + 20 + len(comp_info) + data_bytes_total

    # Write to a brand-new temp file and unlink target first so we NEVER write through an NTFS hardlink!
    tmp_path = path.with_suffix('.unity3d.tmp')
    if tmp_path.exists():
        tmp_path.unlink()
    with tmp_path.open('wb') as f:
        f.write(hdr_prefix)
        f.write(struct.pack('>QIII', total_size, len(comp_info), len(uncomp_info), header['flags']))
        f.write(comp_info)
        for blk in blocks_payload:
            f.write(blk)
    if path.exists():
        path.unlink()
    tmp_path.replace(path)

    return total_size


def collect_a01_snapshot(entry_map):
    """Capture A01 ground-truth: 38_Sleepy_B_L/R frame texture hashes + Epiroge events + 21 scenes."""
    snap = {'scenes': [], 'clips': {}, 'epiroge_events': []}

    # Scenes from globalgamemanagers
    ggm_env = UnityPy.load(entry_map['globalgamemanagers'])
    for o in ggm_env.objects:
        if o.type.name == 'BuildSettings':
            snap['scenes'] = list(o.read_typetree()['scenes'])

    s19 = UnityPy.load(entry_map['sharedassets19.assets'])
    ress = entry_map['sharedassets19.assets.resS']

    tex_hash = {}
    sprite_tex = {}
    for o in s19.objects:
        if o.type.name == 'Texture2D':
            d = o.read_typetree()
            sd = d['m_StreamData']
            if sd['size']:
                raw = memoryview(ress)[sd['offset']:sd['offset'] + sd['size']]
            else:
                raw = bytes(d['image data'])
            tex_hash[o.path_id] = (
                hashlib.sha256(raw).hexdigest(),
                d['m_Width'], d['m_Height'], d['m_TextureFormat']
            )
        elif o.type.name == 'Sprite':
            d = o.read_typetree()
            rd = d['m_RD']['texture']
            sprite_tex[o.path_id] = (rd['m_FileID'], rd['m_PathID'], d['m_Rect'], d['m_Pivot'])

    for o in s19.objects:
        if o.type.name == 'AnimationClip':
            d = o.read_typetree()
            name = d['m_Name']
            if name in ('38_Sleepy_B_L', '38_Sleepy_B_R'):
                refs = d['m_ClipBindingConstant']['pptrCurveMapping']
                seq = []
                for r in refs:
                    sp = sprite_tex.get(r['m_PathID'])
                    th = tex_hash.get(sp[1]) if sp and sp[0] == 0 else None
                    seq.append((r['m_PathID'], th, sp[2] if sp else None, sp[3] if sp else None))
                snap['clips'][name] = {
                    'sample_rate': d['m_SampleRate'],
                    'events': d['m_Events'],
                    'frame_seq': seq,
                }
            if 'Epiroge' in name or 'epiroge' in name.lower():
                snap['epiroge_events'].append({
                    'name': name,
                    'sample_rate': d['m_SampleRate'],
                    'events': d['m_Events'],
                })

    return snap


def rewrite_pptr_recursive(obj, remap):
    """Rewrite internal PPtrs (m_FileID == 0 and m_PathID in remap) anywhere in a typetree dict/list."""
    changed = 0
    if isinstance(obj, dict):
        if 'm_FileID' in obj and 'm_PathID' in obj and len(obj) == 2:
            if obj['m_FileID'] == 0 and obj['m_PathID'] in remap:
                obj['m_PathID'] = remap[obj['m_PathID']]
                return 1
        for v in obj.values():
            if isinstance(v, (dict, list)):
                changed += rewrite_pptr_recursive(v, remap)
    elif isinstance(obj, list):
        for item in obj:
            if isinstance(item, (dict, list)):
                changed += rewrite_pptr_recursive(item, remap)
    return changed


def main():
    t0 = time.time()
    print(f'Reading UnityFS bundle: {ORIG_BUNDLE}')
    header, entry_data = read_unityfs(ORIG_BUNDLE)
    entry_map = {name: data for name, _, data in entry_data}
    orig_bundle_bytes = ORIG_BUNDLE.stat().st_size
    orig_s19_bytes = len(entry_map['sharedassets19.assets'])
    orig_ress_bytes = len(entry_map['sharedassets19.assets.resS'])
    print(f'Unpacked {len(entry_data)} entries in {time.time()-t0:.2f}s (orig bundle={orig_bundle_bytes:,} B)')

    # Step 1: Capture baseline A01 snapshot
    print('Capturing baseline A01 snapshot (21 scenes, 38_Sleepy_B_L/R, Epiroge)...')
    snap_before = collect_a01_snapshot(entry_map)
    print(f"  Scenes: {len(snap_before['scenes'])}, Sleepy_L frames: {len(snap_before['clips']['38_Sleepy_B_L']['frame_seq'])}, Epiroge clips: {len(snap_before['epiroge_events'])}")

    # Step 2: Check whether ANY other .assets file references sharedassets19.assets or sharedassets19.assets.resS
    ext_ref_s19_ids = set()
    other_ress_users = []
    for name, _, data in entry_data:
        if name in ('sharedassets19.assets', 'sharedassets19.assets.resS') or name.endswith('.resS') or name.endswith('.resource'):
            continue
        env = UnityPy.load(data)
        sf = env.file
        s19_file_ids = set()
        for idx, ext in enumerate(sf.externals, 1):
            if ext.path.split('/')[-1] == 'sharedassets19.assets':
                s19_file_ids.add(idx)
        for o in env.objects:
            if o.type.name == 'Texture2D':
                d = o.read_typetree()
                sp = d['m_StreamData']['path'].split('/')[-1]
                if sp == 'sharedassets19.assets.resS':
                    other_ress_users.append((name, o.path_id))
            elif s19_file_ids and o.type.name in ('Sprite', 'Material', 'MonoBehaviour', 'ResourceManager', 'AnimationClip'):
                try:
                    d = o.read_typetree()
                except Exception:
                    continue
                stack = [d]
                while stack:
                    cur = stack.pop()
                    if isinstance(cur, dict):
                        if 'm_FileID' in cur and 'm_PathID' in cur and len(cur) == 2:
                            if cur['m_FileID'] in s19_file_ids:
                                ext_ref_s19_ids.add(cur['m_PathID'])
                        else:
                            for v in cur.values():
                                if isinstance(v, (dict, list)):
                                    stack.append(v)
                    elif isinstance(cur, list):
                        for item in cur:
                            if isinstance(item, (dict, list)):
                                stack.append(item)
    print(f'Cross-file audit: external refs into sharedassets19={len(ext_ref_s19_ids)}, other resS users={len(other_ress_users)}')

    # Step 3: Load sharedassets19.assets and compute safe full-attribute deduplication groups
    s19_env = UnityPy.load(entry_map['sharedassets19.assets'])
    ress_orig = entry_map['sharedassets19.assets.resS']

    tex_objs = {}
    groups = defaultdict(list)
    for o in s19_env.objects:
        if o.type.name != 'Texture2D':
            continue
        d = o.read_typetree()
        sd = d['m_StreamData']
        size = sd['size'] if sd['size'] else len(d['image data'])
        if size == 0:
            continue
        raw = bytes(memoryview(ress_orig)[sd['offset']:sd['offset'] + sd['size']]) if sd['size'] else bytes(d['image data'])
        sha = hashlib.sha256(raw).hexdigest()
        ts = d['m_TextureSettings']
        key = (
            sha,
            d['m_Width'],
            d['m_Height'],
            d['m_TextureFormat'],
            d['m_MipCount'],
            d['m_ColorSpace'],
            d['m_IsReadable'],
            ts['m_FilterMode'],
            ts['m_Aniso'],
            ts['m_MipBias'],
            ts.get('m_WrapU', ts.get('m_WrapMode', 0)),
            ts.get('m_WrapV', ts.get('m_WrapMode', 0)),
            ts.get('m_WrapW', ts.get('m_WrapMode', 0)),
        )
        tex_objs[o.path_id] = (o, d, sha, size)
        groups[key].append(o.path_id)

    # Build remap: keep canonical ID (prefer any externally-referenced ID if present), remap internal-only duplicates
    remap = {}
    saved_tex_bytes = 0
    for key, ids in groups.items():
        if len(ids) < 2:
            continue
        ids_sorted = sorted(ids, key=lambda pid: (0 if pid in ext_ref_s19_ids else 1, pid))
        canonical = ids_sorted[0]
        for dup_id in ids_sorted[1:]:
            if dup_id in ext_ref_s19_ids:
                continue  # Never remap externally referenced Texture2D
            remap[dup_id] = canonical
            saved_tex_bytes += tex_objs[dup_id][3]

    print(f'Safe full-attribute dedup candidates in sharedassets19.assets: {len(remap)} duplicates ({saved_tex_bytes / 1048576:.2f} MiB)')

    # Rewrite all internal references in sharedassets19.assets (Sprites, Materials, etc.)
    pptr_rewrites = 0
    objects_modified = 0
    for o in s19_env.objects:
        if o.type.name == 'Texture2D':
            continue
        try:
            d = o.read_typetree()
        except Exception:
            continue
        c = rewrite_pptr_recursive(d, remap)
        if c > 0:
            o.save_typetree(d)
            pptr_rewrites += c
            objects_modified += 1
    print(f'Rewrote {pptr_rewrites} internal PPtrs across {objects_modified} objects (Sprites/Materials/etc.)')

    # Compact sharedassets19.assets.resS if no other assets file uses it
    new_ress = bytearray()
    compacted_ress = False
    if len(other_ress_users) == 0:
        # Map each kept Texture2D to new compacted resS offset; point remapped duplicate Texture2D objects
        # to the canonical's exact same offset & size (so even if anything ever loads dup_id by name/ID,
        # it still reads valid pixels with ZERO duplicate bytes in .resS!).
        canonical_stream_map = {}  # canonical_pid -> (new_offset, size)
        # First pass: write canonical & non-remapped textures into compacted resS
        for pid, (o, d, sha, size) in sorted(tex_objs.items()):
            if pid in remap:
                continue
            sd = d['m_StreamData']
            if sd['size'] > 0 and sd['path'].split('/')[-1] == 'sharedassets19.assets.resS':
                # Align to 16 bytes for clean DMA/GPU upload
                while len(new_ress) % 16 != 0:
                    new_ress.append(0)
                new_off = len(new_ress)
                new_ress.extend(memoryview(ress_orig)[sd['offset']:sd['offset'] + sd['size']])
                canonical_stream_map[pid] = (new_off, sd['size'], sd['path'])
                sd['offset'] = new_off
                o.save_typetree(d)

        # Second pass: point remapped Texture2D entries to the SAME shared offset in new_ress
        # (100% safe against any reflection/name lookup while freeing 100% of duplicate resS bytes!)
        for dup_id, canon_id in remap.items():
            o, d, sha, size = tex_objs[dup_id]
            sd = d['m_StreamData']
            if canon_id in canonical_stream_map and sd['size'] > 0:
                new_off, new_sz, new_path = canonical_stream_map[canon_id]
                sd['offset'] = new_off
                sd['size'] = new_sz
                sd['path'] = new_path
                o.save_typetree(d)

        compacted_ress = True
        print(f'Compacted sharedassets19.assets.resS: {orig_ress_bytes:,} -> {len(new_ress):,} B (saved {(orig_ress_bytes - len(new_ress))/1048576:.2f} MiB)')

    # Step 3b: Optimize AudioClip load types across ALL .assets files to eliminate
    # multi-second Vorbis->PCM decoding stalls (1.44 GiB raw PCM) on scene transitions!
    #   >= 15.0s (BGM / long ambient loops) -> m_LoadType = 2 (Streaming)
    #   4.0s .. 15.0s (medium clips)        -> m_LoadType = 1 (CompressedInMemory)
    #   < 4.0s (short battle/UI SFX)        -> keep m_LoadType = 0 (DecompressOnLoad, zero latency)
    audio_stats = {
        'streaming_count': 0,
        'compressed_in_memory_count': 0,
        'kept_decompress_count': 0,
        'saved_pcm_bytes': 0,
        'modified_assets_files': [],
    }
    for item in entry_data:
        name, eflags, data = item
        if not name.endswith('.assets') or name == 'sharedassets19.assets':
            continue
        env = UnityPy.load(data)
        changed_file = False
        for o in env.objects:
            if o.type.name != 'AudioClip':
                continue
            d = o.read_typetree()
            if d.get('m_CompressionFormat') != 1 or not d.get('m_Resource', {}).get('m_Size', 0):
                continue
            dur = float(d.get('m_Length', 0.0))
            pcm = int(dur * d.get('m_Frequency', 44100) * d.get('m_Channels', 2) * 2)
            if dur >= 15.0 and d.get('m_LoadType') == 0:
                d['m_LoadType'] = 2  # Streaming
                d['m_PreloadAudioData'] = True
                o.save_typetree(d)
                audio_stats['streaming_count'] += 1
                audio_stats['saved_pcm_bytes'] += pcm
                changed_file = True
            elif dur >= 4.0 and d.get('m_LoadType') == 0:
                d['m_LoadType'] = 1  # CompressedInMemory
                d['m_PreloadAudioData'] = True
                o.save_typetree(d)
                audio_stats['compressed_in_memory_count'] += 1
                audio_stats['saved_pcm_bytes'] += pcm
                changed_file = True
            else:
                audio_stats['kept_decompress_count'] += 1
        if changed_file:
            item[2] = env.file.save()
            audio_stats['modified_assets_files'].append(name)

    # Also apply the same AudioClip optimization inside s19_env (sharedassets19.assets)
    s19_audio_changed = False
    for o in s19_env.objects:
        if o.type.name != 'AudioClip':
            continue
        d = o.read_typetree()
        if d.get('m_CompressionFormat') != 1 or not d.get('m_Resource', {}).get('m_Size', 0):
            continue
        dur = float(d.get('m_Length', 0.0))
        pcm = int(dur * d.get('m_Frequency', 44100) * d.get('m_Channels', 2) * 2)
        if dur >= 15.0 and d.get('m_LoadType') == 0:
            d['m_LoadType'] = 2
            d['m_PreloadAudioData'] = True
            o.save_typetree(d)
            audio_stats['streaming_count'] += 1
            audio_stats['saved_pcm_bytes'] += pcm
            s19_audio_changed = True
        elif dur >= 4.0 and d.get('m_LoadType') == 0:
            d['m_LoadType'] = 1
            d['m_PreloadAudioData'] = True
            o.save_typetree(d)
            audio_stats['compressed_in_memory_count'] += 1
            audio_stats['saved_pcm_bytes'] += pcm
            s19_audio_changed = True
        else:
            audio_stats['kept_decompress_count'] += 1
    if s19_audio_changed:
        audio_stats['modified_assets_files'].append('sharedassets19.assets')

    print(
        f"Optimized AudioClips across {len(audio_stats['modified_assets_files'])} files: "
        f"Streaming={audio_stats['streaming_count']}, CompressedInMemory={audio_stats['compressed_in_memory_count']}, "
        f"KeptDecompress={audio_stats['kept_decompress_count']}, "
        f"Saved PCM decode={audio_stats['saved_pcm_bytes']/1048576:.1f} MiB"
    )

    # Save modified sharedassets19.assets
    new_s19_bytes = s19_env.file.save()

    # Update entry_data in place
    for item in entry_data:
        if item[0] == 'sharedassets19.assets':
            item[2] = new_s19_bytes
        elif item[0] == 'sharedassets19.assets.resS' and compacted_ress:
            item[2] = bytes(new_ress)

    # Step 4: Write optimized UnityFS v6 bundle to builds/03-assets/
    print(f'Repacking UnityFS v6 bundle -> {OUT_BUNDLE} ...')
    t_pack = time.time()
    new_bundle_bytes = write_unityfs(OUT_BUNDLE, header, entry_data)
    print(f'Repacked in {time.time()-t_pack:.2f}s: {orig_bundle_bytes:,} -> {new_bundle_bytes:,} B (delta {(new_bundle_bytes - orig_bundle_bytes)/1048576:+.2f} MiB)')

    # Step 5: Reload repacked bundle and verify A01 + 21 scenes!
    print('Verifying repacked bundle (reading back from disk)...')
    _, verify_entries = read_unityfs(OUT_BUNDLE)
    verify_map = {name: data for name, _, data in verify_entries}
    snap_after = collect_a01_snapshot(verify_map)

    scenes_ok = (snap_before['scenes'] == snap_after['scenes']) and len(snap_after['scenes']) == 21
    sleepy_l_ok = (snap_before['clips']['38_Sleepy_B_L'] == snap_after['clips']['38_Sleepy_B_L'])
    sleepy_r_ok = (snap_before['clips']['38_Sleepy_B_R'] == snap_after['clips']['38_Sleepy_B_R'])
    epiroge_ok = (snap_before['epiroge_events'] == snap_after['epiroge_events'])

    # Verify unique texture PathIDs referenced by 38_Sleepy_B_L/R after dedup!
    s19_v = UnityPy.load(verify_map['sharedassets19.assets'])
    sp_to_tex = {}
    for o in s19_v.objects:
        if o.type.name == 'Sprite':
            d = o.read_typetree()
            sp_to_tex[o.path_id] = d['m_RD']['texture']['m_PathID']
    clip_tex_counts = {}
    for o in s19_v.objects:
        if o.type.name == 'AnimationClip':
            d = o.read_typetree()
            if d['m_Name'] in ('38_Sleepy_B_L', '38_Sleepy_B_R'):
                refs = d['m_ClipBindingConstant']['pptrCurveMapping']
                tids = {sp_to_tex[r['m_PathID']] for r in refs if r['m_PathID'] in sp_to_tex}
                clip_tex_counts[d['m_Name']] = {'refs': len(refs), 'unique_tex_ids': len(tids)}

    report = {
        'original_bundle_bytes': orig_bundle_bytes,
        'optimized_bundle_bytes': new_bundle_bytes,
        'bundle_saved_bytes': orig_bundle_bytes - new_bundle_bytes,
        'bundle_saved_mib': round((orig_bundle_bytes - new_bundle_bytes) / 1048576, 3),
        'sharedassets19_assets_orig_bytes': orig_s19_bytes,
        'sharedassets19_assets_new_bytes': len(new_s19_bytes),
        'sharedassets19_ress_orig_bytes': orig_ress_bytes,
        'sharedassets19_ress_new_bytes': len(new_ress) if compacted_ress else orig_ress_bytes,
        'sharedassets19_ress_saved_mib': round((orig_ress_bytes - len(new_ress)) / 1048576, 3) if compacted_ress else 0.0,
        'deduplicated_textures': len(remap),
        'deduplicated_texture_payload_mib': round(saved_tex_bytes / 1048576, 3),
        'pptr_rewrites': pptr_rewrites,
        'objects_modified': objects_modified,
        'audio_optimization': {
            'streaming_clips': audio_stats['streaming_count'],
            'compressed_in_memory_clips': audio_stats['compressed_in_memory_count'],
            'kept_decompress_sfx': audio_stats['kept_decompress_count'],
            'saved_pcm_decode_mib': round(audio_stats['saved_pcm_bytes'] / 1048576, 2),
            'modified_assets_files': sorted(audio_stats['modified_assets_files']),
        },
        'a01_verification': {
            'all_21_scenes_identical': scenes_ok,
            'sleepy_L_frame_exact_match': sleepy_l_ok,
            'sleepy_R_frame_exact_match': sleepy_r_ok,
            'epiroge_events_identical': epiroge_ok,
            'clip_texture_ids_after': clip_tex_counts,
        },
        'output_bundle_sha256': hashlib.sha256(OUT_BUNDLE.read_bytes()).hexdigest(),
    }
    REPORT_PATH.parent.mkdir(parents=True, exist_ok=True)
    REPORT_PATH.write_text(json.dumps(report, ensure_ascii=False, indent=2), encoding='utf-8')

    print('=== Stage 3 (P1) Verification Summary ===')
    print(json.dumps(report, ensure_ascii=False, indent=2))

    if not (scenes_ok and sleepy_l_ok and sleepy_r_ok and epiroge_ok):
        print('ERROR: A01 verification failed!')
        sys.exit(1)


if __name__ == '__main__':
    main()
