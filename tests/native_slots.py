"""Unicorn test of the locally installed single-player mission allocator.
No native game DLL is loaded into the host. All addresses are guest addresses.
Full game and graphics are not started. No game binary is written out.
"""
from pathlib import Path
from unicorn import Uc, UC_ARCH_X86, UC_MODE_64, UC_HOOK_CODE, UC_HOOK_MEM_INVALID
from unicorn.x86_const import *
import hashlib,struct,sys,time
if not __debug__:raise RuntimeError("Tests require Python assertions")
img=Path(sys.argv[1]).read_bytes()
assert hashlib.sha256(img).hexdigest().upper()=="2A5E0E0B15513EBB7052D747A621B82C50EE834553EBA283B33BBBC33766E12A"
fields=Path(sys.argv[2]).read_bytes()
assert hashlib.sha256(fields).hexdigest().upper()=="F5A304686E6A9DA6DD3A070F8684BA5CC787E26838BE26A1B93898C585044308"
manifest=[tuple(map(int,r.split())) for r in fields.decode('ascii').splitlines()]
assert len(manifest)==1654
def pack(v):return struct.pack('<Q',v)
def test(changed,goal):
    begin=time.time()
    u=Uc(UC_ARCH_X86,UC_MODE_64)
    read=u.mem_read
    write=u.mem_write
    reg=u.reg_write
    val=u.reg_read
    ri=lambda a:int.from_bytes(read(a,4),'little')
    rq=lambda a:int.from_bytes(read(a,8),'little')
    u.mem_map(0x1000,0xec9000)
    write(0x1000,img[0x400:0xa2ba00])
    write(0xa2d000,img[0xa2ba00:0xced200])
    if changed:
        for pos,old,new in manifest:
            assert ri(pos)==old
            write(pos,struct.pack('<I',new))
    stack=0x10000000; sp=stack+0x18008; until=stack+0x1f000
    u.mem_map(stack,0x20000)
    def run(a,z):
        try:u.emu_start(a,z)
        except Exception:
            print("stopped",hex(val(UC_X86_REG_RIP)),"expected end",hex(z),flush=True)
            raise
        assert val(UC_X86_REG_RIP)==z
    def call(a,c=0,d=0,e=0,f=0):
        reg(UC_X86_REG_RSP,sp);write(sp,pack(until))
        reg(UC_X86_REG_RCX,c);reg(UC_X86_REG_RDX,d);reg(UC_X86_REG_R8,e);reg(UC_X86_REG_R9,f)
        run(a,until)
        return val(UC_X86_REG_EAX)
    def bad(uc,access,addr,size,value,_):
        print('INVALID GUEST ACCESS',hex(addr),size,'at',hex(val(UC_X86_REG_RIP)),flush=True)
        return False
    u.hook_add(UC_HOOK_MEM_INVALID,bad)
    n=call(0x6f93b0)
    assert n==(10200 if changed else 2040)
    # Use the size passed by the real mission owner to its heap allocator.
    reg(UC_X86_REG_RSP,sp)
    run(0x5e5b60,0x5e5b73)
    total=val(UC_X86_REG_EDX)
    assert total==ri(0x5ceaea)==0x1184b40+(n-2040)*8330
    frame=0x20001000
    u.mem_map(frame-4096,((total+4095)//4096+2)*4096)
    canary=b'GUARD'*100
    write(frame-len(canary),canary);write(frame+total,canary)
    extra=0x40000000;u.mem_map(extra,0x400000)
    scratch=extra+0x1000
    def intercept(addr,fn):
        def handler(uc,ip,size,_):
            fn()
            top=val(UC_X86_REG_RSP)
            reg(UC_X86_REG_RIP,rq(top));reg(UC_X86_REG_RSP,top+8)
        u.hook_add(UC_HOOK_CODE,handler,begin=addr,end=addr)
    allocs={}
    def alloc():
        nonlocal scratch
        count=val(UC_X86_REG_RDX)
        assert 0<count<=n*32 and scratch+count<extra+0x3ff000
        allocs[scratch]=count
        reg(UC_X86_REG_RAX,scratch)
        scratch+=count+32
    def copybytes():
        a=val(UC_X86_REG_RCX);b=val(UC_X86_REG_RDX);size=val(UC_X86_REG_R8)
        assert size<=allocs[a]
        if size:write(a,bytes(read(b,size)))
        reg(UC_X86_REG_RAX,a)
    def free(): del allocs[val(UC_X86_REG_RCX)]
    intercept(0x729b40,alloc);intercept(0x9e31ad,copybytes);intercept(0x74e270,free)
    # Graphics, physics, per-agent constructors and virtual activation/destruction
    # are stand-ins. The array loops, native allocation, indices and lists are real.
    vtbl=extra+0x100
    write(vtbl+0x68,pack(extra+0x200));write(vtbl+0x70,pack(extra+0x200))
    intercept(extra+0x200,lambda:None)
    objects=[]
    def primary():
        a=val(UC_X86_REG_RCX);stride=val(UC_X86_REG_EDX);count=val(UC_X86_REG_R8)
        assert stride==0xc60 and count==n
        objects.append(a)
        for i in range(count):write(a+i*stride,pack(vtbl))
    intercept(0x9dfd98,primary)
    intercept(0x5e58e0,lambda:None)
    intercept(0x5d8860,lambda:None)
    reg(UC_X86_REG_RSP,sp-8)
    reg(UC_X86_REG_RBP,sp+0x100);reg(UC_X86_REG_RBX,frame);reg(UC_X86_REG_R12,0)
    run(0x5ce469,0x5ce5a6)
    p=frame+0x2d50
    arrays=[]
    for stride,idx in [(3168,16),(3168,16),(560,28),(712,0),(712,0)]:
        links=p+stride*n;counts=links+2*n
        arrays.append((p,stride,idx,links,counts))
        assert read(links,2*n)==b'\xff'*(2*n)
        assert rq(counts)==0
        assert all(ri(p+i*stride+idx)==0xffffffff for i in [0,1,2039,n-1])
        p=counts+(16 if stride==3168 else 8)
    assert objects==[arrays[0][0],arrays[1][0]]
    lists=[p+i*0x3fe8 for i in range(3)]
    assert p+0x1184b40-0x1037938==frame+total
    def check_guards():
        assert read(frame-len(canary),len(canary))==canary and read(frame+total,len(canary))==canary
    def check_active(k):
        check_guards()
        for j,(a,stride,idx,links,counts) in enumerate(arrays):
            active=k if j!=1 else 0
            assert ri(counts)==active and ri(counts+4)==active,(j,active,ri(counts),ri(counts+4))
            if active:
                assert ri(a+(k-1)*stride+idx)==k-1
                assert int.from_bytes(read(links+2*k-2,2),'little')==n+1
                if k>1:assert int.from_bytes(read(links+2*k-4,2),'little')==k-1
            if active<n:assert ri(a+active*stride+idx)==0xffffffff
        # Validate the engine's stock small-vector path AND the spill beyond 2040.
        call(0x5d51f0,frame,*lists)
        def members(p):
            if read(p+0x3fe4,1)[0]:
                c=ri(p+0x3fe0);start=p
            else:
                start=rq(p+0x3fc0);c=(rq(p+0x3fc8)-start)//8
                assert start in allocs and c*8<=allocs[start]
            return [v[0] for v in struct.iter_unpack('<Q',read(start,c*8))] if c else []
        allp,first,second=[members(t) for t in lists]
        assert len(allp)==len(first)+len(second)==k,(k,len(allp),len(first),len(second))
        assert allp==[arrays[0][0]+i*3168 for i in range(k)]
        assert set(first+second)==set(allp)
        print("PASS native guest N=%d simultaneous indexed entries=%d spill=%s elapsed=%.1fs"%(n,k,k>2040,time.time()-begin),flush=True)
    def add():
        reg(UC_X86_REG_RSP,sp-8)
        reg(UC_X86_REG_RCX,frame)
        write(sp-8+0xd0,pack(0xffffffffffffffff))
        # Real creation path from requested-index selection through linked pool
        # registration. Stop before first per-agent physics update.
        run(0x5cd153,0x5cd297)
        return val(UC_X86_REG_R13D)
    for i in range(goal):
        got=add()
        assert got==i,(i,got)
        if i+1 in (1,2040,2041,3000,4081,5000,7500,10000,goal):check_active(i+1)
    if goal==n:
        assert call(0x5d8020,objects[0])==0xffffffff
        print("PASS exact full boundary rejects entry",n+1,flush=True)
    for k,(a,stride,idx,links,counts) in enumerate(arrays):
        call({3168:0x5d7df0,560:0x5d87d0,712:0x5d8390}[stride],a)
        assert read(links,2*n)==b'\xff'*(2*n) and rq(counts)==0
        assert all(ri(a+i*stride+idx)==0xffffffff for i in (0,1,goal-1,n-1))
    check_guards()
    assert add()==0
    check_active(1)
    print("PASS reset and reuse: slots=%d bytes=%d guards intact"%(n,total),flush=True)
if __name__=='__main__':
    print("Offline CPU emulation of game mission indexing; no rendered or live battle.",flush=True)
    test(False,2040)
    test(True,10200)
