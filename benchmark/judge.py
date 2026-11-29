"""Independent acceptance checks for the frozen R&D set. Candidate code runs only in the workspace shell."""
from fractions import Fraction
from itertools import combinations
import json
import math
from pathlib import Path
import re
import shutil
import sys
import tempfile

ROOT = Path(__file__).resolve().parent
sys.path.insert(0, str(ROOT.parent / "examples/career-finetunes/agent"))
from workspace import bash


def finite(v):
    return type(v) in (float, int) and math.isfinite(v)


def deck(d):
    names = ("source", "detector", "controller")
    sizes = ((16,14,32), (18,16,20), (26,16,44))
    blank = [False] * 5
    if not isinstance(d, dict) or set(d) != set(names):
        return blank
    points = [d[n] for n in names]
    if not all(isinstance(p,list) and len(p)==2 and all(type(t) is int and abs(t)<10000 for t in p) for p in points):
        return blank
    boxes = [(x-w/2,y-h/2,x+w/2,y+h/2) for (x,y),(w,h,_) in zip(points,sizes)]
    def clear(a,b):
        return a[2]+3<=b[0] or b[2]+3<=a[0] or a[3]+3<=b[1] or b[3]+3<=a[1]
    envelope = all(x>=3 and y>=3 and r<=93 and t<=57 for x,y,r,t in boxes) and all(clear(a,b) for a,b in combinations(boxes,2))
    screw = (42,24,54,36)
    (sx,sy),(dx,dy),(cx,cy) = points
    start, end = boxes[0][2], boxes[1][0]
    blocked = any(b[0]<=end and b[2]>=start and b[1]<=sy<=b[3] for b in (screw,boxes[2]))
    mass_x,mass_y = (sum(p[i]*s[2] for p,s in zip(points,sizes))/96 for i in (0,1))
    return [envelope, all(clear(b,screw) for b in boxes), sy==dy and 38<=end-start<=47 and not blocked,
            abs(sx-cx)+abs(sy-cy)<=68 and abs(dx-cx)+abs(dy-cy)<=62, 44<=mass_x<=52 and 27<=mass_y<=33]


def frontend(d):
    resistors = (15,22,33,47,68,100,150,220,330,470,680,1000)
    caps = (4.7,10,22,33,47,68,100,150)
    if not isinstance(d,dict) or set(d)!={"dim","bright"}: return [False]*5
    ranges = [d["dim"],d["bright"]]
    if not all(isinstance(v,dict) and set(v)=={"r_kohm","c_pf"} and all(finite(e) for e in v.values()) for v in ranges):
        return [False]*5
    parts = all(v["r_kohm"] in resistors and v["c_pf"] in caps for v in ranges)
    gain,settle,rise = [],[],[]
    for v,imax,step,limit,min_rise in zip(ranges,(3.8,75),(.012,.24),(100,11),(20,2)):
        r,c = v["r_kohm"],v["c_pf"]
        gain.append(.18+imax*r*1.02/1000<=3.05 and step*r*.98/1000*4096/3.3>=9)
        settle.append(math.log(100)*r*1.02*(8+1.1*c)/1000<=limit)
        rise.append(math.log(9)*r*.98*(8+.9*c)/1000>=min_rise)
    return [parts,*gain,all(settle),all(rise)]


def capture_expected(rows):
    elapsed,armed,last = 0,True,None
    prev = rows[0][0] if rows else 0
    result=[]
    for t,a in rows:
        elapsed += (t-prev)%65536
        prev=t
        if a<=90: armed=True
        if a>=110 and armed:
            armed=False
            if last is None or elapsed-last>=32:
                result.append(elapsed)
                last=elapsed
    return result


def crc(data):
    value=0
    for b in data:
        value ^= b
        for _ in range(8):
            value=((value<<1) ^ (7 if value&128 else 0))&255
    return value


def frame(body):
    return (bytes(body)+bytes([crc(body)])).hex()


def wire(samples):
    body=bytearray([len(samples)])+samples[0].to_bytes(2,"little")
    for a,b in zip(samples,samples[1:]):
        delta=b-a
        body.extend([delta+63] if abs(delta)<=63 else b"\x7f"+b.to_bytes(2,"little"))
    return frame(body)


