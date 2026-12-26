from pathlib import Path
import struct,lz4.block,io,sys
root=Path(r'G:\game\Guns of Succubus 2')
data=root/'Guns_of_Succubus2_Data'
out=Path('plan/data')
def unpack(f,fmt):
    return struct.unpack(fmt,f.read(struct.calcsize(fmt)))
def s(f):
    return b''.join(iter(lambda:f.read(1),b'\0')).decode()
def stream():
    f=(data/'data.unity3d').open('rb')
    assert s(f)=='UnityFS' and unpack(f,'>I')==(6,)
    s(f); s(f)
    size,c,u,flags=unpack(f,'>QIII')
    t=io.BytesIO(lz4.block.decompress(f.read(c),u)); t.seek(16)
    blocks=[unpack(t,'>IIH') for _ in range(unpack(t,'>I')[0])]
    entries=[(*unpack(t,'>QQI'),s(t)) for _ in range(unpack(t,'>I')[0])]
    return f,blocks,entries
if __name__=='__main__':
    import collections
    f,b,e=stream();print(collections.Counter(t for u,c,t in b),sum(x[0] for x in b));print(*e,sep='\n')
def files():
    f,blocks,entries=stream()
    def iterblocks():
        for u,c,t in blocks:
            b=f.read(c)
            yield b if t==0 else lz4.block.decompress(b,u)
    chunks=iterblocks();buf=b''
    for start,size,flag,n in entries:
        res=io.BytesIO()
        while res.tell()<size:
            if not buf:buf=next(chunks)
            k=min(len(buf),size-res.tell())
            res.write(buf[:k]);buf=buf[k:]
        yield n,res.getvalue()
        res.close()
    f.close()
