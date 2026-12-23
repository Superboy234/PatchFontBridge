using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;

namespace WinmmProxyMaker {

/// <summary>
/// Turns the generic template DLL into a forwarding proxy for one system DLL by appending a read-only
/// ".pfb" section: configuration, slot table and an export directory that mirrors the system DLL.
/// The runtime side is src/native/proxy.cpp.
/// </summary>
static class ProxyImage {
    const uint ConfigMagic = 0x43424650, ConfigVersion = 1;          // "PFBC"
    const uint DescriptorMagic = 0x54424650, DescriptorVersion = 1;  // "PFBT"
    const uint SlotByOrdinal = 0x80000000, SlotForwarded = 0x40000000;
    const int ConfigSize = 32, ExportDirectorySize = 40, SectionHeaderSize = 40;
    const uint InitializedData = 0x40, Readable = 0x40000000;

    static readonly Encoding latin1 = Encoding.GetEncoding(28591);
    static readonly Dictionary<ushort, byte[]> templates = new Dictionary<ushort, byte[]>();

    /// <summary>The template built into this program for an architecture.</summary>
    public static byte[] Template(ushort machine) {
        lock (templates) {
            byte[] bytes;
            if (templates.TryGetValue(machine, out bytes)) return bytes;
            string arch = machine == 0x14C ? "x86" : "x64";
            using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("proxy." + arch + ".proxy.dll")) {
                if (stream == null) throw new InvalidDataException(L.T("程式缺少代理範本：", "This build has no proxy template for ") + arch);
                using (var buffer = new MemoryStream()) {
                    stream.CopyTo(buffer);
                    bytes = buffer.ToArray();
                }
            }
            templates[machine] = bytes;
            return bytes;
        }
    }

    /// <summary>Null when a proxy can be generated for this system DLL, otherwise a short localized reason.</summary>
    public static string Unsupported(string host, Pe systemDll) {
        if (string.Equals(host, "winmm.dll", StringComparison.OrdinalIgnoreCase))
            return L.T("保留給 SimpleFontHook 使用", "reserved for SimpleFontHook");
        try {
            int slots;
            var exports = systemDll.Exports(out slots);
            if (exports.Count == 0) return L.T("沒有匯出函式", "it exports no functions");
            if (exports.Any(e => e.Data)) return L.T("包含資料匯出，無法轉送", "it exports data, which cannot be forwarded");
            int needed = exports.Select(e => e.Slot).Distinct().Count();
            uint capacity = new Layout(Template(systemDll.Machine)).SlotCount;
            if (needed > capacity)
                return L.T("匯出函式過多（", "it exports too many functions (") + needed + " > " + capacity + L.T("）", ")");
            return null;
        } catch (InvalidDataException e) {
            return e.Message;
        }
    }

    /// <summary>
    /// Returns a finished proxy DLL. host is the file name in the system directory, payload the patch's
    /// path relative to the proxy.
    /// </summary>
    public static byte[] Create(byte[] template, Pe systemDll, string host, string payload, StartupMode startup) {
        int slots;
        var exports = systemDll.Exports(out slots);
        var layout = new Layout(template);
        if (layout.Machine != systemDll.Machine) throw new InvalidDataException(L.T("代理範本與系統 DLL 的位元數不同", "The proxy template and the system DLL have different architectures"));
        if (exports.Count == 0 || exports.Any(e => e.Data)) throw new InvalidDataException(L.T("此系統 DLL 無法產生代理：", "No proxy can be generated for this system DLL: ") + host);

        // Only real functions take a template slot; gaps between ordinals do not.
        var functions = exports.GroupBy(e => e.Slot).OrderBy(g => g.Key).ToList();
        if (functions.Count > layout.SlotCount) throw new InvalidDataException(L.T("匯出函式過多：", "Too many exported functions: ") + host);

        uint exportStart, exportSize;
        byte[] content = BuildSection(layout, exports, functions, slots, host, payload, startup, out exportStart, out exportSize);
        byte[] image = Append(layout, template, content, exportStart, exportSize);
        Verify(image, exports, slots, systemDll.Machine, host);
        return image;
    }