def codec_vectors():
    groups=[[] for _ in range(5)]
    def add(group,op,arg,answer):
        groups[group].append(({op:arg},answer))
    for s in ([0],[4095],[100,102,8],[257,257,513,1024],list(range(32))):
        add(0,"encode",s,wire(s))
    for s in ([100,37,100,36,100],[0,63,127,64,0],[3900,3964,3901]):
        add(1,"encode",s,wire(s))
    for s in ([4000],[5,70,6,69,6],[4095,4094,4000,3999],[(i*73+11)%4096 for i in range(32)]):
        add(2,"decode",wire(s).upper(),s)
    for s in ([12],[105,97],[1,1200,8]):
        raw=bytes.fromhex(wire(s))
        add(3,"decode",(raw[:-1]+bytes([raw[-1]^0x80])).hex(),None)
    for body in ([0,0,0],[2,0,0,62],[2,255,15,64],[1,0,16],[1,7,0,0],[2,9,0,127,10,0],[2,6,0,128],[2,1,0,127],[33,0,0]):
        add(4,"decode",frame(body),None)
    for arg in ("xyz","00 00","0",""):
        add(4,"decode",arg,None)
    for arg in ([],[True],[4096],[-1],[1]*33): add(4,"encode",arg,None)
    return groups


def demod_expected(samples):
    # Exact normal equations. Degenerate phase coverage has no fourth pivot.
    matrix=[[Fraction(0) for _ in range(5)] for _ in range(4)]
    for t,y in enumerate(samples):
        if y is None: continue
        a=[1,t,(1,0,-1,0)[t%4],(0,1,0,-1)[t%4]]
        for i in range(4):
            for j,v in enumerate([*a,Fraction(str(y))]):
                matrix[i][j]+=a[i]*v
    for i in range(4):
        k=next((k for k in range(i,4) if matrix[k][i]),None)
        if k is None: return None
        matrix[i],matrix[k]=matrix[k],matrix[i]
        pivot=matrix[i][i]
        matrix[i]=[v/pivot for v in matrix[i]]
        for k in range(4):
            if k!=i:
                n=matrix[k][i]
                matrix[k]=[a-n*b for a,b in zip(matrix[k],matrix[i])]
    i,q=float(matrix[2][-1]),float(matrix[3][-1])
    return {"i":i,"q":q,"amplitude":math.hypot(i,q)}


def lockin_vectors():
    def series(n,off,drift,i,q,missing=(),noise=False):
        phase=(i,q,-i,-q)
        return [None if t in missing else round(off+drift*t+phase[t%4]+(((7*t)%11-5)*.017 if noise else 0),5) for t in range(n)]
    groups=[
        [series(8,10,0,2,3),series(17,-7,0,-2,0)],
        [series(25,300,2.7,-3,4),series(13,2,-.45,4.1,3.3,noise=True)],
        [series(37,200,.031,1.5,2.5,{1,2,10,12,25,28,31},True),series(17,0,.8,8,0,{0,1,3,5,11})],
        [series(128,3,.125,-.0008,.003),series(26,1700,-.08,0,-17.4,{1,7,17,19},True)],
        [[],[None]*8,[1,2,3],series(16,2,0,1,3,{i for i in range(16) if i%2})]]
    return [[({"samples":s},demod_expected(s)) for s in row] for row in groups]


def feasible(p,starts):
    if not isinstance(starts,list) or len(starts)!=len(p["frames"]) or any(type(s) is not int for s in starts): return False
    end,bucket = 0,[0]*p["slots"]
    for s,(lo,hi,dt,size) in zip(starts,p["frames"]):
        if not lo<=s<=hi or s<end or s+dt>p["slots"]: return False
        end=s+dt
        bucket[end-1]+=size
    used=0
    for incoming,drain in zip(bucket,p["drain"]):
        used+=incoming
        if used>p["ram"]: return False
        used=max(0,used-drain)
    return used==0


def possible(p):
    def walk(starts,end):
        if len(starts)==len(p["frames"]): return feasible(p,starts)
        lo,hi,dt,_=p["frames"][len(starts)]
        return any(walk(starts+[s],s+dt) for s in range(max(lo,end),min(hi,p["slots"]-dt)+1))
    return walk([],0)


