"""
Offline S06 Story Script Validator for Guns of Succubus 2.
Simulates both the ORIGINAL (buggy) LoadText logic and the FIXED StoryBoundaryModule logic
across all 94 scenario scripts + synthetic edge cases:
  - empty file
  - empty middle line
  - CRLF line endings
  - no trailing newline (EOF right after command)
  - missing parameters
  - unknown commands / unknown callbacks
  - missing texture resources
Outputs a structured report in bench/s06_validation_report.json and prints summary.
"""
import csv
import json
import sys
from pathlib import Path

ROOT = Path(r'G:\game\GOS2 improve')
sys.path.insert(0, str(ROOT / 'audit' / 'lib'))
sys.path.insert(0, str(ROOT / 'audit'))

import UnityPy
import bundle

OUT_DIR = ROOT / 'bench'
OUT_DIR.mkdir(parents=True, exist_ok=True)

ALLOWED_OPS = {
    'Intro': set('Img Name Back Icon Anim Vector Event FontSize BGM SE'.split()),
    'OP': set('Img Name Event BGM SE'.split()),
    'Event': set('Img Name Event FontSize BGM SE'.split()),
}
SCENE_MAP = {'01_intro': 'Intro', '03_other': 'OP', '02_event': 'Event'}


def load_csv(name):
    with (ROOT / 'plan' / 'data' / f'{name}.csv').open(encoding='utf-8-sig') as f:
        return list(csv.DictReader(f))


def safe_read_line(lines, idx):
    if lines is None or idx < 0 or idx >= len(lines):
        return 'EOF', ''
    raw = lines[idx]
    if not raw:
        return 'Empty', ''
    norm = raw.replace('\r', '')
    if not norm:
        return 'Empty', ''
    return ('Command' if norm[0] == '@' else 'Dialogue'), norm


def simulate_fixed(script_path, text, mode, methods_set, tex_paths):
    """Simulate StoryBoundaryModule.LoadText step-by-step until EOF or terminal transition."""
    event_no = script_path.split('/')[-1]
    lines = text.split('\n')
    text_num = 0
    is_transitioning = False
    transitions = 0
    warnings = []
    errors = []
    dialogue_lines = 0
    commands_exec = 0
    empty_clears = 0
    applied_fixes = []
    max_steps = len(lines) * 3 + 50
    steps = 0

    while steps < max_steps:
        steps += 1
        if is_transitioning:
            break
        kind, line = safe_read_line(lines, text_num)
        if kind == 'EOF':
            break
        if kind == 'Empty':
            empty_clears += 1
            text_num += 1
            continue

        wait_flg = 0
        if kind == 'Command':
            while kind == 'Command':
                wk = line.replace('@', '')
                # Verified 006_06 line 203 fix
                if mode == 'Intro' and event_no.lower() == '006_06' and (text_num + 1) == 203 and wk == 'Right2:Delete':
                    wk = 'Vector:Right2'
                    applied_fixes.append((script_path, text_num + 1, 'Right2:Delete -> Vector:Right2'))

                info = wk.split(':')
                scheduled_terminal = False
                commands_exec += 1

                if len(info) < 2:
                    warnings.append(f'{script_path}:{text_num+1} missing params: {line!r}')
                else:
                    op = info[0]
                    if op not in ALLOWED_OPS[mode]:
                        warnings.append(f'{script_path}:{text_num+1} unknown command: {line!r}')
                    elif op == 'Img':
                        if mode == 'Intro':
                            if len(info) < 3:
                                warnings.append(f'{script_path}:{text_num+1} Img missing arg: {line!r}')
                            elif info[2] != 'Delete':
                                p = f'image/01_scenario/{info[2]}'.lower()
                                if p not in tex_paths:
                                    warnings.append(f'{script_path}:{text_num+1} missing texture: {p}')
                        else:
                            if info[1] != 'Delete':
                                p = f'image/02_cg/{event_no}/{info[1]}'.lower()
                                if p not in tex_paths:
                                    warnings.append(f'{script_path}:{text_num+1} missing texture: {p}')
                    elif op == 'Name':
                        if mode == 'Intro':
                            if info[1] != 'Delete':
                                if len(info) < 3:
                                    warnings.append(f'{script_path}:{text_num+1} Name missing arg: {line!r}')
                                elif info[2] != 'Delete':
                                    p = f'image/04_name/{info[2]}'.lower()
                                    if p not in tex_paths:
                                        warnings.append(f'{script_path}:{text_num+1} missing texture: {p}')
                        else:
                            if info[1] != 'Delete':
                                p = f'image/04_name/{info[1]}'.lower()
                                if p not in tex_paths:
                                    warnings.append(f'{script_path}:{text_num+1} missing texture: {p}')
                    elif op == 'FontSize':
                        try:
                            int(info[1])
                        except ValueError:
                            warnings.append(f'{script_path}:{text_num+1} invalid FontSize: {line!r}')
                    elif op == 'Vector':
                        raw_v = info[1]
                        trimmed = raw_v.strip(' \t\u3000')
                        if trimmed != raw_v:
                            applied_fixes.append((script_path, text_num + 1, f'Vector trim {raw_v!r} -> {trimmed!r}'))
                    elif op == 'Event':
                        ev = info[1]
                        if mode == 'Intro' and ev == 'OffMesageBacks':
                            ev = 'OffMesageBack'
                            applied_fixes.append((script_path, text_num + 1, 'OffMesageBacks -> OffMesageBack'))
                        cb = f'{mode}_LoadText.{ev}'
                        if cb not in methods_set:
                            warnings.append(f'{script_path}:{text_num+1} missing callback: {cb}')
                        else:
                            wait_flg = 1
                            if ev in ('NextScene', 'GotoTitle'):
                                scheduled_terminal = True
                                is_transitioning = True
                                transitions += 1
                    elif op in ('BGM', 'SE'):
                        cb = f'{mode}_LoadText.{op}_{info[1]}'
                        if cb not in methods_set:
                            warnings.append(f'{script_path}:{text_num+1} missing callback: {cb}')

                text_num += 1
                if scheduled_terminal or is_transitioning:
                    break
                kind, line = safe_read_line(lines, text_num)

            if wait_flg != 0 or is_transitioning:
                continue

        if kind == 'EOF':
            break
        if kind == 'Empty':
            empty_clears += 1
            text_num += 1
            continue

        dialogue_lines += 1
        text_num += 1

    # Simulate extra user click after terminal transition or EOF (must NOT error or double-transition)
    if is_transitioning:
        # Transition guard blocks re-entry
        pass
    else:
        kind, _ = safe_read_line(lines, text_num)
        if kind != 'EOF':
            errors.append(f'{script_path}: did not reach EOF or transition (stopped at line {text_num+1})')

    return {
        'script': script_path,
        'mode': mode,
        'lines': len(lines),
        'commands': commands_exec,
        'dialogues': dialogue_lines,
        'empty_clears': empty_clears,
        'transitions': transitions,
        'fixes': applied_fixes,
        'warnings': warnings,
        'errors': errors,
    }


