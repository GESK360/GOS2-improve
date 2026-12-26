r"""
Generates minimal in-place UnityFS block patch (unityfs_patch.bin) for GOS2_Improve_Patcher.exe.

Instead of re-serializing entire .assets files (which shifts offsets and touches ~1,000 blocks),
this script finds the EXACT in-place byte offsets inside each uncompressed .assets entry for:
  1. AudioClip.m_LoadType (int32: 0 -> 2 Streaming for >=15s, 0 -> 1 CompressedInMemory for 4s..15s)
     across sharedassets0, 1, 3, 4, 5, 7, 18, 19, 20.assets.
  2. Sprite.m_RD.texture.m_PathID (int64: dup_id -> canonical_id) for all 688 identical duplicate
     Texture2Ds in sharedassets19.assets.

Because EVERY edit is strictly fixed-width in-place (int32->int32, int64->int64), ZERO bytes
shift anywhere in the 5.3 GiB uncompressed stream, so only ~25-40 128KiB LZ4 blocks change!
The resulting binary patch file is < 1 MiB and patches the 903 MiB Steam data.unity3d in ~1-2s.
"""
import bisect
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

import lz4.block
import UnityPy

ORIG_BUNDLE = Path(r'G:\SteamLibrary\steamapps\common\Guns of Succubus 2\Guns_of_Succubus2_Data\data.unity3d')
STAGING_DIR = ROOT / 'builds' / 'patcher_staging'
OUT_PATCH = STAGING_DIR / 'unityfs_patch.bin'
OUT_META = STAGING_DIR / 'unityfs_patch_meta.json'


def read_cstr(fp):
    return b''.join(iter(lambda: fp.read(1), b'\0')).decode('utf-8')


def read_ufs_meta(path: Path):
    with path.open('rb') as f:
        sig = read_cstr(f)
        ver = struct.unpack('>I', f.read(4))[0]
        uv = read_cstr(f)
        ur = read_cstr(f)
        hdr_prefix_len = f.tell()
        total_size, comp_sz, uncomp_sz, flags = struct.unpack('>QIII', f.read(20))
        comp_info_orig = f.read(comp_sz)
        data_off = f.tell()
        info = lz4.block.decompress(comp_info_orig, uncomp_sz)
        t = io.BytesIO(info)
        dhash = t.read(16)
        blks = [struct.unpack('>IIH', t.read(10)) for _ in range(struct.unpack('>I', t.read(4))[0])]
        ents = [(*struct.unpack('>QQI', t.read(20)), read_cstr(t)) for _ in range(struct.unpack('>I', t.read(4))[0])]
    return {
        'sig': sig, 'ver': ver, 'uv': uv, 'ur': ur,
        'hdr_prefix_len': hdr_prefix_len,
        'total_size': total_size, 'flags': flags,
        'comp_info_orig': comp_info_orig, 'uncomp_info_len': uncomp_sz,
        'data_off': data_off, 'dhash': dhash,
        'blks': blks, 'ents': ents,
    }


def locate_object_byte_range(env, obj):
    """Return (start_offset_in_assets_file, byte_size) for an ObjectReader."""
    return int(obj.byte_start), int(obj.byte_size)


def patch_object_inplace(entry_buf: bytearray, obj, mutated_dict):
    """
    Serialize ONLY this single object's typetree into bytes using UnityPy, verify its serialized
    length == original obj.byte_size, and write ONLY the changed bytes directly into entry_buf!
    """
    start, size = locate_object_byte_range(None, obj)
    orig_slice = bytes(entry_buf[start:start + size])
    new_slice = bytes(obj.save_typetree(mutated_dict))
    if len(new_slice) != size:
        return 0, False
    diffs = 0
    for i in range(size):
        if orig_slice[i] != new_slice[i]:
            entry_buf[start + i] = new_slice[i]
            diffs += 1
    return diffs, True