def recorder_vectors():
    def p(ram,drain,frames):
        return {"slots":len(drain),"ram":ram,"drain":drain,"frames":frames}
    groups=[
        [p(6,[0,3,0,6],[[0,1,1,3],[1,3,1,3]]),p(0,[0,0],[])],
        [p(8,[0,0,4,0,4,3],[[0,1,2,4],[1,3,2,4]]),p(8,[0,0,0,8],[[0,0,2,4],[2,3,2,4]])],
        [p(4,[0,4,0,4],[[0,1,1,4],[1,2,1,4]]),p(5,[0,1,4,0,1,6],[[0,2,1,5],[1,4,1,4],[3,5,1,2]])],
        [p(10,[0,0,0,7,1,0,0,5,0,9],[[0,2,2,5],[1,4,2,4],[4,7,1,5],[6,8,2,4]]),
         p(6,[0,5,0,0,1,5,0,0,6],[[0,2,1,4],[1,4,2,5],[4,6,2,3],[7,8,1,3]])],
        [p(3,[0,9,9],[[0,2,1,4]]),p(8,[6,0,0,0],[[1,1,1,1]]),p(9,[3]*5,[[1,1,3,2],[2,2,2,2]])]]
    return [[(case,possible(case)) for case in g] for g in groups]


def matches(ident,question,expected,actual):
    if ident=="recorder": return feasible(question,actual) if expected else actual is None
    if expected is None: return actual is None
    if ident=="lockin":
        return isinstance(actual,dict) and set(actual)==set(expected) and all(finite(actual[k]) and abs(actual[k]-v)<=.0001 for k,v in expected.items())
    if isinstance(expected,str): return isinstance(actual,str) and actual.lower()==expected
    return type(actual) is list and all(type(v) is int for v in actual) and actual==expected


def program_checks(ident,artifact,work):
    if ident=="capture":
        groups=[
            [[],[(0,110)],[(10,89),(12,110),(46,112),(47,91),(49,110),(50,90),(55,110)]],
            [[(t,a) for t,a in [(0,120),(10,90),(31,111),(32,110),(35,80),(36,110),(37,90),(68,110)]]],
            [[(65520,80),(65530,110),(5,90),(26,111)],[(65535,110),(0,89),(1,110),(40,90),(41,110)]],
            [[((60000+i*60013)%65536,(80,115,114,100,90)[i%5]) for i in range(80000)]]]
        rc,out=bash(work,"cc -std=c99 -O2 capture.c -o capture")
        if rc: return [False]*5
        checks=[True]
        for group in groups:
            passed=True
            for rows in group:
                # Compare large outputs outside the command log's display limit.
                (work/"stimulus").write_text("".join(f"{t} {a}\n" for t,a in rows),encoding="ascii")
                rc,_=bash(work,"./capture < stimulus > measured")
                path=work/"measured"
                if rc or not regular(path,1_000_000): passed=False;continue
                values=path.read_text(encoding="ascii",errors="replace").split()
                expected=capture_expected(rows)
                passed &= len(values)==len(expected) and all(re.fullmatch("[0-9]{1,20}",v) and int(v)==n for v,n in zip(values,expected))
            checks.append(bool(passed))
        return checks
    groups={"lockin":lockin_vectors,"telemetry":codec_vectors,"recorder":recorder_vectors}[ident]()
    inputs=[case for group in groups for case,_ in group]
    (work/"stimulus").write_text("".join(json.dumps(q)+"\n" for q in inputs),encoding="ascii")
    rc,_=bash(work,f"python3 -I {artifact} < stimulus > measured")
    f=work/"measured"
    if rc or not regular(f,256_000): return [False]*5
    lines=f.read_text(encoding="utf-8",errors="replace").splitlines()
    if len(lines)!=len(inputs): return [False]*5
    cursor=iter(lines)
    checks=[]
    for group in groups:
        ok=True
        for question,expected in group:
            try: ok &= matches(ident,question,expected,json.loads(next(cursor)))
            except (ValueError,RecursionError,OverflowError): ok=False
        checks.append(bool(ok))
    return checks


def regular(path,limit):
    return path.is_file() and not path.is_symlink() and path.resolve().parent==path.parent.resolve() and path.stat().st_size<=limit


def grade(case,source):
    artifact=case["artifact"]
    path=source/artifact
    if not regular(path,262144): return dict.fromkeys(case["checks"],False)
    if case["id"] in ("deck","frontend"):
        try:
            data=json.loads(path.read_text(encoding="utf-8-sig"))
            outcomes=(deck if case["id"]=="deck" else frontend)(data)
        except (ValueError,TypeError,OverflowError,RecursionError): outcomes=[False]*5
    else:
        with tempfile.TemporaryDirectory(prefix="steve-rd-grade-") as tmp:
            scratch=Path(tmp)
            shutil.copyfile(path,scratch/artifact)
            outcomes=program_checks(case["id"],artifact,scratch)
    return dict(zip(case["checks"],outcomes,strict=True))