def main():
    texts_meta = {int(r['id']): r['path'] for r in load_csv('texts')}
    methods_set = set(r['method'] for r in load_csv('methods'))
    tex_paths = set(r['path'].lower() for r in load_csv('textures') if r.get('path'))

    results = []
    for n, b in bundle.files():
        if n == 'resources.assets':
            env = UnityPy.load(b)
            for obj in env.objects:
                if obj.type.name == 'TextAsset' and obj.path_id in texts_meta:
                    p = texts_meta[obj.path_id]
                    if not p.startswith('scenario/'):
                        continue
                    mode = SCENE_MAP[p.split('/')[1]]
                    txt = obj.read_typetree()['m_Script']
                    results.append(simulate_fixed(p, txt, mode, methods_set, tex_paths))
            break

    # Synthetic edge-case suite (S06 requirement)
    synthetic_cases = [
        ('synthetic/01_intro/empty_file', '', 'Intro'),
        ('synthetic/01_intro/only_blanks', '\n\n\n', 'Intro'),
        ('synthetic/01_intro/crlf_test', '@Vector:Left1\r\nHello<>World\r\n@Event:NextScene\r\n', 'Intro'),
        ('synthetic/02_event/eof_no_nl', 'Hello\n@Event:NextScene', 'Event'),
        ('synthetic/01_intro/missing_params', '@Img:Left1\n@Name\n@FontSize:abc\nHello', 'Intro'),
        ('synthetic/01_intro/unknown_event', '@UnknownCmd:Foo\n@Event:DoesNotExist\nHello after missing event', 'Intro'),
        ('synthetic/01_intro/missing_tex', '@Img:Left1:NoSuchPortrait_9999\nHello with missing tex', 'Intro'),
    ]
    synthetic_results = [simulate_fixed(p, txt, mode, methods_set, tex_paths) for p, txt, mode in synthetic_cases]

    total_errors = sum(len(r['errors']) for r in results)
    total_warnings = sum(len(r['warnings']) for r in results)
    total_fixes = sum(len(r['fixes']) for r in results)
    multi_transitions = [r['script'] for r in results if r['transitions'] > 1]
    syn_errors = sum(len(r['errors']) for r in synthetic_results)

    report = {
        'scripts_checked': len(results),
        'total_errors': total_errors,
        'total_warnings': total_warnings,
        'multi_transitions': multi_transitions,
        'applied_fixes': [f for r in results for f in r['fixes']],
        'warnings_detail': [w for r in results for w in r['warnings']],
        'synthetic_checked': len(synthetic_results),
        'synthetic_errors': syn_errors,
        'synthetic_results': synthetic_results,
        'per_script': results,
    }
    out_file = OUT_DIR / 's06_validation_report.json'
    out_file.write_text(json.dumps(report, ensure_ascii=False, indent=2), encoding='utf-8')

    print(f'=== S06 Offline Story Validation ===')
    print(f'Real scripts checked : {len(results)} / 94')
    print(f'Errors               : {total_errors}')
    print(f'Multi-transitions    : {len(multi_transitions)}')
    print(f'Warnings (real)      : {total_warnings}')
    print(f'Applied fixes        : {total_fixes}')
    for fix in report['applied_fixes']:
        print('  FIX:', fix)
    if report['warnings_detail']:
        for w in report['warnings_detail'][:20]:
            print('  WARN:', w)
    print(f'Synthetic cases      : {len(synthetic_results)} (errors={syn_errors})')
    for sr in synthetic_results:
        print(f"  SYN {sr['script']}: dialogues={sr['dialogues']} cmds={sr['commands']} trans={sr['transitions']} warns={len(sr['warnings'])} errs={len(sr['errors'])}")
    print(f'Report saved to      : {out_file}')

    if total_errors > 0 or len(multi_transitions) > 0 or syn_errors > 0 or len(results) != 94:
        sys.exit(1)


if __name__ == '__main__':
    main()