def main():
    t0 = time.time()
    STAGING_DIR.mkdir(parents=True, exist_ok=True)
    print(f'Analyzing original bundle: {ORIG_BUNDLE}')
    orig_sha = hashlib.sha256(ORIG_BUNDLE.read_bytes()).hexdigest().upper()
    meta = read_ufs_meta(ORIG_BUNDLE)
    blks = meta['blks']
    ents = meta['ents']

    blk_uoff = []
    blk_coff = []
    uo = 0
    co = meta['data_off']
    for u, c, bf in blks:
        blk_uoff.append(uo)
        blk_coff.append(co)
        uo += u
        co += c

    def read_uncomp_range(f, ustart, usize):
        bidx = bisect.bisect_right(blk_uoff, ustart) - 1
        out = bytearray()
        cur = ustart
        end = ustart + usize
        while cur < end:
            u, c, bf = blks[bidx]
            f.seek(blk_coff[bidx])
            raw = f.read(c)
            dec = raw if (bf & 0x3F) == 0 else lz4.block.decompress(raw, u)
            off_in = cur - blk_uoff[bidx]
            take = min(u - off_in, end - cur)
            out.extend(dec[off_in:off_in + take])
            cur += take
            bidx += 1
        return out

    def read_block_uncomp(f, bidx):
        u, c, bf = blks[bidx]
        f.seek(blk_coff[bidx])
        raw = f.read(c)
        return bytearray(raw if (bf & 0x3F) == 0 else lz4.block.decompress(raw, u))

    ent_map = {nm: (st, sz, ef) for st, sz, ef, nm in ents}
    target_assets = sorted(f'sharedassets{i}.assets' for i in (0, 1, 3, 4, 5, 7, 18, 19, 20))

    # Map of absolute uncompressed byte offset -> new byte value
    byte_patches = {}
    stats = {'streaming': 0, 'cim': 0, 'kept_sfx': 0, 'pptr_rewrites': 0, 'saved_pcm_bytes': 0}

    with ORIG_BUNDLE.open('rb') as f:
        ress19 = read_uncomp_range(f, ent_map['sharedassets19.assets.resS'][0], ent_map['sharedassets19.assets.resS'][1])

        for nm in target_assets:
            st, sz, ef = ent_map[nm]
            orig_buf = read_uncomp_range(f, st, sz)
            work_buf = bytearray(orig_buf)
            env = UnityPy.load(bytes(orig_buf))

            # Texture dedup PPtr rewrite in sharedassets19.assets
            if nm == 'sharedassets19.assets':
                groups = defaultdict(list)
                for o in env.objects:
                    if o.type.name != 'Texture2D':
                        continue
                    d = o.read_typetree()
                    sd = d['m_StreamData']
                    tsize = sd['size'] or len(d['image data'])
                    if tsize == 0:
                        continue
                    raw = memoryview(ress19)[sd['offset']:sd['offset'] + sd['size']] if sd['size'] else bytes(d['image data'])
                    sha = hashlib.sha256(raw).hexdigest()
                    ts = d['m_TextureSettings']
                    key = (
                        sha, d['m_Width'], d['m_Height'], d['m_TextureFormat'],
                        d['m_MipCount'], d['m_ColorSpace'], d['m_IsReadable'],
                        ts['m_FilterMode'], ts['m_Aniso'], ts['m_MipBias'],
                        ts.get('m_WrapU', 0), ts.get('m_WrapV', 0), ts.get('m_WrapW', 0),
                    )
                    groups[key].append(o.path_id)
                remap = {}
                for ids in groups.values():
                    if len(ids) < 2:
                        continue
                    ids.sort()
                    for did in ids[1:]:
                        remap[did] = ids[0]

                def rw(obj_d):
                    cnt = 0
                    if isinstance(obj_d, dict):
                        if 'm_FileID' in obj_d and 'm_PathID' in obj_d and len(obj_d) == 2:
                            if obj_d['m_FileID'] == 0 and obj_d['m_PathID'] in remap:
                                obj_d['m_PathID'] = remap[obj_d['m_PathID']]
                                return 1
                        for v in obj_d.values():
                            if isinstance(v, (dict, list)):
                                cnt += rw(v)
                    elif isinstance(obj_d, list):
                        for it in obj_d:
                            if isinstance(it, (dict, list)):
                                cnt += rw(it)
                    return cnt

                for o in env.objects:
                    if o.type.name == 'Texture2D':
                        continue
                    try:
                        d = o.read_typetree()
                    except Exception:
                        continue
                    c = rw(d)
                    if c > 0:
                        diffs, ok = patch_object_inplace(work_buf, o, d)
                        assert ok, f'Size mismatch on Sprite/Object {o.path_id}'
                        stats['pptr_rewrites'] += c

            # AudioClip loadType in-place patch
            for o in env.objects:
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
                    diffs, ok = patch_object_inplace(work_buf, o, d)
                    assert ok and diffs > 0, f'AudioClip patch failed in {nm} id={o.path_id}'
                    stats['streaming'] += 1
                    stats['saved_pcm_bytes'] += pcm
                elif dur >= 4.0 and d.get('m_LoadType') == 0:
                    d['m_LoadType'] = 1
                    d['m_PreloadAudioData'] = True
                    diffs, ok = patch_object_inplace(work_buf, o, d)
                    assert ok and diffs > 0, f'AudioClip patch failed in {nm} id={o.path_id}'
                    stats['cim'] += 1
                    stats['saved_pcm_bytes'] += pcm
                else:
                    stats['kept_sfx'] += 1

            # Verify the in-place patched entry parses cleanly in UnityPy!
            verify_env = UnityPy.load(bytes(work_buf))
            if nm == 'sharedassets19.assets':
                # Quick verify Sleepy_L unique tex IDs == 58
                sp_tex = {o.path_id: o.read_typetree()['m_RD']['texture']['m_PathID'] for o in verify_env.objects if o.type.name == 'Sprite'}
                for o in verify_env.objects:
                    if o.type.name == 'AnimationClip':
                        cd = o.read_typetree()
                        if cd['m_Name'] in ('38_Sleepy_B_L', '38_Sleepy_B_R'):
                            tids = {sp_tex[r['m_PathID']] for r in cd['m_ClipBindingConstant']['pptrCurveMapping']}
                            assert len(tids) == 58, f"Expected 58 unique tex IDs in {cd['m_Name']}, got {len(tids)}"

            entry_diffs = 0
            for i in range(sz):
                if orig_buf[i] != work_buf[i]:
                    byte_patches[st + i] = work_buf[i]
                    entry_diffs += 1
            print(f'  {nm:24s}: in-place diff bytes = {entry_diffs}')

        # Group byte_patches by 128KiB UnityFS block index
        blk_patches = defaultdict(list)
        for abs_off, val in byte_patches.items():
            bidx = bisect.bisect_right(blk_uoff, abs_off) - 1
            blk_patches[bidx].append((abs_off - blk_uoff[bidx], val))

        new_blks = list(blks)
        block_replacements = []  # (bidx, orig_coff, orig_csz, new_comp_bytes, new_bf)
        for bidx in sorted(blk_patches.keys()):
            u, orig_c, orig_bf = blks[bidx]
            buf = read_block_uncomp(f, bidx)
            for rel_off, val in blk_patches[bidx]:
                buf[rel_off] = val
            comp = lz4.block.compress(bytes(buf), store_size=False)
            if len(comp) < u:
                new_bf = 0x0002
                new_payload = comp
            else:
                new_bf = 0x0000
                new_payload = bytes(buf)
            new_blks[bidx] = (u, len(new_payload), new_bf)
            block_replacements.append((bidx, blk_coff[bidx], orig_c, new_payload, new_bf))

    # Build new blocksAndDirectoryInfo (entries table is 100% UNCHANGED!)
    info = io.BytesIO()
    info.write(meta['dhash'])
    info.write(struct.pack('>I', len(new_blks)))
    for u, c, bf in new_blks:
        info.write(struct.pack('>IIH', u, c, bf))
    info.write(struct.pack('>I', len(ents)))
    for st, sz, ef, nm in ents:
        info.write(struct.pack('>QQI', st, sz, ef))
        info.write(nm.encode('utf-8') + b'\x00')
    new_uncomp_info = info.getvalue()
    new_comp_info = lz4.block.compress(new_uncomp_info, store_size=False)

    new_data_total = sum(c for _, c, _ in new_blks)
    new_total_size = meta['hdr_prefix_len'] + 20 + len(new_comp_info) + new_data_total

    # Compute exact patched file SHA-256 by streaming original + substitutions in memory!
    h_patched = hashlib.sha256()
    with ORIG_BUNDLE.open('rb') as f:
        hdr_prefix = f.read(meta['hdr_prefix_len'])
        h_patched.update(hdr_prefix)
        h_patched.update(struct.pack('>QIII', new_total_size, len(new_comp_info), len(new_uncomp_info), meta['flags']))
        h_patched.update(new_comp_info)

        cursor = meta['data_off']
        for bidx, orig_coff, orig_csz, new_payload, new_bf in block_replacements:
            # Copy raw unchanged bytes between cursor and orig_coff
            gap = orig_coff - cursor
            f.seek(cursor)
            while gap > 0:
                chunk = f.read(min(4 * 1048576, gap))
                h_patched.update(chunk)
                gap -= len(chunk)
            # Substitute new compressed block
            h_patched.update(new_payload)
            cursor = orig_coff + orig_csz
        # Copy remaining tail bytes verbatim
        f.seek(cursor)
        while True:
            chunk = f.read(4 * 1048576)
            if not chunk:
                break
            h_patched.update(chunk)
    patched_sha = h_patched.hexdigest().upper()

    # Write compact binary patch file: unityfs_patch.bin
    # Format (little-endian):
    #   magic[8]           = b'GOS2UFS1'
    #   orig_sha_ascii[64] = uppercase hex SHA-256 of expected original data.unity3d
    #   new_sha_ascii[64]  = uppercase hex SHA-256 of resulting patched data.unity3d
    #   hdr_prefix_len     = uint32
    #   orig_data_off      = uint64
    #   new_total_size     = uint64
    #   new_uncomp_info_sz = uint32
    #   flags              = uint32
    #   new_comp_info_sz   = uint32
    #   new_comp_info      = bytes[new_comp_info_sz]
    #   num_blocks         = uint32
    #   repeat num_blocks:
    #     orig_coff        = uint64
    #     orig_csz         = uint32
    #     new_csz          = uint32
    #     new_payload      = bytes[new_csz]
    with OUT_PATCH.open('wb') as pf:
        pf.write(b'GOS2UFS1')
        pf.write(orig_sha.encode('ascii'))
        pf.write(patched_sha.encode('ascii'))
        pf.write(struct.pack('<IQ Q III',
                             meta['hdr_prefix_len'],
                             meta['data_off'],
                             new_total_size,
                             len(new_uncomp_info),
                             meta['flags'],
                             len(new_comp_info)))
        pf.write(new_comp_info)
        pf.write(struct.pack('<I', len(block_replacements)))
        for bidx, orig_coff, orig_csz, new_payload, new_bf in block_replacements:
            pf.write(struct.pack('<QII', orig_coff, orig_csz, len(new_payload)))
            pf.write(new_payload)

    patch_bytes = OUT_PATCH.stat().st_size
    summary = {
        'orig_sha256': orig_sha,
        'patched_sha256': patched_sha,
        'orig_bundle_bytes': meta['total_size'],
        'patched_bundle_bytes': new_total_size,
        'changed_blocks': len(block_replacements),
        'total_blocks': len(blks),
        'patch_file_bytes': patch_bytes,
        'patch_file_kib': round(patch_bytes / 1024, 1),
        'total_diff_bytes_uncompressed': len(byte_patches),
        'stats': {
            'streaming_clips': stats['streaming'],
            'compressed_in_memory_clips': stats['cim'],
            'kept_decompress_sfx': stats['kept_sfx'],
            'pptr_rewrites': stats['pptr_rewrites'],
            'saved_pcm_decode_mib': round(stats['saved_pcm_bytes'] / 1048576, 2),
        },
        'elapsed_sec': round(time.time() - t0, 2),
    }
    OUT_META.write_text(json.dumps(summary, ensure_ascii=False, indent=2), encoding='utf-8')
    print('=== Minimal In-Place UnityFS Patch Built ===')
    print(json.dumps(summary, ensure_ascii=False, indent=2))


if __name__ == '__main__':
    main()
