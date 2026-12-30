using System;
using System.IO;
using System.Security.Cryptography;
using System.Runtime.InteropServices;

namespace YiGuBattleSize
{
    // One version, one layout. There is deliberately no signature scan, external
    // offset file or configurable native size. N must keep both unrolled clear
    // loops, array alignment and signed 16-bit next indices valid.
    internal static partial class PoolFields
    {
        internal const int Stock=2040, Capacity=10200, ImageSize=0xeca000;
        internal const int Getter=0x6f93b1, MissionList=0xda9d60;
        internal const int FrameBytes=0x1184b40+(Capacity-Stock)*8330;
        internal static int Location(int index){return Data[5*index];}
        internal static int StockValue(int index){return Data[5*index+1];}
        internal static int ExpandedValue(int index)
        {
            int slope=Data[5*index+2];
            int extra=slope<0 ? (Capacity-Stock)/-slope : (Capacity-Stock)*slope;
            return checked(StockValue(index)+extra);
        }
        static string Digest(Stream stream)
        {
            using(var sha=SHA256.Create())return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-","");
        }
        internal static bool SupportedFile(string path)
        {
            using(var f=File.Open(path,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete))
                return Digest(f)==EngineHash;
        }
        // Only instruction windows that actually reference the affected arrays
        // are checked in loaded memory. Reject even a single changed instruction.
        internal static void Validate(IntPtr image,bool expanded)
        {
            if(Data.Length!=FieldCount*5||image==IntPtr.Zero)throw new InvalidDataException("Missing engine layout");
            int last=0, owners=0, getter=0;
            using(var sig=new MemoryStream()){
                for(int n=0;n<FieldCount;n++){
                    int pos=Location(n),off=Data[n*5+3],len=Data[n*5+4];
                    if(pos<last||pos-off<0x1000||pos-off+len>0xa2c5dc||
                        off<1||off+4>len||len>15||(pos&4095)>4092)
                        throw new InvalidDataException("Unsupported engine layout");
                    int old=StockValue(n),now=ExpandedValue(n);
                    if(old==0x1184b40&&now==FrameBytes)owners++;
                    if(pos==Getter&&old==Stock&&now==Capacity)getter++;
                    var ins=new byte[len];
                    Marshal.Copy(IntPtr.Add(image,pos-off),ins,0,len);
                    if(BitConverter.ToInt32(ins,off)!=(expanded?now:old))
                        throw new InvalidDataException("Unexpected mission field "+n);
                    if(expanded)Buffer.BlockCopy(BitConverter.GetBytes(old),0,ins,off,4);
                    sig.Write(ins,0,len);last=pos+4;
                }
                sig.Position=0;
                if(owners!=2||getter!=1||Digest(sig)!=InstructionHash)
                    throw new InvalidDataException("The native mission instructions were changed");
            }
        }
        internal static bool NoFrames(IntPtr image)
        {
            return Marshal.ReadIntPtr(image,MissionList)==IntPtr.Zero&&
                Marshal.ReadIntPtr(image,MissionList+8)==Marshal.ReadIntPtr(image,MissionList+16);
        }
    }
}
