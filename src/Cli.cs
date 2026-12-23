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
static class Program {
    [STAThread] static int Main(string[] args) {
        if(args.Length==0){GuiBootstrap.EnableDpi();Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);Application.Run(new MainForm());return 0;}
        try {
            if(args[0]=="analyze" && args.Length==2){var a=Core.AnalyzeGame(args[1]);Console.WriteLine(Core.Arch(a.Game));foreach(var c in a.Candidates)Console.WriteLine(c);return 0;}
            if(args[0]=="status" && args.Length==2){string reason;bool good=Integration.Loaded(args[1],out reason);Console.WriteLine(reason);return good?0:1;}
            if(args[0]=="apply" && args.Length==3){Integration.ApplyPreset(args[1],FontPreset.Read(XDocument.Load(args[2]).Root),Console.WriteLine);return 0;}
            if(args[0]=="analyze" && args.Length==3) {var a=Core.Analyze(args[1],args[2]);Console.WriteLine(Core.Arch(a.Game));foreach(var c in a.Candidates)Console.WriteLine(c);return 0;}
            if(args[0]=="build" && args.Length>=5) {string placement="root",mode="bak";var startup=StartupMode.Entry;FontPreset preset=null;for(int i=5;i<args.Length;i++){if(args[i]=="--early")startup=StartupMode.Early;else if(args[i]=="--placement"&&i+1<args.Length)placement=args[++i];else if(args[i]=="--original"&&i+1<args.Length)mode=args[++i];else if(args[i]=="--preset"&&i+1<args.Length)preset=FontPreset.Read(XDocument.Load(args[++i]).Root);else throw new Exception("未知建置選項："+args[i]);}var a=Core.Analyze(args[1],args[2]);var c=a.Candidates.FirstOrDefault(x=>string.Equals(x.Name,args[3],StringComparison.OrdinalIgnoreCase));if(c==null)throw new Exception("指定入口不在支援的靜態匯入候選中");Console.WriteLine(Core.Build(a,c,args[4],startup,Console.WriteLine,placement,mode,preset));return 0;}
            if(args[0]=="install"&&args.Length==2){Core.Install(Path.GetFullPath(args[1]),Console.WriteLine);return 0;}
            if(args[0]=="restore"&&args.Length==2){Core.Restore(Path.GetFullPath(args[1]),Console.WriteLine);return 0;}
            Console.WriteLine("PatchFontBridge.exe\nanalyze <game.exe> <patch.dll>\nbuild <game.exe> <patch.dll> <host.dll> <output-folder> [--early] [--placement root|dll|patch|translation] [--original bak|delete] [--preset preset.xml]\ninstall <package-folder>\nrestore <game-folder\\WinmmProxyMaker-install.xml>");return 2;
        }catch(Exception e){Console.Error.WriteLine(e.Message);return 1;}
    }
}
}
