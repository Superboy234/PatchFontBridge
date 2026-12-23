using System;
using System.IO;
using System.Xml.Linq;

namespace WinmmProxyMaker {
/// <summary>Records from before 1.1 have no Format and list plain file names in the game folder.</summary>
static class LegacyInstall {
    /// <summary>Rewrites such a record, in memory only, to the Format 2 layout the rest of the tool reads.</summary>
    public static void Convert(XElement record) {
        string root = Path.GetDirectoryName((string)record.Attribute("Game"));
        record.SetAttributeValue("Format", "2");
        foreach (var file in record.Elements("File")) {
            string name = (string)file.Attribute("Name");
            if (string.IsNullOrWhiteSpace(name) || name != Path.GetFileName(name))
                throw new InvalidDataException(L.T("安裝紀錄包含無效檔名：", "The installation record contains an invalid file name: ") + name);
            file.SetAttributeValue("Target", Path.Combine(root, name));
            file.SetAttributeValue("BackupFile", name);
        }
    }
}
}