    static byte[] BuildSection(Layout layout, List<Export> exports, List<IGrouping<int, Export>> functions, int slots,
            string host, string payload, StartupMode startup, out uint exportStart, out uint exportSize) {
        uint origin = layout.NextRva;
        byte[] hostText = Encoding.Unicode.GetBytes(host + "\0"), payloadText = Encoding.Unicode.GetBytes(payload + "\0");
        byte[] dllName = latin1.GetBytes(Path.GetFileName(host) + "\0");
        // The loader looks names up by binary search in byte order.
        var named = exports.Where(e => e.Name != null).OrderBy(e => e.Name, StringComparer.Ordinal).ToList();

        uint slotTable = ConfigSize;
        uint hostOffset = slotTable + (uint)functions.Count * 4;
        uint payloadOffset = hostOffset + (uint)hostText.Length;
        uint directory = Align(payloadOffset + (uint)payloadText.Length, 4);
        uint addresses = directory + ExportDirectorySize;
        uint namePointers = addresses + (uint)slots * 4;
        uint nameOrdinals = namePointers + (uint)named.Count * 4;
        uint dllNameOffset = nameOrdinals + (uint)named.Count * 2;
        uint strings = dllNameOffset + (uint)dllName.Length;

        var nameOffsets = new Dictionary<Export, uint>();
        uint end = strings;
        foreach (var e in named) {
            nameOffsets[e] = end;
            end += (uint)e.Name.Length + 1;
        }

        var bytes = new byte[end];
        uint[] config = {
            ConfigMagic, ConfigVersion, ModeCode(startup), (uint)functions.Count,
            origin + slotTable, origin + hostOffset, origin + payloadOffset, 0
        };
        for (int i = 0; i < config.Length; i++) Put32(bytes, (uint)i * 4, config[i]);
        hostText.CopyTo(bytes, hostOffset);
        payloadText.CopyTo(bytes, payloadOffset);

        for (int i = 0; i < functions.Count; i++) {
            var first = functions[i].First();
            uint entry = first.Name == null ? SlotByOrdinal | first.Ordinal : origin + nameOffsets[first];
            if (first.Forwarded) entry |= SlotForwarded;
            Put32(bytes, slotTable + (uint)i * 4, entry);
            Put32(bytes, addresses + (uint)first.Slot * 4, layout.StubsRva + (uint)i * layout.StubSize);
        }

        Put32(bytes, directory + 12, origin + dllNameOffset);
        Put32(bytes, directory + 16, (uint)(exports[0].Ordinal - exports[0].Slot));
        Put32(bytes, directory + 20, (uint)slots);
        Put32(bytes, directory + 24, (uint)named.Count);
        Put32(bytes, directory + 28, origin + addresses);
        Put32(bytes, directory + 32, origin + namePointers);
        Put32(bytes, directory + 36, origin + nameOrdinals);
        dllName.CopyTo(bytes, dllNameOffset);
        for (int i = 0; i < named.Count; i++) {
            uint offset = nameOffsets[named[i]];
            Put32(bytes, namePointers + (uint)i * 4, origin + offset);
            Put16(bytes, nameOrdinals + (uint)i * 2, (ushort)named[i].Slot);
            latin1.GetBytes(named[i].Name).CopyTo(bytes, offset);
        }
        exportStart = origin + directory;
        exportSize = end - directory;
        return bytes;
    }

    static uint ModeCode(StartupMode startup) {
        switch (startup) {
            case StartupMode.Entry: return 0;
            case StartupMode.Deferred: return 1;
            case StartupMode.Early: return 2;
            default: throw new ArgumentOutOfRangeException("startup");
        }
    }

    static byte[] Append(Layout layout, byte[] template, byte[] content, uint exportStart, uint exportSize) {
        uint rawStart = Align((uint)template.Length, layout.FileAlignment);
        uint rawSize = Align((uint)content.Length, layout.FileAlignment);
        var image = new byte[rawStart + rawSize];
        template.CopyTo(image, 0);
        content.CopyTo(image, rawStart);

        uint header = layout.SectionTableEnd;
        Encoding.ASCII.GetBytes(".pfb").CopyTo(image, header);
        Put32(image, header + 8, (uint)content.Length);
        Put32(image, header + 12, layout.NextRva);
        Put32(image, header + 16, rawSize);
        Put32(image, header + 20, rawStart);
        Put32(image, header + 36, InitializedData | Readable);

        Put16(image, layout.Header + 6, (ushort)(layout.SectionCount + 1));
        Put32(image, layout.Optional + 8, Get32(image, layout.Optional + 8) + rawSize);
        Put32(image, layout.Optional + 56, Align(layout.NextRva + (uint)content.Length, layout.SectionAlignment));
        Put32(image, layout.Directories, exportStart);
        Put32(image, layout.Directories + 4, exportSize);
        Put32(image, layout.Optional + 64, Checksum(image, layout.Optional + 64));
        return image;
    }

