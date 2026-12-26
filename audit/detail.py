from bundle import *
import collections as co,csv,hashlib,re,UnityPy,numpy as np,statistics
def load(s):
    with (out/(s+'.csv')).open(encoding='utf-8-sig') as fd:return list(csv.DictReader(fd))
def save(s,arr):
    with (out/(s+'.csv')).open('w',encoding='utf-8-sig',newline='') as fd:
        w=csv.DictWriter(fd,fieldnames=arr[0].keys());w.writeheader();w.writerows(arr)
tex=[r for r in load('textures') if int(r['bytes'])>0]
mapping={r['path']:r for r in tex if r['path']}
byid={int(r['id']):r['path'] for r in load('texts')}
groups=co.defaultdict(list)
for r in tex:groups[tuple(r[k] for k in ('sha256','width','height','fmt','mips','color','readable'))].append(r)
dups=[]
for k,arr in groups.items():
    if len(arr)<2:continue
    ref=arr[0]
    for r in arr[1:]:
        dups.append(dict(base=ref['file'],base_id=ref['id'],base_name=ref['name'],other=r['file'],other_id=r['id'],other_name=r['name'],bytes=r['bytes'],sha256=k[0]))
save('duplicates',sorted(dups,key=lambda r:-int(r['bytes'])))
print('dups',len(dups),len(tex)-len(groups),sum(int(r['bytes']) for r in dups)/2**20,'groups',sum(len(a)>1 for a in groups.values()))
for fil in ['sharedassets19.assets','resources.assets']:
    local=[r for r in tex if r['file']==fil];un={r['sha256']:r for r in local}
    print(fil,len(local)-len(un),(sum(int(r['bytes']) for r in local)-sum(int(r['bytes']) for r in un.values()))/2**20)
local_dups=[]
for group in groups.values():
    seen={}
    for r in group:
        ref=seen.setdefault(r['file'],r)
        if ref is not r:
            local_dups.append(dict(file=r['file'],base_id=ref['id'],base_name=ref['name'],other_id=r['id'],other_name=r['name'],bytes=r['bytes'],sha256=r['sha256']))
save('local_duplicates',sorted(local_dups,key=lambda r:-int(r['bytes'])))
print('local',len(local_dups),sum(int(r['bytes']) for r in local_dups)/2**20)
scripts=[];commands=co.Counter();missing=co.Counter()
def script(o):
    path=byid[o.path_id]
    if not path.startswith('scenario/'):return
    t=o.read_typetree()['m_Script'];lines=t.split('\n');typ=path.split('/')[1];ev=path.split('/')[-1]
    seq=mx=ci=mi=mximg=0;imgs=[];risks=[];short=[];end=''
    for j,line in enumerate(lines):
        if not line.startswith('@'):seq=ci=0;continue
        seq+=1;mx=max(seq,mx)
        a=line.replace('@','').split(':')
        cmd=a[0];commands[cmd]+=1
        if len(a)<2:short.append(j+1);continue
        if cmd=='Img':
            if typ=='01_intro' and len(a)<3:short.append(j+1);continue
            key='image/01_scenario/'+a[2] if typ=='01_intro' else 'image/02_cg/'+ev+'/'+a[1]
            if key.lower().endswith('/delete'):continue
            key=key.lower();imgs.append(key);ci+=1;mximg=max(mximg,ci)
            if key not in mapping:missing[key]+=1;mi+=1
        if j+1<len(lines) and lines[j+1]=='':risks.append(j+1)
        if j+1==len(lines):end='command_at_eof'
    scripts.append(dict(path=path,split_length=len(lines),commands=sum(l.startswith('@') for l in lines),longest_run=mx,images=len(imgs),unique_images=len(set(imgs)),max_images_in_run=mximg,matched_unique_MiB=round(sum(int(mapping[k]['bytes']) for k in set(imgs) if k in mapping)/2**20,2),unmatched=mi,before_empty='|'.join(map(str,risks)),eof=end,check_args='|'.join(map(str,short))))
def changes(b,n):
    gr=co.defaultdict(list);pairs=[]
    for r in tex:
        if r['stream']!=n or r['fmt']!='RGBA32' or r['mips']!='1':continue
        m=re.match(r'^(.*?)(\d+)$',r['path'] or r['name'])
        if not m:continue
        gr[m[1],int(r['width']),int(r['height'])].append((int(m[2]),r))
    for (group,w,h),items in gr.items():
        if len(items)<3:continue
        items.sort(key=lambda it:it[0]);prev=None
        for i,r in items:
            cur=np.frombuffer(b,dtype='<u4',offset=int(r['offset']),count=w*h).reshape(h,w)
            if prev is not None:
                diff=cur!=prev
                tiles=np.logical_or.reduceat(np.logical_or.reduceat(diff,np.arange(0,h,32),axis=0),np.arange(0,w,32),axis=1)
                pairs.append(dict(group=group,id1=pid,id2=r['id'],width=w,height=h,changed_pixels_pct=round(100*diff.mean(),4),changed_tiles_pct=round(100*tiles.mean(),4)))
            prev=cur;pid=r['id']
    save('rgba_pairs',pairs)
    for g in ['image/01_scenario/','image/09_boss/','image/01_scenario/grenadia_stand_']:
        p=[x for x in pairs if x['group'].startswith(g)]
        print(g,len(p),statistics.median(x['changed_pixels_pct'] for x in p),statistics.median(x['changed_tiles_pct'] for x in p),sum(x['changed_tiles_pct']<=20 for x in p))
for n,b in files():
    if n=='resources.assets':
        e=UnityPy.load(b)
        for o in e.objects:
            if o.type.name=='TextAsset':script(o)
    if n=='resources.assets.resS':
        changes(b,n)
        print('matches unpacked',hashlib.sha256(b).digest()==hashlib.file_digest((data/'data.unity3d_unpacked'/n).open('rb'),'sha256').digest())
    del b
save('scenarios',sorted(scripts,key=lambda r:r['path']))
print('scripts',len(scripts),commands,'unmatched',len(missing),missing.most_common(5))
for k in set(x['path'].split('/')[1] for x in scripts):
    ss=[x for x in scripts if x['path'].split('/')[1]==k]
    print(k,len(ss),sum(bool(x['before_empty']) for x in ss),sum(bool(x['eof']) for x in ss),sum(x['images'] for x in ss),sum(x['unique_images'] for x in ss),sum(x['unmatched'] for x in ss))
