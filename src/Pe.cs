using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace WinmmProxyMaker {

sealed class Section {
    public uint Va, Size, Raw, RawSize, Flags;
}

/// <summary>One exported name, or one exported ordinal without a name. An ordinal with several names yields several entries.</summary>
sealed class Export {
    public int Slot;
    public ushort Ordinal;
    public string Name;
    /// <summary>The loader resolves this export in another DLL.</summary>
    public bool Forwarded;
    /// <summary>A variable or constant rather than a function, so a jump cannot stand in for it.</summary>
    public bool Data;
}

/// <summary>
/// Reads the import and export tables of a PE file. The file is untrusted: every malformed or oversized
/// structure ends in an InvalidDataException, and the total work per table is limited.
/// </summary>
sealed class Pe {
    const int PageSize = 0x10000, MaxCachedPages = 256;
    const int MaxSections = 96, MaxNameLength = 4096, MaxDlls = 4096, MaxFunctions = 65536;
    const int WorkLimit = 8 * 1024 * 1024;
    const uint Executable = 0x20000000;
    // Name tables are ASCII in practice; Latin-1 keeps any other byte intact.
    static readonly Encoding nameEncoding = Encoding.GetEncoding(28591);

    public readonly ushort Machine;
    public readonly bool IsDll;
    public readonly string PathName;

    readonly byte[] memory;
    readonly Dictionary<long, byte[]> pages = new Dictionary<long, byte[]>();
    readonly long length;
    readonly List<Section> sections = new List<Section>();
    readonly ulong imageBase;
    readonly uint headerSize, exportRva, exportSize, importRva, delayImportRva;
    int workLeft = WorkLimit;

    public Pe(string path) : this(null, Path.GetFullPath(path), LengthOf(path)) {}

    public Pe(byte[] data, string label) : this(data, label, data.Length) {}

    Pe(byte[] data, string label, long size) {
        memory = data;
        PathName = label;
        length = size;

        if (length < 64 || FileU16(0) != 0x5A4D) throw Bad("不是 Windows PE 檔案", "Not a Windows PE file");
        long header = FileU32(0x3C);
        if (FileU32(header) != 0x4550) throw Bad("PE 簽章錯誤", "Invalid PE signature");
        Machine = FileU16(header + 4);
        if (Machine != 0x14C && Machine != 0x8664) throw Bad("只支援 x86 / x64", "Only x86 and x64 files are supported");
        bool x86 = Machine == 0x14C;
        IsDll = (FileU16(header + 22) & 0x2000) != 0;

        long optional = header + 24;
        if (FileU16(optional) != (x86 ? 0x10B : 0x20B)) throw Bad("PE 架構不一致", "The PE headers contradict each other");
        imageBase = x86 ? FileU32(optional + 28) : FileU64(optional + 24);
        uint sectionAlignment = FileU32(optional + 32);
        headerSize = FileU32(optional + 60);
        uint directoryCount = FileU32(optional + (x86 ? 92 : 108));
        long directories = optional + (x86 ? 96 : 112);
        if (directoryCount > 0) {
            exportRva = FileU32(directories);
            exportSize = FileU32(directories + 4);
        }
        if (directoryCount > 1) importRva = FileU32(directories + 8);
        if (directoryCount > 13) delayImportRva = FileU32(directories + 13 * 8);

        int count = FileU16(header + 6);
        if (count > MaxSections) throw Bad("PE 區段過多", "Too many PE sections");
        long table = optional + FileU16(header + 20);
        for (int i = 0; i < count; i++) {
            long entry = table + i * 40;
            uint raw = FileU32(entry + 20), rawSize = FileU32(entry + 16);
            // The loader rounds the file offset down to a sector for normally aligned images.
            if (sectionAlignment >= 0x1000) raw &= ~0x1FFu;
            // It maps whole pages of the virtual size, however much data the file has for the section.
            uint mapped = FileU32(entry + 8), alignment = Math.Max(sectionAlignment, 0x1000);
            if (mapped == 0) mapped = rawSize;
            sections.Add(new Section {
                Va = FileU32(entry + 12), Size = (uint)Math.Min(uint.MaxValue, (mapped + (ulong)alignment - 1) / alignment * alignment),
                RawSize = rawSize, Raw = raw, Flags = FileU32(entry + 36)
            });
        }
    }

    /// <summary>Functions imported when the program starts, by DLL name. Ordinals are written as "#12".</summary>
    public Dictionary<string, List<string>> Imports() {
        workLeft = WorkLimit;
        var result = NewImportMap();
        if (importRva == 0) return result;
        for (int i = 0; i < MaxDlls; i++) {
            long descriptor = importRva + i * 20L;
            uint lookup = U32(descriptor), name = U32(descriptor + 12), addresses = U32(descriptor + 16);
            if (name == 0 || addresses == 0) return result;
            // Like the loader: files from old linkers have no usable lookup table.
            AddImports(result, name, lookup < headerSize ? addresses : lookup, 0);
        }
        throw Bad("PE 匯入表過長", "The import table is too long");
    }

    /// <summary>Functions imported on first use (delay-loaded DLLs), in the same form as Imports().</summary>
    public Dictionary<string, List<string>> DelayImports() {
        workLeft = WorkLimit;
        var result = NewImportMap();
        if (delayImportRva == 0) return result;
        for (int i = 0; i < MaxDlls; i++) {
            long descriptor = delayImportRva + i * 32L;
            uint attributes = U32(descriptor), name = U32(descriptor + 4), lookup = U32(descriptor + 16);
            if (name == 0) return result;
            // Visual C++ 6 stored virtual addresses here instead of RVAs.
            ulong origin = (attributes & 1) != 0 ? 0 : imageBase;
            AddImports(result, ToRva(name, origin), lookup == 0 ? 0 : ToRva(lookup, origin), origin);
        }
        throw Bad("PE 延遲匯入表過長", "The delay-load import table is too long");
    }

    /// <summary>Exports ordered by slot; slots is the size of the export address table including gaps.</summary>
    public List<Export> Exports(out int slots) {
        workLeft = WorkLimit;
        if (exportRva == 0) throw Bad("DLL 沒有匯出表", "The DLL has no export table");
        uint firstOrdinal = U32(exportRva + 16L), count = U32(exportRva + 20L), nameCount = U32(exportRva + 24L);
        uint functions = U32(exportRva + 28L), names = U32(exportRva + 32L), nameSlots = U32(exportRva + 36L);
        if (count == 0 || count > MaxFunctions || nameCount > MaxFunctions || (ulong)firstOrdinal + count > MaxFunctions)
            throw Bad("匯出序號超出支援範圍", "The export ordinals are out of range");
        slots = (int)count;

        var namesBySlot = new Dictionary<int, List<string>>();
        for (int i = 0; i < nameCount; i++) {
            int slot = U16(nameSlots + i * 2L);
            if (slot >= count) throw Bad("匯出表包含無效序號", "The export table contains an invalid ordinal");
            List<string> list;
            if (!namesBySlot.TryGetValue(slot, out list)) namesBySlot[slot] = list = new List<string>();
            list.Add(Text(U32(names + i * 4L)));
        }

        var exports = new List<Export>();
        for (int slot = 0; slot < count; slot++) {
            uint target = U32(functions + slot * 4L);
            if (target == 0) continue;
            bool forwarded = target >= exportRva && (ulong)target < (ulong)exportRva + exportSize;
            bool function = forwarded || IsExecutable(target);
            List<string> list;
            if (!namesBySlot.TryGetValue(slot, out list)) list = new List<string> { null };
            foreach (string name in list) {
                exports.Add(new Export {
                    Slot = slot, Ordinal = (ushort)(firstOrdinal + slot), Name = name, Forwarded = forwarded, Data = !function || IsGuid(name)
                });
            }
        }
        return exports;
    }

    static Dictionary<string, List<string>> NewImportMap() {
        return new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Reads one DLL's lookup table. origin is subtracted from the name pointers (0 when they are RVAs).</summary>
    void AddImports(Dictionary<string, List<string>> result, long nameRva, long lookupRva, ulong origin) {
        string dll = Text(nameRva);
        List<string> names;
        // Some linkers write several descriptors for the same DLL.
        if (!result.TryGetValue(dll, out names)) result[dll] = names = new List<string>();
        if (lookupRva == 0) return;
        bool x86 = Machine == 0x14C;
        ulong ordinalFlag = x86 ? 0x80000000UL : 0x8000000000000000UL;
        for (int i = 0; i < MaxFunctions; i++) {
            ulong entry = x86 ? U32(lookupRva + i * 4L) : U64(lookupRva + i * 8L);
            if (entry == 0) return;
            if ((entry & ordinalFlag) != 0) names.Add("#" + (entry & 0xFFFF));
            else names.Add(Text(ToRva(entry, origin) + 2));
        }
        throw Bad("PE 匯入表過長", "The import table is too long");
    }

    long ToRva(ulong address, ulong origin) {
        if (address < origin || address - origin > uint.MaxValue) throw BadRange();
        return (long)(address - origin);
    }

    /// <summary>Some x86 system DLLs keep exported GUIDs in the code section, where only the name gives them away.</summary>
    static bool IsGuid(string name) {
        return name != null && (name.StartsWith("IID_", StringComparison.Ordinal) || name.StartsWith("CLSID_", StringComparison.Ordinal)
            || name.StartsWith("LIBID_", StringComparison.Ordinal) || name.StartsWith("DIID_", StringComparison.Ordinal));
    }

    bool IsExecutable(uint rva) {
        foreach (var s in sections) if (rva >= s.Va && rva - s.Va < s.Size) return (s.Flags & Executable) != 0;
        return false;
    }

    // Access by RVA, as the loaded image would look.

    string Text(long rva) {
        var bytes = new List<byte>();
        for (;;) {
            byte value = ByteAt(rva + bytes.Count);
            if (value == 0) return nameEncoding.GetString(bytes.ToArray());
            if (bytes.Count == MaxNameLength) throw Bad("PE 字串格式錯誤", "A name in the PE file is too long");
            bytes.Add(value);
        }
    }

    ushort U16(long rva) { return (ushort)(ByteAt(rva) | ByteAt(rva + 1) << 8); }
    uint U32(long rva) { return U16(rva) | (uint)U16(rva + 2) << 16; }
    ulong U64(long rva) { return U32(rva) | (ulong)U32(rva + 4) << 32; }

    byte ByteAt(long rva) {
        if (--workLeft < 0) throw Bad("PE 匯入或匯出表過大", "The import or export table is too large");
        foreach (var s in sections) {
            if (rva < s.Va || rva - s.Va >= s.Size) continue;
            long offset = rva - s.Va;
            return offset < s.RawSize ? FileByte(s.Raw + offset) : (byte)0;
        }
        if (rva >= 0 && rva < headerSize) return FileByte(rva);
        throw BadRange();
    }

    // Access by file offset. Files are read in pages because some games ship executables of several gigabytes.

    ushort FileU16(long offset) { return (ushort)(FileByte(offset) | FileByte(offset + 1) << 8); }
    uint FileU32(long offset) { return FileU16(offset) | (uint)FileU16(offset + 2) << 16; }
    ulong FileU64(long offset) { return FileU32(offset) | (ulong)FileU32(offset + 4) << 32; }

    byte FileByte(long offset) {
        if (offset < 0 || offset >= length) throw BadRange();
        if (memory != null) return memory[offset];
        byte[] page;
        long index = offset / PageSize;
        if (!pages.TryGetValue(index, out page)) page = LoadPage(index);
        int position = (int)(offset % PageSize);
        if (position >= page.Length) throw BadRange();
        return page[position];
    }

    static long LengthOf(string path) {
        long result = 0;
        FileOps.Retry(path, () => { using (var file = FileOps.Open(path)) result = file.Length; });
        return result;
    }

    byte[] LoadPage(long index) {
        if (pages.Count >= MaxCachedPages) pages.Clear();
        long start = index * PageSize;
        var page = new byte[(int)Math.Min(PageSize, length - start)];
        int filled = 0;
        FileOps.Retry(PathName, () => {
            using (var file = FileOps.Open(PathName)) {
                file.Position = start;
                filled = 0;
                int read;
                while (filled < page.Length && (read = file.Read(page, filled, page.Length - filled)) > 0) filled += read;
            }
        });
        if (filled < page.Length) Array.Resize(ref page, filled);
        pages[index] = page;
        return page;
    }

    InvalidDataException BadRange() {
        return Bad("PE 檔案不完整或已損壞", "The PE file is truncated or damaged");
    }

    InvalidDataException Bad(string zh, string en) {
        return new InvalidDataException(L.T(zh + "：", en + ": ") + PathName);
    }
}
}
