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
sealed class Candidate { public string Name, SystemPath, Evidence; public override string ToString(){return Name+" — "+Evidence;} }
sealed class Analysis { public Pe Game, Patch; public string GameHash, PatchHash; public List<Candidate> Candidates=new List<Candidate>(); public List<SkippedHost> Skipped=new List<SkippedHost>(); }
static partial class Core {
    static readonly string[] supported={"version.dll","dinput8.dll","dinput.dll","dsound.dll","ddraw.dll","d3d8.dll","d3d9.dll","d3d11.dll","dxgi.dll","xinput1_3.dll","xinput1_4.dll","wininet.dll","winhttp.dll"};
    public static string Hash(string path) { using(var sha=SHA256.Create()) using(var f=File.OpenRead(path)) return BitConverter.ToString(sha.ComputeHash(f)).Replace("-","").ToLowerInvariant(); }
    public static string Arch(Pe p) { return p.Machine==0x14c?"x86":"x64"; }
    public static string FontHint(Analysis a) {
        string root=Path.GetDirectoryName(a.Game.PathName), ini=Path.Combine(root,"FontHook.ini"), log=Path.Combine(root,"FontHook.trace.log");
        var hints=new List<string>();
        if(File.Exists(ini) && File.ReadLines(ini).Any(s=>s.Trim()=="PickerShowOnStartup=1")) hints.Add("SimpleFontHook 設為啟動時顯示選擇器。若彈出多個視窗，可將 PickerShowOnStartup 設為 0，再使用快捷鍵開啟。");
        if(File.Exists(log)) { string line=File.ReadLines(log).LastOrDefault(s=>s.Contains("Registered toggle hotkey"));if(line!=null)hints.Add("上次紀錄的快捷鍵："+line.Substring(line.IndexOf("Registered toggle hotkey")+"Registered toggle hotkey".Length).Trim()); }
        string winmm=Path.Combine(root,"winmm.dll");
        if(File.Exists(winmm) && Hash(winmm)==a.PatchHash) hints.Add("根目錄的 winmm.dll 與選取的補丁是同一檔案；另外載入副本可能產生重複 hook／視窗。");
        return string.Join("\n",hints);
    }
    static string SystemPath(string name, ushort machine) {
        string windir=Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        string dir=machine==0x14c && Environment.Is64BitOperatingSystem?"SysWOW64":(!Environment.Is64BitProcess && Environment.Is64BitOperatingSystem?"Sysnative":"System32");
        return Path.Combine(windir,dir,name);
    }
    static bool Known(string name) {
        if(name.StartsWith("api-ms-",StringComparison.OrdinalIgnoreCase)||name.StartsWith("ext-ms-",StringComparison.OrdinalIgnoreCase)) return true;
        using(var k=Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Session Manager\KnownDLLs")) {
            if(k!=null) foreach(string n in k.GetValueNames()) if(string.Equals(Convert.ToString(k.GetValue(n)),name,StringComparison.OrdinalIgnoreCase)) return true;
        } return false;
    }
    public static Analysis Analyze(string game,string patch) {var a=AnalyzeGame(game);BindPatch(a,patch);return a;}
    public static void BindPatch(Analysis a,string patch){a.Patch=new Pe(patch);if(!a.Patch.IsDll)throw new Exception("請選擇漢化 DLL");if(a.Game.Machine!=a.Patch.Machine)throw new Exception("遊戲與補丁位元數不同");a.PatchHash=Hash(patch);}
    public static Analysis AnalyzeGame(string game) {
        var a=new Analysis {Game=new Pe(game)};
        if(a.Game.IsDll)throw new Exception("請選擇遊戲 EXE");
        a.GameHash=Hash(game);
        var visited=new HashSet<string>(StringComparer.OrdinalIgnoreCase); string root=Path.GetDirectoryName(a.Game.PathName);
        Action<Pe,string,int> scan=null;
        scan=(pe,chain,depth)=>{
            if(depth>8 || !visited.Add(pe.PathName)) return;
            foreach(var pair in pe.Imports()) {
                string n=pair.Key.ToLowerInvariant(); if(Path.GetFileName(n)!=n) continue;
                if(supported.Contains(n) && !Known(n)) {
                    string sys=SystemPath(n,a.Game.Machine);
                    if(File.Exists(sys) && !a.Candidates.Any(c=>c.Name==n)) {
                        var sp=new Pe(sys); if(sp.Machine!=a.Game.Machine) continue;
                        int slots; var es=sp.Exports(out slots);
                        if(Environment.GetEnvironmentVariable("PFB_PREPARE_PROXIES")!="1") {
                            using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("proxy."+Arch(a.Game)+"."+n)) {
                                if(stream==null)continue;
                                using(var memory=new MemoryStream()) {
                                    stream.CopyTo(memory);int ps;var provided=new Pe(memory.ToArray(),n).Exports(out ps);
                                    if(provided.Count!=es.Count||es.Any(e=>!provided.Any(p=>p.Name==e.Name&&p.Ordinal==e.Ordinal)))continue;
                                }
                            }
                        }
                        foreach(var api in pair.Value) if(!es.Any(e=>api.StartsWith("#")?"#"+e.Ordinal==api:e.Name==api)) throw new InvalidDataException(n+" 缺少遊戲要求的 API："+api);
                        a.Candidates.Add(new Candidate{Name=n,SystemPath=sys,Evidence=chain});
                    }
                }
                string local=Path.Combine(root,pair.Key);
                if(File.Exists(local) && n!="winmm.dll" && !supported.Contains(n)) {
                    var lp=new Pe(local); if(lp.Machine==a.Game.Machine) scan(lp,chain+" → "+pair.Key,depth+1);
                }
            }
        };
        scan(a.Game,Path.GetFileName(game),0);
        a.Candidates=a.Candidates.OrderBy(c=>c.Name=="version.dll"?0:1).ThenBy(c=>c.Name).ToList();
        return a;
    }
    static readonly string[] fontHookHashes={"2007a498181e1c6f7d36600e5dbb5dcedfa01b9583b129b9136e56924d219684","9e46b7532d8d029755cf702928b562f14d5afa403e1286b8ad49561cee5f8191","454cfcb97a6da41a23fd566e0e3453cb90ce5ce01d293c3a316a186223fa17b7"};
    /// <summary>True when the file is SimpleFontHook itself rather than a localization patch.</summary>
    public static bool IsFontHook(string file) {
        string hash=Hash(file); if(fontHookHashes.Contains(hash)) return true;
        foreach(string arch in new[]{"x86","x64"}) using(var sha=SHA256.Create()) if(BitConverter.ToString(sha.ComputeHash(Integration.FontBinary(arch))).Replace("-","").ToLowerInvariant()==hash) return true;
        return false;
    }
    /// <summary>Likely localization patches near the game, best guess first.</summary>
    public static List<PatchCandidate> FindPatches(Analysis a) {
        string root=Path.GetDirectoryName(a.Game.PathName); var found=new List<PatchCandidate>();
        foreach(string file in new[]{Path.Combine(root,"winmm.dll"),Path.Combine(root,"dll","winmm.dll"),Path.Combine(root,"cn patch","winmm.dll")})
            if(File.Exists(file) && !IsFontHook(file)) found.Add(new PatchCandidate{Path=file,Evidence="winmm.dll"});
        return found;
    }
}
}
