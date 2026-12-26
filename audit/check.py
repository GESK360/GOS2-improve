from bundle import *
import collections as co,csv,UnityPy
def load(n):
    with (out/(n+'.csv')).open(encoding='utf-8-sig') as f:return list(csv.DictReader(f))
def save(n,arr):
    with (out/(n+'.csv')).open('w',encoding='utf-8-sig',newline='') as f:
        w=csv.DictWriter(f,fieldnames=arr[0].keys());w.writeheader();w.writerows(arr)
tex={(r['file'],int(r['id'])):r for r in load('textures')}
sprites={(r['file'],int(r['id'])):(r['texfile'].split('/')[-1],int(r['texid'])) for r in load('sprites')}
paths={int(r['id']):r['path'] for r in load('texts')}
methods=set(r['method'] for r in load('methods'))
scene={'01_intro':'Intro','03_other':'OP','02_event':'Event'}
allowed={'Intro':'Img Name Back Icon Anim Vector Event FontSize BGM SE','OP':'Img Name Event BGM SE','Event':'Img Name Event FontSize BGM SE'}
anim=[];issues=[];events=co.Counter();unresolved=co.Counter()
for n,b in files():
    if n in ('sharedassets19.assets','resources.assets'):
        e=UnityPy.load(b)
        for o in e.objects:
            if o.type.name=='AnimationClip' and n=='sharedassets19.assets':
                clip=o.read_typetree(); refs=clip['m_ClipBindingConstant']['pptrCurveMapping']
                if not refs:continue
                keys=[(o.assets_file.externals[r['m_FileID']-1].path.split('/')[-1] if r['m_FileID'] else n,r['m_PathID']) for r in refs]
                ts={sprites[q] for q in keys if q in sprites}; hashes=set(tex[t]['sha256'] for t in ts if t in tex)
                anim.append(dict(clip=clip['m_Name'],id=o.path_id,refs=len(refs),sprite_refs=sum(q in sprites for q in keys),texture_ids=len(ts),unique_payloads=len(hashes),events=len(clip['m_Events'])))
            if o.type.name=='TextAsset':
                path=paths[o.path_id]
                if not path.startswith('scenario/'):continue
                t=o.read_typetree()['m_Script'];lines=t.split('\n');mode=scene[path.split('/')[1]]
                for i,line in enumerate(lines):
                    if not line.startswith('@'):continue
                    a=line.replace('@','').split(':');op=a[0]
                    reason=''
                    if op not in allowed[mode].split():reason='unknown_command'
                    elif op in ('SE','BGM','Event'):
                        method=mode+'_LoadText.'+('' if op=='Event' else op+'_')+a[1]
                        if method not in methods: reason='check_callback';unresolved[method]+=1
                    if reason:
                        print(path,i+1,repr(line),reason)
                        issues.append(dict(path=path,line=i+1,cmd=line[1:],condition=reason))
                    if i==len(lines)-1 or lines[i+1]=='':
                        reason='EOF' if i==len(lines)-1 else ('empty_tail' if i==len(lines)-2 else 'empty_middle')
                        events[reason,op,a[1]]+=1
                        issues.append(dict(path=path,line=i+1,cmd=line[1:],condition=reason))
    if n=='resources.assets':break
print(events,unresolved)
save('script_checks',sorted(issues,key=lambda x:(x['path'],x['line'])))
save('intro_clips',sorted(anim,key=lambda r:-r['refs']))
print(sum(r['sprite_refs'] for r in anim),sum(r['refs'] for r in anim),sum(r['texture_ids']>r['unique_payloads'] for r in anim))