    /// <summary>Reads the result back and compares it with the system DLL.</summary>
    static void Verify(byte[] image, List<Export> expected, int expectedSlots, ushort machine, string host) {
        int slots;
        var made = new Pe(image, host);
        var actual = made.Exports(out slots);
        Func<Export, string> key = e => e.Ordinal + "|" + e.Name;
        if (made.Machine != machine || slots != expectedSlots || actual.Count != expected.Count
                || actual.Any(e => e.Data || e.Forwarded) || !new HashSet<string>(actual.Select(key)).SetEquals(expected.Select(key)))
            throw new InvalidDataException(L.T("代理的匯出表與系統 DLL 不符：", "The generated export table does not match the system DLL: ") + host);
    }

    /// <summary>The checksum in the optional header: a folded 16-bit sum plus the file size.</summary>
    static uint Checksum(byte[] image, uint checksumOffset) {
        ulong sum = 0;
        for (uint i = 0; i < image.Length; i += 2) {
            if (i == checksumOffset || i == checksumOffset + 2) continue;
            sum += (uint)(image[i] | (i + 1 < image.Length ? image[i + 1] << 8 : 0));
        }
        while (sum >> 16 != 0) sum = (sum & 0xFFFF) + (sum >> 16);
        return (uint)sum + (uint)image.Length;
    }

    static uint Align(uint value, uint alignment) { return (value + alignment - 1) / alignment * alignment; }

    static ushort Get16(byte[] b, uint offset) { return BitConverter.ToUInt16(b, (int)offset); }
    static uint Get32(byte[] b, uint offset) { return BitConverter.ToUInt32(b, (int)offset); }
    static void Put16(byte[] b, uint offset, ushort value) { BitConverter.GetBytes(value).CopyTo(b, offset); }
    static void Put32(byte[] b, uint offset, uint value) { BitConverter.GetBytes(value).CopyTo(b, offset); }

    /// <summary>Header positions of a template, and the descriptor it exports (src/native/stubs-*.asm).</summary>
    sealed class Layout {
        public readonly uint Header, Optional, Directories, SectionTableEnd, NextRva;
        public readonly uint FileAlignment, SectionAlignment;
        public readonly uint SlotCount, StubsRva, StubSize;
        public readonly ushort Machine, SectionCount;

        public Layout(byte[] template) {
            try {
                Header = Get32(template, 0x3C);
                Machine = Get16(template, Header + 4);
                SectionCount = Get16(template, Header + 6);
                Optional = Header + 24;
                Directories = Optional + (Machine == 0x14C ? 96u : 112u);
                SectionAlignment = Get32(template, Optional + 32);
                FileAlignment = Get32(template, Optional + 36);
                NextRva = Get32(template, Optional + 56);
                uint table = Optional + Get16(template, Header + 20);
                SectionTableEnd = table + SectionCount * (uint)SectionHeaderSize;

                uint directory = ToOffset(template, table, Get32(template, Directories));
                uint descriptor = ToOffset(template, table, Get32(template, ToOffset(template, table, Get32(template, directory + 28))));
                SlotCount = Get32(template, descriptor + 8);
                StubsRva = Get32(template, descriptor + 12);
                StubSize = Get32(template, descriptor + 16);

                bool room = SectionTableEnd + SectionHeaderSize <= Get32(template, Optional + 60);
                for (uint i = 0; room && i < SectionHeaderSize; i++) room = template[SectionTableEnd + i] == 0;
                bool signed = Get32(template, Directories + 4 * 8) != 0;
                if (!room || signed || Get32(template, descriptor) != DescriptorMagic || Get32(template, descriptor + 4) != DescriptorVersion)
                    throw Damaged();
            } catch (ArgumentException) {
                throw Damaged();
            } catch (IndexOutOfRangeException) {
                throw Damaged();
            }
        }

        uint ToOffset(byte[] template, uint table, uint rva) {
            for (uint i = 0; i < SectionCount; i++) {
                uint section = table + i * SectionHeaderSize, start = Get32(template, section + 12);
                if (rva >= start && rva - start < Get32(template, section + 16)) return rva - start + Get32(template, section + 20);
            }
            throw Damaged();
        }

        static InvalidDataException Damaged() {
            return new InvalidDataException(L.T("代理範本損壞", "The proxy template is damaged"));
        }
    }
}
}
