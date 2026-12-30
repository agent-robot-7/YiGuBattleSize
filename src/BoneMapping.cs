using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace YiGuBattleSize
{
    // 1.4.8.119303 global_bone_mapping_buffer. Two alternating frames, each
    // with 32 pointer slots and 32 readiness flags. Do not move any pointers
    // or change the frame structure. Keep CPU allocation, split copies and
    // the graphics upload descriptor on exactly the same page geometry.
    internal static class BoneMapping
    {
        internal const int Pages=32, OldShift=11, NewShift=14;
        internal const int Entries=Pages<<NewShift;
        internal const int Manager=0xd96d18, First=0x9d0, Stride=0x128;
        static readonly int[] fields={
            0x886ca,0x886d4,0x8870b,0x8877a,0x8877d,0x88794,0x887dd,0x887e4,
            0x1e09e3,0x1e09e8,0x1e0b3b
        };
        internal static int Count {get{return fields.Length;}}
        internal static int Location(int i){return fields[i];}
        internal static int Width(int i){return i==2||i==10 ? 4:1;}
        internal static int Value(int i,bool expanded)
        {
            int shift=expanded?NewShift:OldShift;
            return Width(i)==1?shift:4<<shift;
        }

        // Never mix old 8 KiB pages with the new 64 KiB pages. The startup
        // screen must precede every character animation in the process.
        internal static bool BothFramesEmpty(IntPtr manager)
        {
            if(manager==IntPtr.Zero)return false;
            int active=Marshal.ReadInt32(manager,First+2*Stride);
            if(active<0||active>1)return false;
            for(int frame=0;frame<2;frame++){
                int start=First+frame*Stride;
                if(Marshal.ReadInt32(manager,start)!=0)return false;
                for(int k=0;k<Pages;k++)
                    if(Marshal.ReadIntPtr(manager,start+8+k*8)!=IntPtr.Zero||
                        Marshal.ReadByte(manager,start+0x108+k)!=1)return false;
            }
            return true;
        }

        static void CheckRegion(IntPtr module,int offset,int length,string digest,bool expanded)
        {
            byte[] window=new byte[length];
            Marshal.Copy(IntPtr.Add(module,offset),window,0,length);
            for(int i=0;i<Count;i++){
                int pos=Location(i)-offset;
                if(pos<0||pos>=length)continue;
                int value=Width(i)==1 ? window[pos]:BitConverter.ToInt32(window,pos);
                if(value!=Value(i,expanded))throw new InvalidDataException("Unexpected animation page setting "+i);
                Buffer.BlockCopy(BitConverter.GetBytes(Value(i,false)),0,window,pos,Width(i));
            }
            using(var hash=SHA256.Create())
                if(BitConverter.ToString(hash.ComputeHash(window)).Replace("-","")!=digest)
                    throw new InvalidDataException("Unexpected animation instructions");
        }
        internal static void Validate(IntPtr module,bool expanded)
        {
            CheckRegion(module,0x88681,0x177,"950636ABAED19E16610D69A8A6B4174702A552F279BA911F5B0CBD377B94A1CC",expanded);
            CheckRegion(module,0x1e0998,0x1c0,"46D8B236EF6A196580298D3E184432FC24DB1C8271C4FF2966E696C27A85AD8E",expanded);
        }
    }
}
