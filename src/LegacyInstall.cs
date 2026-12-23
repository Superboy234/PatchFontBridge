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
    static void Stopped(string game) { foreach(var p in Process.GetProcesses()) using(p) { string path=null; try { path=p.MainModule.FileName; } catch(System.ComponentModel.Win32Exception) {} catch(NotSupportedException) {} catch(InvalidOperationException) {} if(string.Equals(path,game,StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("請先關閉遊戲"); } }
    static string SafeChild(string root,string name) { if(name!=Path.GetFileName(name)||string.IsNullOrWhiteSpace(name)) throw new Exception("安裝清單包含無效檔名"); return Path.Combine(root,name); }
    static void AtomicCopy(string source,string target) { string tmp=target+".wpm-"+Guid.NewGuid().ToString("N"); File.Copy(source,tmp); try { if(File.Exists(target)) File.Replace(tmp,target,null); else File.Move(tmp,target); } finally { if(File.Exists(tmp)) File.Delete(tmp); } }
    public static void Install(string package,Action<string> log) {
        Integration.Install(package,log);
    }
    static void LegacyInstall(string package,Action<string> log) {
        var doc=XDocument.Load(Path.Combine(package,"package.xml")); var m=doc.Root; string game=(string)m.Attribute("Game"), root=Path.GetDirectoryName(game); Stopped(game);
        if(Hash(game)!=(string)m.Attribute("GameHash")) throw new Exception("遊戲 EXE 已變更，請重新建立代理");
        string marker=Path.Combine(root,"WinmmProxyMaker-install.xml"); if(File.Exists(marker)) throw new Exception("已有工具安裝紀錄；請先回復再安裝新版本");
        string backup=Path.Combine(root,"WinmmProxyMaker-backups",DateTime.Now.ToString("yyyyMMdd-HHmmss")+"-"+Guid.NewGuid().ToString("N").Substring(0,8)); Directory.CreateDirectory(backup);
        var record=new XElement("Installation",new XAttribute("Game",game),new XAttribute("Backup",backup),new XAttribute("State","pending"));
        foreach(var f in m.Elements("File")) {
            string name=(string)f.Attribute("Name"), source=SafeChild(package,name), target=SafeChild(root,name);
            if(Hash(source)!=(string)f.Attribute("Hash")) throw new Exception("產物已變更："+name);
            bool existed=File.Exists(target); var r=new XElement("File",new XAttribute("Name",name),new XAttribute("InstalledHash",Hash(source)),new XAttribute("Existed",existed));
            if(existed) { File.Copy(target,Path.Combine(backup,name)); r.Add(new XAttribute("OriginalHash",Hash(target))); }
            record.Add(r);
        }
        new XDocument(record).Save(marker);
        try {
            foreach(var f in record.Elements("File")) AtomicCopy(SafeChild(package,(string)f.Attribute("Name")),SafeChild(root,(string)f.Attribute("Name")));
            record.SetAttributeValue("State","complete"); new XDocument(record).Save(marker); log("安裝完成。備份："+backup);
        } catch { LegacyRestore(marker,log); throw; }
    }
    public static void Restore(string marker,Action<string> log) {
        Integration.Restore(marker,log);
    }
    public static void LegacyRestore(string marker,Action<string> log) {
        var r=XDocument.Load(marker).Root; string game=(string)r.Attribute("Game"), root=Path.GetDirectoryName(game), backup=(string)r.Attribute("Backup"); Stopped(game);
        string expected=Path.Combine(root,"WinmmProxyMaker-backups")+Path.DirectorySeparatorChar;
        if(!Path.GetFullPath(backup).StartsWith(expected,StringComparison.OrdinalIgnoreCase)) throw new Exception("備份路徑無效");
        foreach(var f in r.Elements("File")) {
            string name=(string)f.Attribute("Name"), target=SafeChild(root,name); bool existed=(bool)f.Attribute("Existed");
            if(File.Exists(target) && Hash(target)!=(string)f.Attribute("InstalledHash") && (!existed || Hash(target)!=(string)f.Attribute("OriginalHash"))) throw new Exception(name+" 在安裝後已被修改，停止回復以保留檔案");
            if(existed && Hash(SafeChild(backup,name))!=(string)f.Attribute("OriginalHash")) throw new Exception("備份已變更："+name);
        }
        foreach(var f in r.Elements("File")) { string name=(string)f.Attribute("Name"), target=SafeChild(root,name); if((bool)f.Attribute("Existed")) AtomicCopy(SafeChild(backup,name),target); else if(File.Exists(target)) File.Delete(target); }
        File.Copy(marker,Path.Combine(backup,"installation.xml"),true); File.Delete(marker); log("回復完成。備份紀錄保留於："+backup);
    }
}
}
