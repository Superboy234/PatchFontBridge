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
static partial class Core {
    static string Toolchain() {
        string vswhere=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),@"Microsoft Visual Studio\Installer\vswhere.exe");
        if(!File.Exists(vswhere)) throw new Exception("找不到 Visual Studio Build Tools；請安裝 C++ 桌面開發工作負載");
        var psi=new ProcessStartInfo(vswhere,"-latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath") {UseShellExecute=false,RedirectStandardOutput=true,CreateNoWindow=true};
        using(var p=Process.Start(psi)) { string location=p.StandardOutput.ReadToEnd().Trim(); p.WaitForExit(); string bat=Path.Combine(location,@"Common7\Tools\VsDevCmd.bat"); if(!File.Exists(bat)) throw new Exception("找不到 MSVC x86/x64 編譯環境"); return bat; }
    }
    static string Template() { using(var s=Assembly.GetExecutingAssembly().GetManifestResourceStream("proxy.cpp")) using(var r=new StreamReader(s)) return r.ReadToEnd(); }
    static void PreparedProxy(string arch,string host,string dest,string payload,string bridge,bool early,List<Export> expected,ushort machine) {
        byte[] bytes;
        using(var s=Assembly.GetExecutingAssembly().GetManifestResourceStream("proxy."+arch+"."+host)) {
            if(s==null)throw new Exception("此版本未內建 "+arch+" "+host+" 代理；請選擇其他可用入口或取得新版工具。");
            using(var m=new MemoryStream()){s.CopyTo(m);bytes=m.ToArray();}
        }
        byte[] tag=Encoding.ASCII.GetBytes("PFB_CONFIGURATION_V1");int offset=-1;
        for(int i=0;i<=bytes.Length-2340;i++) {
            bool match=true;for(int j=0;j<tag.Length;j++)if(bytes[i+j]!=tag[j]){match=false;break;}
            if(match){if(offset>=0)throw new Exception("內建代理設定區重複");offset=i;}
        }
        if(offset<0)throw new Exception("內建代理缺少設定區");
        Action<int,int,string> put=(start,size,value)=>{byte[] valueBytes=Encoding.Unicode.GetBytes(value+"\0");if(valueBytes.Length>size)throw new Exception("代理路徑過長");Array.Clear(bytes,start,size);Array.Copy(valueBytes,0,bytes,start,valueBytes.Length);};
        put(offset+32,256,payload);put(offset+288,2048,bridge);
        Array.Copy(BitConverter.GetBytes(early?1u:0u),0,bytes,offset+2336,4);
        File.WriteAllBytes(dest,bytes);
        int slots;var pe=new Pe(dest);var actual=pe.Exports(out slots);
        if(pe.Machine!=machine||actual.Count!=expected.Count||expected.Any(e=>!actual.Any(x=>x.Ordinal==e.Ordinal&&x.Name==e.Name))) {
            File.Delete(dest);throw new Exception("內建 "+host+" 代理與此 Windows 的 API 匯出不符。請選擇其他入口或取得更新的代理包。");
        }
    }
    static Dictionary<string,string> FontResources(string patch,string gameRoot){
        byte[] bytes=File.ReadAllBytes(patch);var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(string decoded in new[]{Encoding.ASCII.GetString(bytes),Encoding.Unicode.GetString(bytes),Encoding.Unicode.GetString(bytes,Math.Min(1,bytes.Length),Math.Max(0,bytes.Length-1))})
            foreach(System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(decoded,@"(?i)(?<=\x00)[a-z0-9][a-z0-9_. -]{0,90}\.(?:ttf|otf|ttc)(?=\x00)"))names.Add(m.Value);
        var resources=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        foreach(string name in names){string[] options={Path.Combine(Path.GetDirectoryName(patch),name),Path.Combine(gameRoot,name)};string source=options.FirstOrDefault(File.Exists);if(source==null)throw new Exception("補丁引用的字型資源不存在："+name+"；請先將原補丁需要的字型放回遊戲目錄");resources[name]=source;}
        return resources;
    }
    static void Compile(string temp,string dest,string fileName,Action<string> log) {
        var psi=new ProcessStartInfo(Environment.GetEnvironmentVariable("COMSPEC"),"/d /c build.cmd") {WorkingDirectory=temp,UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true,StandardOutputEncoding=Encoding.Default,StandardErrorEncoding=Encoding.Default};
        string stdout,stderr;int code;
        using(var p=Process.Start(psi)){var err=p.StandardError.ReadToEndAsync();stdout=p.StandardOutput.ReadToEnd();p.WaitForExit();stderr=err.Result;code=p.ExitCode;}
        File.AppendAllText(Path.Combine(dest,"build.log"),stdout+stderr);
        if(code!=0)throw new Exception("編譯失敗，請查看 "+Path.Combine(dest,"build.log")+"\n"+stdout+stderr);
    }
    public static string Build(Analysis a,Candidate c,string output,StartupMode startup,Action<string> log,string placement="root",string originalMode="bak",FontPreset preset=null) {
        if(placement!="root"&&placement!="dll"&&placement!="patch"&&placement!="translation")throw new Exception("放置位置必須是 root、dll、patch 或 translation");
        if(originalMode!="bak"&&originalMode!="delete")throw new Exception("原檔處理必須是 bak 或 delete");
        if(Hash(a.Game.PathName)!=a.GameHash || Hash(a.Patch.PathName)!=a.PatchHash) throw new Exception("輸入檔案已變更，請重新分析");
        bool early=startup==StartupMode.Early;
        output=Path.GetFullPath(output);
        string root=Path.GetDirectoryName(a.Game.PathName);
        if(string.Equals(output.TrimEnd('\\'),root.TrimEnd('\\'),StringComparison.OrdinalIgnoreCase)) throw new Exception("請選擇遊戲目錄以外的輸出資料夾，建立完成後再按安裝");
        string dest=Path.Combine(output,"proxy-"+Path.GetFileNameWithoutExtension(c.Name)+"-"+DateTime.Now.ToString("yyyyMMdd-HHmmss")+"-"+Guid.NewGuid().ToString("N").Substring(0,6));
        Directory.CreateDirectory(dest); string temp=Path.Combine(Path.GetTempPath(),"wpm-"+Guid.NewGuid().ToString("N")); Directory.CreateDirectory(temp);
        try {
            var system=new Pe(c.SystemPath); int slots; var exports=system.Exports(out slots);
            string payload="translation_patch_"+a.PatchHash.Substring(0,8)+".dll";
            string folder=placement=="dll"?"dll":placement=="translation"?"漢化補丁":"";
            if(placement=="patch") {
                string dir=Path.GetDirectoryName(a.Patch.PathName),prefix=root.TrimEnd('\\')+"\\";
                if(!string.Equals(dir,root,StringComparison.OrdinalIgnoreCase)) {if(!dir.StartsWith(prefix,StringComparison.OrdinalIgnoreCase))throw new Exception("原漢化 DLL 不在遊戲目錄內，請選擇遊戲根目錄");folder=dir.Substring(prefix.Length);}
            }
            byte[] font=Integration.FontBinary(Arch(a.Game));
            string fontPath=Path.Combine(dest,"winmm.dll");File.WriteAllBytes(fontPath,font);
            if(new Pe(fontPath).Machine!=a.Game.Machine)throw new Exception("內建 SimpleFontHook 位元數錯誤");
            if(IsFontHook(a.Patch.PathName))throw new Exception("你選取的是 SimpleFontHook 本身，請改選漢化 DLL");
            string fullFolder=folder.Length>0?Path.Combine(dest,folder):dest;Directory.CreateDirectory(fullFolder);
            if(Environment.GetEnvironmentVariable("PFB_PREPARE_PROXIES")!="1") {
                PreparedProxy(Arch(a.Game),c.Name,Path.Combine(fullFolder,c.Name),payload,"",early,exports,a.Game.Machine);
                File.Copy(a.Patch.PathName,Path.Combine(fullFolder,payload));
                if(folder.Length>0)PreparedProxy(Arch(a.Game),c.Name,Path.Combine(dest,c.Name),payload,Path.Combine(folder,c.Name),early,exports,a.Game.Machine);
                log("已準備內建代理："+Arch(a.Game)+" "+c.Name+"（不需安裝編譯工具）");
            } else {
            var ords=new int[slots]; var exportNames=Enumerable.Repeat("0",slots).ToArray(); foreach(var e in exports) {ords[e.Slot]=e.Ordinal;if(e.Name!=null)exportNames[e.Slot]="\""+e.Name.Replace("\\","\\\\").Replace("\"","\\\"")+"\"";}
            string source=Template().Replace("@COUNT@",slots.ToString()).Replace("@ORDINALS@",string.Join(", ",ords)).Replace("@NAMES@",string.Join(", ",exportNames)).Replace("@HOST@",c.Name).Replace("@PAYLOAD@",payload)
                .Replace("@STARTUP@",early?"EnsureReady();":"HANDLE worker = CreateThread(0, 0, Worker, 0, 0, 0); if (worker) CloseHandle(worker);");
            string realLoad="UINT n = GetSystemDirectoryW(path, 32768); if (!n || n >= 32768 || wcscat_s(path, 32768, L\"\\\\\") || wcscat_s(path, 32768, hostName)) RaiseFailFastException(0,0,0); HMODULE real = LoadLibraryExW(path,0,LOAD_LIBRARY_SEARCH_SYSTEM32);";
            string moduleLoad="DWORD fontError=ERROR_FILENAME_EXCED_RANGE; if(GameFile(path,L\"winmm.dll\")){HMODULE font=LoadLibraryExW(path,0,LOAD_WITH_ALTERED_SEARCH_PATH);fontError=font?0:GetLastError();} DWORD error=ERROR_FILENAME_EXCED_RANGE; if(Sibling(path,payloadName)){HMODULE patch=LoadLibraryExW(path,0,LOAD_WITH_ALTERED_SEARCH_PATH);error=patch?0:GetLastError();} Log(error,fontError);";
            string fullSource=source.Replace("@REALLOAD@",realLoad).Replace("@MODULELOAD@",moduleLoad);
            File.WriteAllText(Path.Combine(temp,"proxy.cpp"),fullSource,Encoding.UTF8);
            var def=new StringBuilder("LIBRARY "+Path.GetFileNameWithoutExtension(c.Name)+"\r\nEXPORTS\r\n");
            foreach(var e in exports) def.AppendLine("  "+(e.Name??("Ordinal_"+e.Ordinal))+"=Stub_"+e.Slot+" @"+e.Ordinal+(e.Name==null?" NONAME":""));
            File.WriteAllText(Path.Combine(temp,"proxy.def"),def.ToString(),Encoding.ASCII);
            bool x86=a.Game.Machine==0x14c; string table=x86?"_gTargets":"gTargets", ensure=x86?"_EnsureReady":"EnsureReady";
            var asm=new StringBuilder(x86?".686\r\n.model flat\r\n":"");
            asm.AppendLine("EXTERN "+table+":"+(x86?"DWORD":"QWORD")); asm.AppendLine("EXTERN "+ensure+":PROC"); asm.AppendLine("EXTERN "+(x86?"_gReady":"gReady")+":DWORD"); asm.AppendLine(".code");
            foreach(var e in exports) {
                string stub="Stub_"+e.Slot, ready="ready_"+e.Slot; asm.AppendLine("PUBLIC "+stub); asm.AppendLine(stub+" PROC");
                if(x86) asm.AppendLine(" pushfd\r\n cmp DWORD PTR [_gReady], 1\r\n je "+ready+"\r\n pushad\r\n call "+ensure+"\r\n popad\r\n"+ready+":\r\n popfd\r\n jmp DWORD PTR ["+table+" + "+(e.Slot*4)+"]");
                else {
                    asm.AppendLine(" pushfq\r\n cmp DWORD PTR [gReady], 1\r\n je "+ready+"\r\n sub rsp, 0D0h");
                    string[] regs={"rax","rcx","rdx","r8","r9","r10","r11"};
                    for(int i=0;i<regs.Length;i++) asm.AppendLine(" mov QWORD PTR [rsp + "+(32+i*8)+"], "+regs[i]);
                    for(int i=0;i<6;i++) asm.AppendLine(" movdqu XMMWORD PTR [rsp + "+(96+i*16)+"], xmm"+i);
                    asm.AppendLine(" call "+ensure);
                    for(int i=0;i<6;i++) asm.AppendLine(" movdqu xmm"+i+", XMMWORD PTR [rsp + "+(96+i*16)+"]");
                    for(int i=0;i<regs.Length;i++) asm.AppendLine(" mov "+regs[i]+", QWORD PTR [rsp + "+(32+i*8)+"]");
                    asm.AppendLine(" add rsp, 0D0h\r\n"+ready+":\r\n popfq\r\n jmp QWORD PTR ["+table+" + "+(e.Slot*8)+"]");
                }
                asm.AppendLine(stub+" ENDP");
            }
            asm.AppendLine("END"); File.WriteAllText(Path.Combine(temp,"stubs.asm"),asm.ToString(),Encoding.ASCII);
            string command="@echo off\r\ncd /d \"%~dp0\"\r\ncall \""+Toolchain()+"\" -arch="+Arch(a.Game)+" -host_arch="+(Environment.Is64BitOperatingSystem?"x64":"x86")+" >nul\r\nif errorlevel 1 exit /b 1\r\n"+
                (x86?"ml /nologo /c /coff /Fostubs.obj stubs.asm":"ml64 /nologo /c /Fostubs.obj stubs.asm")+"\r\nif errorlevel 1 exit /b 1\r\ncl /nologo /LD /O2 /MT /EHsc /utf-8 proxy.cpp stubs.obj /link /DEF:proxy.def /OUT:"+c.Name+" kernel32.lib user32.lib\r\nexit /b %errorlevel%\r\n";
            File.WriteAllText(Path.Combine(temp,"build.cmd"),command,Encoding.Default);
            log("正在建置 "+Arch(a.Game)+" "+c.Name);
            Compile(temp,dest,c.Name,log);
            var generated=new Pe(Path.Combine(temp,c.Name)); int madeSlots; var made=generated.Exports(out madeSlots);
            if(generated.Machine!=a.Game.Machine || exports.Count!=made.Count || exports.Any(e=>!made.Any(m=>m.Ordinal==e.Ordinal && m.Name==e.Name))) throw new Exception("輸出代理的架構或匯出表驗證失敗");
            File.Copy(Path.Combine(temp,c.Name),Path.Combine(fullFolder,c.Name));File.Copy(a.Patch.PathName,Path.Combine(fullFolder,payload));
            string sourceFolder=Path.Combine(dest,"source");Directory.CreateDirectory(sourceFolder);
            foreach(string name in new[]{"proxy.cpp","proxy.def","stubs.asm","build.cmd"})File.Copy(Path.Combine(temp,name),Path.Combine(sourceFolder,name));
            if(folder.Length>0) {
                string bridge=source.Replace("@REALLOAD@","if(!Sibling(path,L\""+folder.Replace("\\","\\\\")+"\\\\"+c.Name+"\")) RaiseFailFastException(0,0,0); HMODULE real=LoadLibraryExW(path,0,LOAD_WITH_ALTERED_SEARCH_PATH);").Replace("@MODULELOAD@","Log(0,0);");
                File.WriteAllText(Path.Combine(temp,"proxy.cpp"),bridge,Encoding.UTF8);Compile(temp,dest,c.Name,log);
                var bp=new Pe(Path.Combine(temp,c.Name));int bs;var be=bp.Exports(out bs);if(bp.Machine!=a.Game.Machine||exports.Any(e=>!be.Any(b=>b.Name==e.Name&&b.Ordinal==e.Ordinal)))throw new Exception("入口橋接驗證失敗");
                File.Copy(Path.Combine(temp,c.Name),Path.Combine(dest,c.Name));File.WriteAllText(Path.Combine(sourceFolder,"bridge.cpp"),bridge,Encoding.UTF8);
                File.WriteAllText(Path.Combine(sourceFolder,"build-bridge.cmd"),command.Replace("proxy.cpp","bridge.cpp"),Encoding.Default);
            }
            }
            var manifest=new XElement("Package",new XAttribute("Format","2"),new XAttribute("Game",a.Game.PathName),new XAttribute("GameHash",a.GameHash),new XAttribute("Architecture",Arch(a.Game)),new XAttribute("Host",c.Name),new XAttribute("Payload",payload),new XAttribute("Startup",startup.ToString().ToLowerInvariant()),new XAttribute("SystemHash",Hash(c.SystemPath)),new XAttribute("Exports",exports.Count),new XAttribute("Placement",placement),new XAttribute("Folder",folder),new XAttribute("Version",AppInfo.Version),new XAttribute("PrimaryProxy",folder.Length>0?Path.Combine(folder,c.Name):c.Name),new XAttribute("OriginalMode",originalMode),new XAttribute("SourcePatch",a.Patch.PathName),new XAttribute("SourcePatchHash",a.PatchHash));
            var files=new List<string>{"winmm.dll",folder.Length>0?Path.Combine(folder,c.Name):c.Name,folder.Length>0?Path.Combine(folder,payload):payload};if(folder.Length>0)files.Add(c.Name);
            foreach(var fontResource in FontResources(a.Patch.PathName,root)){
                string rel=folder.Length>0?Path.Combine(folder,fontResource.Key):fontResource.Key;
                File.Copy(fontResource.Value,Path.Combine(dest,rel),true);files.Add(rel);
                manifest.Add(new XElement("Resource",new XAttribute("Name",fontResource.Key),new XAttribute("Source",fontResource.Value),new XAttribute("Path",rel)));
                log("保留補丁字型資源："+rel);
            }
            foreach(string name in files)manifest.Add(new XElement("File",new XAttribute("Path",name),new XAttribute("Hash",Hash(Path.Combine(dest,name)))));
            if(preset!=null)manifest.Add(preset.Xml());
            new XDocument(manifest).Save(Path.Combine(dest,"package.xml"));
            log("完成："+dest+"\n匯出表已核對："+exports.Count+" 個，名稱與序號一致。"); return dest;
        } finally { Directory.Delete(temp,true); }
    }
}
}
