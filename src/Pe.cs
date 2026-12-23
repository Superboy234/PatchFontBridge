using System;
using System.IO;
using System.Text;
using System.Linq;
using System.Collections.Generic;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Drawing;
using System.Xml.Linq;
using Microsoft.Win32;

namespace WinmmProxyMaker {
sealed class Section { public uint Va, Size, Raw, RawSize, Flags; }
sealed class Export { public int Slot; public ushort Ordinal; public string Name; }
sealed class Pe {
    readonly byte[] b; readonly List<Section> sections = new List<Section>();
    public readonly ushort Machine; public readonly bool IsDll;
    uint exportRva, exportSize, importRva; public readonly string PathName;
    ushort U16(int p) { Check(p,2); return BitConverter.ToUInt16(b,p); }
    uint U32(int p) { Check(p,4); return BitConverter.ToUInt32(b,p); }
    ulong U64(int p) { Check(p,8); return BitConverter.ToUInt64(b,p); }
    void Check(int p,int n) { if(p<0 || n<0 || p>b.Length-n) throw new InvalidDataException("PE 檔案範圍錯誤："+PathName); }
    int At(uint r) { foreach(var s in sections) if(r>=s.Va && (ulong)r<s.Va+s.Size) { uint delta=r-s.Va; if(delta>=s.RawSize) break; long p=(long)s.Raw+delta; if(p>int.MaxValue) break; Check((int)p,1); return (int)p; } throw new InvalidDataException("PE RVA 無法讀取："+PathName); }
    string Z(uint r) { int p=At(r), end=p; while(end<b.Length && b[end]!=0 && end-p<32768) end++; if(end==b.Length || end-p>=32768) throw new InvalidDataException("PE 字串格式錯誤"); return Encoding.ASCII.GetString(b,p,end-p); }
    public Pe(string path) : this(File.ReadAllBytes(path),System.IO.Path.GetFullPath(path)) {}
    public Pe(byte[] data,string label) {
        PathName=label; b=data;
        if(U16(0)!=0x5a4d) throw new InvalidDataException("不是 Windows PE 檔案");
        int p=checked((int)U32(0x3c)); if(U32(p)!=0x4550) throw new InvalidDataException("PE 簽章錯誤");
        Machine=U16(p+4); if(Machine!=0x14c && Machine!=0x8664) throw new InvalidDataException("只支援 x86 / x64");
        IsDll=(U16(p+22)&0x2000)!=0; int count=U16(p+6), opt=p+24;
        ushort magic=U16(opt); if((Machine==0x14c && magic!=0x10b)||(Machine==0x8664 && magic!=0x20b)) throw new InvalidDataException("PE 架構不一致");
        int dd=opt+(magic==0x10b?96:112); exportRva=U32(dd); exportSize=U32(dd+4); importRva=U32(dd+8);
        int start=opt+U16(p+20); if(count>96) throw new InvalidDataException("PE 區段過多");
        for(int i=0;i<count;i++) { int q=start+i*40; sections.Add(new Section { Va=U32(q+12), Size=Math.Max(U32(q+8),U32(q+16)), RawSize=U32(q+16), Raw=U32(q+20), Flags=U32(q+36) }); }
    }
    public Dictionary<string,List<string>> Imports() {
        var result=new Dictionary<string,List<string>>(StringComparer.OrdinalIgnoreCase); if(importRva==0) return result;
        int q=At(importRva);
        for(int d=0;d<2048;d++,q+=20) {
            uint oft=U32(q), name=U32(q+12), ft=U32(q+16); if(name==0 && oft==0 && ft==0) return result;
            string dll=Z(name); var names=new List<string>(); int t=At(oft!=0?oft:ft), width=Machine==0x14c?4:8;
            for(int i=0;i<65536;i++,t+=width) {
                ulong v=width==4?U32(t):U64(t); if(v==0) break;
                ulong mask=width==4?0x80000000UL:0x8000000000000000UL;
                names.Add((v&mask)!=0?"#"+(v&0xffff):Z(checked((uint)v)+2));
            }
            result[dll]=names;
        } throw new InvalidDataException("PE 匯入表過長");
    }
    public List<Export> Exports(out int slots) {
        if(exportRva==0) throw new InvalidDataException("DLL 沒有匯出表");
        int q=At(exportRva); uint basis=U32(q+16), count=U32(q+20), names=U32(q+24);
        if(count==0 || count>65535 || names>65535 || basis+count>65536) throw new InvalidDataException("匯出序號超出支援範圍");
        slots=(int)count; int funcs=At(U32(q+28)); var map=new Dictionary<int,string>();
        if(names>0) { int np=At(U32(q+32)), op=At(U32(q+36)); for(int i=0;i<names;i++) {
            int slot=U16(op+i*2); if(slot>=count || map.ContainsKey(slot)) throw new InvalidDataException("此 DLL 包含多名稱同序號或無效匯出，暫不支援");
            map[slot]=Z(U32(np+i*4));
        } }
        var exports=new List<Export>();
        for(int i=0;i<count;i++) { uint r=U32(funcs+i*4); if(r==0) continue;
            bool forwarded=r>=exportRva && (ulong)r<exportRva+exportSize;
            if(!forwarded && !sections.Any(s=>r>=s.Va && (ulong)r<s.Va+s.Size && (s.Flags&0x20000000)!=0)) throw new InvalidDataException("此 DLL 包含資料匯出，不能使用函式代理");
            string name; map.TryGetValue(i,out name);
            if(name!=null && (name.Any(c=>c<=32 || c=='=' || c=='"') || name.StartsWith(";"))) throw new InvalidDataException("不支援此匯出名稱格式");
            exports.Add(new Export { Slot=i, Ordinal=(ushort)(basis+i), Name=name });
        }
        return exports;
    }
}
}
