"""Regression of the animation map accounting in the local single-player game.
Runs isolated x64 snippets only. No DLL loaded, save or minidump required.
Allocation, memcpy and GPU device calls are replaced by test doubles.
"""
import hashlib, sys, struct
from pathlib import Path
from unicorn import Uc, UC_ARCH_X86, UC_MODE_64, UC_HOOK_CODE
from unicorn.x86_const import *
if not __debug__: raise RuntimeError("Assertions are required")
image = Path(sys.argv[1]).read_bytes()
fields = Path(sys.argv[2]).read_bytes()
assert hashlib.sha256(image).hexdigest().upper() == "2A5E0E0B15513EBB7052D747A621B82C50EE834553EBA283B33BBBC33766E12A"
assert hashlib.sha256(fields).hexdigest().upper() == "EF4E3C697152592CE7BF98A222828780ED0213476C504F2BC695A0837A856A4E"
pack = lambda n: struct.pack("<Q", n)
def test(new):
    u = Uc(UC_ARCH_X86, UC_MODE_64)
    read, write, reg, val = u.mem_read, u.mem_write, u.reg_write, u.reg_read
    i32 = lambda a: int.from_bytes(read(a,4),"little")
    i64 = lambda a: int.from_bytes(read(a,8),"little")
    u.mem_map(0x1000,0xec9000)
    write(0x1000,image[0x400:0xa2ba00])
    if new:
        for line in fields.splitlines():
            a,w,old,now=map(int,line.split())
            assert int.from_bytes(read(a,w),"little")==old
            write(a,now.to_bytes(w,"little"))
    u.mem_map(0x10000000,0x500000)
    manager,part,src,sp = 0x10000000,0x10003000,0x10004000,0x10028000
    first=manager+0x9d0
    size=65536 if new else 8192
    write(0xd96d18,pack(manager))
    write(part+0x38,pack(src))
    write(src,bytes(range(256))*256)
    blocks={}
    def stub(addr,fn):
        def handle(uc,ip,n,unused):
            fn()
            top=val(UC_X86_REG_RSP)
            reg(UC_X86_REG_RIP,i64(top))
            reg(UC_X86_REG_RSP,top+8)
        u.hook_add(UC_HOOK_CODE,handle,begin=addr,end=addr)
    def alloc():
        assert val(UC_X86_REG_EDX)==size
        assert len(blocks)<64
        start=0x10040000+len(blocks)*0x11000
        blocks[start]=size
        write(start+size,b'GUARD')
        reg(UC_X86_REG_RAX,start)
    def free():
        a=val(UC_X86_REG_RCX)
        assert bytes(read(a+size,5))==b'GUARD'
        del blocks[a]
    def copy():
        a,b,n=[val(r) for r in (UC_X86_REG_RCX,UC_X86_REG_RDX,UC_X86_REG_R8)]
        assert b==src and n<=size and any(p<=a and a+n<=p+size for p in blocks)
        write(a,bytes(read(b,n)))
        reg(UC_X86_REG_RAX,a)
    stub(0x729b40,alloc)
    stub(0x74e270,free)
    stub(0x9e31a1,copy)
    def run(start,stop):
        reg(UC_X86_REG_RSP,sp)
        u.emu_start(start,stop,count=350000)
        assert val(UC_X86_REG_RIP)==stop,hex(val(UC_X86_REG_RIP))
    for h in (first,first+0x128):
        reg(UC_X86_REG_RCX,h)
        run(0x1e4ee0,0x1e4f0f)
        assert i32(h)==0 and bytes(read(h+8,256))==bytes(256)
        assert bytes(read(h+0x108,32))==b'\1'*32
    def setup(n):
        reg(UC_X86_REG_RDI,part)
        reg(UC_X86_REG_R12,n)
        reg(UC_X86_REG_R13,part+0x38)
    # The recorded reservation in the failed siege started at entry 73780
    # (zero based) and needed 28 mappings, with 32 slots per frame.
    write(first,pack(73780))
    setup(28)
    run(0x88681,0x886d5)
    page=val(UC_X86_REG_R14)
    assert page==(4 if new else 36)
    print("PASS siege offset 73780 + 28:","2.0.1 page 4 within 0..31" if new else "2.0 page 36 outside 0..31 (stopped before write)")
    write(first,pack(0))
    def fill(goal):
        h=first+i32(first+0x250)*0x128
        # A frame flip resets the entry count but keeps previously acquired pages.
        cached=sum(i64(h+8+8*i)!=0 for i in range(32))
        before=i32(h)
        while before<goal:
            n=min(goal-before,28 if 73000<=before<74200 else 1021)
            setup(n)
            run(0x88681,0x887a9)
            assert i32(part+0x2c)==before and i32(h)==before+n
            j=before*4
            left=n*4
            while left:
                p=i64(h+8+(j//size)*8)
                step=min(size-j%size,left)
                assert p in blocks and read(p+j%size,step)==read(src+n*4-left,step)
                assert bytes(read(p+size,5))==b'GUARD'
                left-=step
                j+=step
            before+=n
        # Run the native GPU buffer sizing and descriptor setup without a device.
        reg(UC_X86_REG_RDI,manager+0xb8)
        reg(UC_X86_REG_RBP,sp+0x3000)
        reg(UC_X86_REG_R15,0)
        run(0x1e0998,0x1e09e9)
        count=(goal*4+size-1)//size
        assert val(UC_X86_REG_EBX)==count*(size//4)
        run(0x1e0ad1,0x1e0b58)
        assert i64(sp+0x3258)==h+8 and i64(sp+0x3260)==size and i64(sp+0x3268)==goal*4
        assert sum(i64(h+8+8*i)!=0 for i in range(32))==max(cached,count)
        for p in blocks: assert bytes(read(p+size,5))==b'GUARD'
    def flip():
        reg(UC_X86_REG_R9,manager+0xb8)
        run(0xf2789,0xf27c2)
        assert i32(first+0x128*i32(first+0x250))==0
    for goal in [1,2047,2048,2049,16383,16384,16385,65535,65536]:
        fill(goal)
    if new:
        for goal in [65537,73780,73808,74116,140000,262144,524288]:fill(goal)
        flip()
        assert i32(first)==524288
        fill(74116)
        fill(524288)
        assert len(blocks)==64
        flip()
        fill(73780)
        fill(73808)
        assert i32(first+0x128)==524288
        print("PASS 2.0.1: two frames, 524288 entries each, cross-page writes, 74116 peak, flip, reuse and upload descriptor")
    for h in (first,first+0x128):
        reg(UC_X86_REG_RCX,h)
        run(0x1e49a0,0x1e49f4)
        assert bytes(read(h+8,256))==bytes(256)
    assert not blocks
    print("PASS page bytes=%d, all guard markers intact and all allocations released"%size)
test(False)
test(True)
