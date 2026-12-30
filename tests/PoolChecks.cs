using System;
using System.IO;
using System.Runtime.InteropServices;
using YiGuBattleSize;

// Only a local non-executable copy of the game code section is used here.
// Do not call the live menu callback or change protections in this harness.
internal static class PoolChecks
{
    static void Require(bool ok,string reason){if(!ok)throw new Exception(reason);}
    static void MustReject(IntPtr image)
    {
        try{PoolFields.Validate(image,false);}
        catch(InvalidDataException){return;}
        throw new Exception("Unexpected layout accepted");
    }
    public static void Run(string bin)
    {
        Require(MissionCapacity.AllowsSingleplayer("Launcher.exe \"/SinglePlayer\" _MODULES_"),"launcher args");
        Require(!MissionCapacity.AllowsSingleplayer(null)&&!MissionCapacity.AllowsSingleplayer("abc/singleplayer")&&
            !MissionCapacity.AllowsSingleplayer("/multiplayer /singleplayer")&&
            !MissionCapacity.AllowsSingleplayer("/multiplayer"),"game mode rejection");
        string path=Path.Combine(bin,"TaleWorlds.Native.dll");
        var lib=typeof(TaleWorlds.MountAndBlade.Mission).Assembly;
        const System.Reflection.BindingFlags all=System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.Instance|
            System.Reflection.BindingFlags.Public|System.Reflection.BindingFlags.NonPublic;
        var agent=lib.GetType("TaleWorlds.MountAndBlade.IMBAgent",true);
        var service=lib.GetType("TaleWorlds.MountAndBlade.MBAPI",true).GetField("IMBAgent",all);
        var cache=lib.GetType("TaleWorlds.MountAndBlade.DefaultBattleMissionAgentSpawnLogic",true)
            .GetField("_maxNumberOfAgentsForMissionCache",all);
        Require(service.IsStatic&&service.FieldType==agent&&agent.GetMethod("GetMaximumNumberOfAgents",all,
            null,Type.EmptyTypes,null).ReturnType==typeof(int)&&cache.IsStatic&&!cache.IsInitOnly&&
            cache.FieldType==typeof(int),"agent capacity interface");
        Console.WriteLine("PASS: single-player command filters, agent service and managed size cache signatures.");
        Require(PoolFields.SupportedFile(path),"Game build does not match layout");
        Require(!PoolFields.SupportedFile(typeof(Integration).Assembly.Location),"Wrong file accepted");
        Require(PoolFields.Capacity%30==0 && PoolFields.Capacity<32767,"alignment and sentinel");
        int n=PoolFields.Capacity, f=0x2d50;
        foreach(int stride in new[]{3168,3168,560,712,712})
        {
            int meta=f+stride*n;
            int counters=meta+2*n;
            int end=(counters+8+(stride==3168?15:7))&~(stride==3168?15:7);
            Require((stride!=3168||f%16==0)&&meta%8==0&&counters%8==0&&end>counters,"alignment");
            f=end;
        }
        Require(f+0x1184b40-0x1037938==PoolFields.FrameBytes,"frame tail");
        var image=Marshal.AllocHGlobal(PoolFields.ImageSize);
        try
        {
            using(var s=File.OpenRead(path))
            {
                s.Position=0x400;
                var code=new BinaryReader(s).ReadBytes(0xa2b600);
                Marshal.Copy(code,0,IntPtr.Add(image,0x1000),code.Length);
            }
            PoolFields.Validate(image,false);
            BoneMapping.Validate(image,false);
            IntPtr manager=IntPtr.Add(image,0xc01000);
            var empty=new byte[0xf00];
            for(int frame=0;frame<2;frame++)
                for(int p=0;p<32;p++)empty[0x9d0+frame*0x128+0x108+p]=1;
            Marshal.Copy(empty,0,manager,empty.Length);
            Require(!BoneMapping.BothFramesEmpty(IntPtr.Zero),"null renderer");
            Require(BoneMapping.BothFramesEmpty(manager),"pristine renderer");
            for(int frame=0;frame<2;frame++){
                int start=0x9d0+frame*0x128;
                Marshal.WriteInt32(manager,start,1);
                Require(!BoneMapping.BothFramesEmpty(manager),"live renderer");
                Marshal.WriteInt32(manager,start,0);
                for(int k=0;k<32;k++){
                    Marshal.WriteIntPtr(manager,start+8+k*8,new IntPtr(1));
                    Require(!BoneMapping.BothFramesEmpty(manager),"allocated old animation page");
                    Marshal.WriteIntPtr(manager,start+8+k*8,IntPtr.Zero);
                    Marshal.WriteByte(manager,start+0x108+k,0);
                    Require(!BoneMapping.BothFramesEmpty(manager),"busy animation page");
                    Marshal.WriteByte(manager,start+0x108+k,1);
                }
            }
            for(int i=0;i<BoneMapping.Count;i++){
                int pos=BoneMapping.Location(i);
                byte original=Marshal.ReadByte(image,pos);
                Marshal.WriteByte(image,pos,(byte)(original^1));
                bool rejected=false;
                try{BoneMapping.Validate(image,false);} catch(InvalidDataException){rejected=true;}
                Require(rejected,"altered animation instruction");
                Marshal.WriteByte(image,pos,original);
            }
            // Validate the menu-only, zero live missions requirement.
            int ptr=PoolFields.MissionList;
            Marshal.WriteIntPtr(image,ptr,IntPtr.Zero);
            Marshal.WriteIntPtr(image,ptr+8,IntPtr.Zero);
            Marshal.WriteIntPtr(image,ptr+16,IntPtr.Zero);
            Require(PoolFields.NoFrames(image),"empty list rejected");
            Marshal.WriteIntPtr(image,ptr+16,new IntPtr(8));
            Require(!PoolFields.NoFrames(image),"nonempty list not detected");
            Marshal.WriteIntPtr(image,ptr+16,IntPtr.Zero);
            Marshal.WriteIntPtr(image,ptr,new IntPtr(1));
            Require(!PoolFields.NoFrames(image),"active frame not detected");
            int getter=PoolFields.Getter;
            var old=Marshal.ReadByte(image,getter-1);
            Marshal.WriteByte(image,getter-1,0);
            MustReject(image);
            Marshal.WriteByte(image,getter-1,old);
            // Produce only the mod's numeric field manifest for the separate CPU emulator.
            using(var flds=new StreamWriter("pool-check.tsv",false,new System.Text.UTF8Encoding(false))){
                for(int i=0;i<PoolFields.FieldCount;i++){
                    int pos=PoolFields.Location(i),v=PoolFields.ExpandedValue(i);
                    flds.WriteLine("{0}\t{1}\t{2}",pos,PoolFields.StockValue(i),v);
                    MissionCapacity.ChangeOne(image,i,true);
                }
            }
            using(var flds=new StreamWriter("mapping-check.tsv",false,new System.Text.UTF8Encoding(false))){
                for(int i=0;i<BoneMapping.Count;i++){
                    int pos=BoneMapping.Location(i);
                    flds.WriteLine("{0}\t{1}\t{2}\t{3}",pos,BoneMapping.Width(i),BoneMapping.Value(i,false),BoneMapping.Value(i,true));
                    MissionCapacity.ChangeOne(image,PoolFields.FieldCount+i,true);
                }
            }
            PoolFields.Validate(image,true);
            BoneMapping.Validate(image,true);
            Require(Marshal.ReadInt32(image,getter)==n,"native query operand");
            MustReject(image);
            for(int i=0;i<MissionCapacity.TotalFields;i++)MissionCapacity.ChangeOne(image,i,false);
            PoolFields.Validate(image,false);
            BoneMapping.Validate(image,false);
            Console.WriteLine("PASS: animation map {0} entries, 2 x 32 page preflight, {1} size fields, mismatch and rollback.",BoneMapping.Entries,BoneMapping.Count);
            Console.WriteLine("PASS: 1.4.8.119303 mission layout, {0} checked fields, {1} slots, {2} bytes, offline data copy, mismatch rejection and rollback.",PoolFields.FieldCount,n,PoolFields.FrameBytes);
        }
        finally{Marshal.FreeHGlobal(image);}
    }
}
