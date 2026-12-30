using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using TaleWorlds.Core;
using TaleWorlds.MountAndBlade;
using Logic=TaleWorlds.MountAndBlade.DefaultBattleMissionAgentSpawnLogic;

namespace YiGuBattleSize
{
    // This is a single-player module. It never opens or writes another process
    // or changes on-disk game files. Applied once before the first mission.
    internal static class MissionCapacity
    {
        internal static bool Ready { get; private set; }
        static bool attempted;
        const BindingFlags All=BindingFlags.Static|BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic;
        const uint ImageExecuteCopy=0x80;
        [DllImport("kernel32.dll",SetLastError=true)]
        static extern bool VirtualProtect(IntPtr address,UIntPtr size,uint protection,out uint previous);
        [DllImport("kernel32.dll",SetLastError=true)]
        static extern bool FlushInstructionCache(IntPtr process, IntPtr address, UIntPtr size);

        // The game's own agent API is independent of the managed cached count.
        static int ReadAgentLimit()
        {
            var lib=typeof(Mission).Assembly;
            var api=lib.GetType("TaleWorlds.MountAndBlade.MBAPI",true);
            var service=api.GetField("IMBAgent",All).GetValue(null);
            var getter=lib.GetType("TaleWorlds.MountAndBlade.IMBAgent",true)
                .GetMethod("GetMaximumNumberOfAgents",All, null, Type.EmptyTypes, null);
            return (int)getter.Invoke(service,null);
        }

        static void CheckEmpty(IntPtr frame)
        {
            if(Game.Current!=null||Mission.Current!=null||GameNetwork.IsDedicatedServer||GameNetwork.IsMultiplayerOrReplay||
                TaleWorlds.MountAndBlade.Module.CurrentModule==null||
                TaleWorlds.MountAndBlade.Module.CurrentModule.MultiplayerRequested||!PoolFields.NoFrames(frame))
                throw new InvalidOperationException("Not a fresh single-player menu");
            if(!BoneMapping.BothFramesEmpty(Marshal.ReadIntPtr(frame,BoneMapping.Manager)))
                throw new InvalidOperationException("Animation buffers not pristine, expansion cancelled");
        }

        internal static bool AllowsSingleplayer(string command)
        {
            var tokens=(command??"").Split((char[])null,StringSplitOptions.RemoveEmptyEntries)
                .Select(x=>x.Trim('"')).ToArray();
            return tokens.Contains("/singleplayer",StringComparer.OrdinalIgnoreCase)&&
                !tokens.Contains("/multiplayer",StringComparer.OrdinalIgnoreCase);
        }

        // Group by page. All operations are 1- or 4-byte integer operands, compiled
        // into the mod and validated before the first change. No control-flow
        // instruction, address of a function or external settings are written.
        internal static int TotalFields {get{return PoolFields.FieldCount+BoneMapping.Count;}}
        internal static int Position(int index)
        {
            return index<PoolFields.FieldCount?PoolFields.Location(index):BoneMapping.Location(index-PoolFields.FieldCount);
        }
        internal static void ChangeOne(IntPtr module,int index,bool expand)
        {
            int pos=Position(index),i=index-PoolFields.FieldCount;
            int old=i<0?PoolFields.StockValue(index):BoneMapping.Value(i,false);
            int updated=i<0?PoolFields.ExpandedValue(index):BoneMapping.Value(i,true);
            bool small=i>=0&&BoneMapping.Width(i)==1;
            if((small?Marshal.ReadByte(module,pos):Marshal.ReadInt32(module,pos))!=(expand?old:updated))
                throw new InvalidDataException("Capacity field changed during initialization");
            int change=expand?updated:old;
            if(small)Marshal.WriteByte(module,pos,checked((byte)change));
            else Marshal.WriteInt32(module,pos,change);
        }
        static void ResizeFrame(IntPtr module,bool expand,ref int written)
        {
            int index=0;
            int count=expand?TotalFields:written;
            while(index<count)
            {
                int page=Position(index)&~4095;
                IntPtr start=IntPtr.Add(module,page);
                UIntPtr size=new UIntPtr(4096u);
                uint old,discard;
                if(!VirtualProtect(start,size,ImageExecuteCopy,out old))
                    throw new InvalidOperationException("Cannot adjust Bannerlord mission page protection");
                try
                {
                    while(index<count && (Position(index)&~4095)==page)
                    {
                        ChangeOne(module,index,expand);
                        index++;
                        if(expand)written=index;
                    }
                }
                finally
                {
                    if(!VirtualProtect(start,size,old,out discard))
                        throw new InvalidOperationException("Cannot restore Bannerlord mission page protection");
                    if(!FlushInstructionCache(new IntPtr(-1),start,size))
                        throw new InvalidOperationException("Cannot synchronize Bannerlord mission constants");
                }
            }
        }

        internal static void AtFirstMenu()
        {
            if(attempted)return;
            attempted=true;
            if(IntPtr.Size!=8||Environment.SystemPageSize!=4096||
               Environment.OSVersion.Platform!=PlatformID.Win32NT||
               !AllowsSingleplayer(TaleWorlds.Engine.Utilities.GetFullCommandLineString()))
                throw new NotSupportedException("Expected Bannerlord Windows x64 /singleplayer");
            if(!Integration.Intact())throw new InvalidOperationException("Incomplete managed callbacks");
            using(var current=Process.GetCurrentProcess())
            {
                var native=current.Modules.Cast<ProcessModule>().Single(m=>
                    String.Equals(m.ModuleName,"TaleWorlds.Native.dll",StringComparison.OrdinalIgnoreCase));
                if(native.ModuleMemorySize!=PoolFields.ImageSize||!PoolFields.SupportedFile(native.FileName))
                    throw new NotSupportedException("Unsupported game build, expected 1.4.8.119303");
                var frame=native.BaseAddress;
                CheckEmpty(frame);
                var cache=typeof(Logic).GetField("_maxNumberOfAgentsForMissionCache",All);
                if(cache==null||!cache.IsStatic||cache.IsInitOnly||cache.FieldType!=typeof(int)||
                   ReadAgentLimit()!=PoolFields.Stock||Logic.MaxNumberOfAgentsForMission!=PoolFields.Stock)
                    throw new InvalidOperationException("Unexpected agent service or existing capacity change");
                PoolFields.Validate(frame,false);
                BoneMapping.Validate(frame,false);
                int written=0;
                try
                {
                    CheckEmpty(frame);
                    ResizeFrame(frame,true,ref written);
                    PoolFields.Validate(frame,true);
                    BoneMapping.Validate(frame,true);
                    int observed=ReadAgentLimit();
                    if(observed!=PoolFields.Capacity)
                        throw new InvalidDataException("Native service did not confirm capacity");
                    // Invalidate; only the engine supplies the new answer.
                    cache.SetValue(null,0);
                    if(Logic.MaxNumberOfAgentsForMission!=observed)
                        throw new InvalidDataException("Managed limit differs from native service");
                    Ready=true;
                }
                catch
                {
                    if(written!=0)
                    {
                        try
                        {
                            ResizeFrame(frame,false,ref written);
                            cache.SetValue(null,0);
                            PoolFields.Validate(frame,false);
                            BoneMapping.Validate(frame,false);
                            if(ReadAgentLimit()!=PoolFields.Stock)
                                throw new InvalidOperationException("Capacity was not restored");
                        }
                        catch(Exception ex)
                        {
                            // Never enter a mission using a partially migrated frame.
                            throw new InvalidOperationException("RESTORE FAILED - close game before loading a campaign",ex);
                        }
                    }
                    throw;
                }
            }
        }
    }
}
