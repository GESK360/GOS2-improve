from bundle import *
import dnfile,collections,csv
from dncil.cil.body.reader import read_method_body_from_bytes
from dncil.clr.token import Token,StringToken
pe=dnfile.dnPE(str(data/'Managed/Assembly-CSharp.dll'))
md=pe.net.mdtables
owners={id(m.row):str(t.TypeName) for t in md.TypeDef for m in t.MethodList+t.FieldList}
def resolve(token):
    if isinstance(token,StringToken):return repr(str(pe.net.user_strings.get(token.rid)))
    if not isinstance(token,Token):return str(token) if token!=None else ''
    obj=md.tables[token.table].rows[token.rid-1]
    if token.table==43:return resolve(Token((obj.Method.table.number<<24)+obj.Method.row_index))+'<>'
    if token.table==10:
        t=obj.Class.row
        return str(getattr(t,'TypeName','?'))+'.'+str(obj.Name)
    if token.table in (4,6):return owners[id(obj)]+'.'+str(obj.Name)
    if hasattr(obj,'TypeName'):return str(obj.TypeName)
    return str(token)
rows=[]; calls=[]
for i,m in enumerate(md.MethodDef,1):
    if not m.Rva:continue
    code=read_method_body_from_bytes(pe.get_data(m.Rva,1000000))
    nm=owners[id(m)]+'.'+str(m.Name)
    cc=collections.Counter();conds=0;switch=0;lines=[]
    for ins in code.instructions:
        op=ins.opcode.name
        arg=resolve(ins.operand)
        if op in ['call','callvirt','newobj']:cc[arg]+=1
        if op=='switch':switch+=len(ins.operand)
        elif op.startswith(('brfalse','brtrue','beq','bne','bge','ble','blt','bgt')):conds+=1
        if op.startswith('b') and isinstance(ins.operand,int):arg=hex(ins.operand-code.header_size)
        lines.append('%04x %s %s'%(ins.offset-code.header_size,op,arg))
    rows.append([i,nm,code.code_size,len(lines),conds,switch,sum(cc.values())])
    for k,v in cc.items():calls.append([i,nm,k,v])
    if any(x in nm for x in sys.argv[1:]):print('\n',i,nm);print(*lines,sep='\n')
for name,labels,arr in [('methods','rid method IL_bytes instructions cond_branches switch_slots calls',rows),('calls','rid method callee sites',calls)]:
    with (out/(name+'.csv')).open('w',encoding='utf-8-sig',newline='') as f:
        w=csv.writer(f);w.writerow(labels.split());w.writerows(arr)
