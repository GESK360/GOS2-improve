from bundle import *
import collections as co,csv,hashlib,re,json,UnityPy
from UnityPy.enums import TextureFormat
rows=[]; counts=co.Counter(); clips=[]; paths={}; textos=[]; pending={}; scenes=[];sprites=[]
def hashtex(r,p):
    assert len(p)==r['bytes']
    r['sha256']=hashlib.sha256(p).hexdigest()
def save(name,items):
    with (out/(name+'.csv')).open('w',encoding='utf-8-sig',newline='') as f:
        w=csv.DictWriter(f,fieldnames=items[0].keys());w.writeheader();w.writerows(items)
for name,b in files():
    if name.endswith('.resS'):
        for r in pending.pop(name,[]):hashtex(r,memoryview(b)[r['offset']:r['offset']+r['bytes']])
        del b
        continue
    env=UnityPy.load(b)
    for o in env.objects:
        tp=o.type.name;counts[tp]+=1
        if tp not in ['Texture2D','TextAsset','AnimationClip','ResourceManager','BuildSettings','Sprite']:continue
        d=o.read_typetree()
        n=d.get('m_Name','')
        if tp=='BuildSettings':scenes=d['scenes']
        if tp=='ResourceManager':
            for k,v in d['m_Container']:
                file=o.assets_file.externals[v['m_FileID']-1].path if v['m_FileID'] else name
                paths[file.split('/')[-1],v['m_PathID']]=k
        if tp=='Sprite':
            p=d['m_RD']['texture']; sprites.append(dict(file=name,id=o.path_id,name=n,texfile=o.assets_file.externals[p['m_FileID']-1].path if p['m_FileID'] else name,texid=p['m_PathID'],path=paths.get((name,o.path_id),'')))
        if tp=='Texture2D':
            m=d['m_StreamData'];l=m['size'] or len(d['image data'])
            r=dict(file=name,id=o.path_id,name=n,path=paths.get((name,o.path_id),''),width=d['m_Width'],height=d['m_Height'],fmt=TextureFormat(d['m_TextureFormat']).name,mips=d['m_MipCount'],readable=d['m_IsReadable'],color=d['m_ColorSpace'],bytes=l,stream=m['path'],offset=m['offset'],sha256='')
            rows.append(r)
            if m['size']:pending.setdefault(m['path'].split('/')[-1],[]).append(r)
            else:hashtex(r,bytes(d['image data']))
        if tp=='AnimationClip':
            ptrs=d['m_ClipBindingConstant']['pptrCurveMapping']
            clips.append(dict(file=name,id=o.path_id,name=n,rate=d['m_SampleRate'],pointers=len(ptrs),distinct=len(set(map(str,ptrs))),events=len(d['m_Events'])))
        if tp=='TextAsset':
            t=d['m_Script'];textos.append(dict(file=name,id=o.path_id,name=n,path=paths.get((name,o.path_id),''),chars=len(t),lines=len(t.splitlines()),CRLF=t.count('\r\n'),LF=t.count('\n'),tail=repr(t[-3:]) if not t[-3:].strip() else 'text'))

    del env,b
assert not pending and all(r['sha256'] for r in rows)
print('Texture2D',len(rows),'Sprite',len(sprites),'TextAsset',len(textos),'AnimationClip',len(clips))
save('textures',rows);save('clips',clips);save('texts',textos);save('sprites',sprites)
save('scenes',[dict(index=i,scene=s) for i,s in enumerate(scenes)])
save('objects',[dict(type=k,count=v) for k,v in counts.most_common()])
