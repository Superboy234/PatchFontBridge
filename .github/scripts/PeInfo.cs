// Minimal PE reader for the CI scripts; independent of the tool so that it can check the tool's inputs. C# 5, ASCII only.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace PatchFontBridgeCi {
public sealed class PeSection { public string Name; public uint Flags, Size; }

public sealed class PeInfo {
    readonly byte[] data;
    readonly List<uint[]> map = new List<uint[]>(); // rva, size, file offset
    readonly int directories;
    readonly bool wide;
    public ushort Machine, Characteristics, Subsystem, DllCharacteristics;
    public string Linker;
    public uint ExportBase;
    public List<PeSection> Sections = new List<PeSection>();
    /// <summary>"ordinal name" or "ordinal (none)", in ordinal order.</summary>
    public List<string> Exports = new List<string>();
    /// <summary>"ordinal name -> target" for exports that are forwarder strings.</summary>
    public List<string> Forwarders = new List<string>();
    /// <summary>Exports outside executable sections; a function proxy cannot stand in for these.</summary>
    public List<string> DataExports = new List<string>();
    public List<string> Imports = new List<string>(), DelayImports = new List<string>();

    public string Architecture { get { return Machine == 0x14c ? "x86" : Machine == 0x8664 ? "x64" : "0x" + Machine.ToString("x"); } }
    public string ExportHash { get { return Sha256(Encoding.ASCII.GetBytes(string.Join("\n", Exports))); } }
    public string FileHash { get { return Sha256(data); } }
    public int Length { get { return data.Length; } }

    public PeInfo(string path) {
        data = File.ReadAllBytes(path);
        int pe = (int)U32(0x3c), optional = pe + 24;
        if (U16(0) != 0x5a4d || U32(pe) != 0x4550) throw new InvalidDataException("Not a PE file: " + path);
        Machine = U16(pe + 4); Characteristics = U16(pe + 22); wide = U16(optional) == 0x20b;
        Linker = data[optional + 2] + "." + data[optional + 3];
        Subsystem = U16(optional + 68); DllCharacteristics = U16(optional + 70);
        directories = optional + (wide ? 112 : 96);
        for (int i = 0, at = optional + U16(pe + 20); i < U16(pe + 6); i++, at += 40) {
            Sections.Add(new PeSection { Name = Encoding.ASCII.GetString(data, at, 8).TrimEnd('\0'), Size = U32(at + 8), Flags = U32(at + 36) });
            map.Add(new[] { U32(at + 12), Math.Max(U32(at + 8), U32(at + 16)), U32(at + 20) });
        }
        ReadExports();
        ReadImports(1, 20, 12, Imports);
        ReadImports(13, 32, 4, DelayImports);
    }

    void ReadExports() {
        uint start = U32(directories), size = U32(directories + 4);
        if (start == 0) return;
        int table = At(start); ExportBase = U32(table + 16);
        var names = new Dictionary<uint, List<string>>();
        for (int i = 0, n = At(U32(table + 32), true), o = At(U32(table + 36), true); i < U32(table + 24); i++) {
            uint slot = U16(o + i * 2); if (!names.ContainsKey(slot)) names[slot] = new List<string>();
            names[slot].Add(Text(U32(n + i * 4)));
        }
        int functions = At(U32(table + 28));
        for (uint slot = 0; slot < U32(table + 20); slot++) {
            uint rva = U32(functions + (int)slot * 4); if (rva == 0) continue;
            List<string> known; if (!names.TryGetValue(slot, out known)) known = new List<string> { "(none)" };
            foreach (string name in known) {
                string entry = (ExportBase + slot) + " " + name; Exports.Add(entry);
                if (rva >= start && rva < start + size) Forwarders.Add(entry + " -> " + Text(rva));
                else if ((Sections[SectionOf(rva)].Flags & 0x20000000) == 0) DataExports.Add(entry);
            }
        }
    }

    void ReadImports(int directory, int stride, int nameAt, List<string> into) {
        uint rva = U32(directories + directory * 8);
        if (rva == 0) return;
        for (int at = At(rva); U32(at + nameAt) != 0; at += stride) into.Add(Text(U32(at + nameAt)).ToLowerInvariant());
        into.Sort(StringComparer.Ordinal);
    }

    int SectionOf(uint rva) {
        for (int i = 0; i < map.Count; i++) if (rva >= map[i][0] && rva - map[i][0] < map[i][1]) return i;
        throw new InvalidDataException("RVA outside every section: " + rva.ToString("x"));
    }
    int At(uint rva, bool optional = false) { if (optional && rva == 0) return 0; var s = map[SectionOf(rva)]; return checked((int)(rva - s[0] + s[2])); }
    string Text(uint rva) { int start = At(rva), end = start; while (data[end] != 0) end++; return Encoding.ASCII.GetString(data, start, end - start); }
    ushort U16(int at) { return BitConverter.ToUInt16(data, at); }
    uint U32(int at) { return BitConverter.ToUInt32(data, at); }
    static string Sha256(byte[] bytes) { using (var sha = SHA256.Create()) return string.Concat(sha.ComputeHash(bytes).Select(b => b.ToString("x2"))); }
}
}
