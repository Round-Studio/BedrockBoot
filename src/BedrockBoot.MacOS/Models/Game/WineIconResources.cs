/*
 * BedrockBoot - A launcher for Minecraft Bedrock Edition.
 * Copyright (C) 2025-2026 Round-Studio
 *
 * This program is free software: you can redistribute it and/or modify
 * it under the terms of the GNU General Public License as published by
 * the Free Software Foundation, either version 3 of the License, or
 * (at your option) any later version.
 *
 * This program is distributed in the hope that it will be useful,
 * but WITHOUT ANY WARRANTY; without even the implied warranty of
 * MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
 * GNU General Public License for more details.
 *
 * You should have received a copy of the GNU General Public License
 * along with this program.  If not, see <https://www.gnu.org/licenses/>.
 */

using System.Buffers.Binary;
using System.Text;
using PeNet.FileParser;
using PeNet.Header.Pe;

namespace BedrockBoot.MacOS.Models.Game;

/// <summary>Locates existing, independently owned icon bytes; never edits a PE structure.</summary>
internal static class WineIconResources
{
    internal sealed record Slot(long Offset, byte[] Data);

    private const int MaxResourceSize = 16 * 1024 * 1024;
    private const int MaxEntries = 4096;
    private const int MaxIconSize = 300 * 1024;
    private readonly record struct Range(long Start, long Length)
    {
        internal long End => Start + Length;
        internal bool Overlaps(Range other) => Start < other.End && other.Start < End;
    }
    private sealed record Section(long Rva, long VirtualSize, Range Raw);
    private sealed record Resource(uint? Type, uint? Name, int NameDirectory, int Offset, int Length);
    private readonly record struct Frame(int Size, uint Length);

    /// <summary>
    /// Reads the first RT_GROUP_ICON name, including every group/icon language variant.
    /// Unsupported or ambiguous layouts fail closed before any slots are returned.
    /// The caller retains ownership of the stream and its position is preserved.
    /// </summary>
    internal static IReadOnlyList<Slot> Read(Stream stream)
    {
        if (!stream.CanRead || !stream.CanSeek)
            throw Invalid("A readable, seekable PE stream is required.");
        var position = stream.Position;
        try
        {
            return ReadCore(stream);
        }
        finally
        {
            stream.Position = position;
        }
    }

    private static IReadOnlyList<Slot> ReadCore(Stream stream)
    {
        // PeFile eagerly invokes its permissive resource parser. Use PeNet's header
        // views on a bounded snapshot instead, so untrusted trees are never parsed twice.
        var dos = ReadAt(stream, 0, 64);
        if (U16(dos, 0) != 0x5a4d) throw Invalid("Missing DOS signature.");
        var ntOffset = U32(dos, 0x3c);
        if (ntOffset is < 64 or > 1024 * 1024) throw Invalid("Invalid NT header offset.");
        var prefix = ReadAt(stream, ntOffset, 26);
        var sectionCount = U16(prefix, 6);
        var optionalSize = U16(prefix, 20);
        var magic = U16(prefix, 24);
        if (U32(prefix, 0) != 0x4550 || sectionCount is 0 or > 96 ||
            (magic != 0x10b && magic != 0x20b) || optionalSize < (magic == 0x10b ? 224 : 240))
            throw Invalid("Unsupported PE headers.");
        var sectionTable = (long)ntOffset + 24 + optionalSize;
        var headerEnd = sectionTable + sectionCount * 40;
        if (headerEnd > 1024 * 1024) throw Invalid("PE headers are too large.");
        using var raw = new BufferFile(ReadAt(stream, 0, (int)headerEnd));
        var nt = new ImageNtHeaders(raw, ntOffset);
        var optional = nt.OptionalHeader;
        var headersSize = optional.SizeOfHeaders;
        var directoryCount = optional.NumberOfRvaAndSizes;
        if (headersSize < headerEnd || headersSize > stream.Length || directoryCount is < 3 or > 16 ||
            optional.SizeOfImage < headersSize)
            throw Invalid("Invalid optional header bounds.");
        var sections = new List<Section>();
        for (var i = 0; i < sectionCount; i++)
        {
            var header = new ImageSectionHeader(raw, sectionTable + i * 40, optional.ImageBase);
            var section = new Section(header.VirtualAddress, Math.Max(header.VirtualSize, header.SizeOfRawData),
                new Range(header.PointerToRawData, header.SizeOfRawData));
            if ((section.Raw.Length > 0 && (section.Raw.Start < headersSize || section.Raw.End > stream.Length)) ||
                (section.VirtualSize > 0 && (section.Rva < headersSize ||
                    section.Rva + section.VirtualSize > optional.SizeOfImage)) ||
                sections.Any(other => (section.Raw.Length > 0 && other.Raw.Length > 0 && section.Raw.Overlaps(other.Raw)) ||
                    (section.VirtualSize > 0 && other.VirtualSize > 0 &&
                     new Range(section.Rva, section.VirtualSize).Overlaps(new Range(other.Rva, other.VirtualSize)))))
                throw Invalid("Overlapping or out-of-bounds PE sections.");
            // Executable images do not need COFF relocation/line-number tables here.
            if (header.PointerToRelocations != 0 || header.NumberOfRelocations != 0 ||
                header.PointerToLinenumbers != 0 || header.NumberOfLinenumbers != 0)
                throw Invalid("COFF section tables are unsupported.");
            sections.Add(section);
        }
        if (nt.FileHeader.PointerToSymbolTable != 0 || nt.FileHeader.NumberOfSymbols != 0)
            throw Invalid("COFF symbol tables are unsupported.");

        long Map(uint rva, uint length)
        {
            if (length == 0 || (long)rva + length > (long)uint.MaxValue + 1)
                throw Invalid("Invalid RVA range.");
            if (rva < headersSize && (long)rva + length <= headersSize) return rva;
            foreach (var section in sections)
            {
                var relative = (long)rva - section.Rva;
                if (relative >= 0 && relative + length <= section.Raw.Length &&
                    relative + length <= section.VirtualSize)
                    return section.Raw.Start + relative;
            }
            throw Invalid("RVA is not fully backed by one file section.");
        }

        var resourceDirectory = optional.DataDirectory[2];
        var resourceRva = resourceDirectory.VirtualAddress;
        var resourceSize = resourceDirectory.Size;
        if (resourceRva == 0 || resourceSize is 0 or > MaxResourceSize)
            throw Invalid("Missing or oversized resources.");
        var resourceOffset = Map(resourceRva, resourceSize);
        if (resourceOffset < headersSize) throw Invalid("Resources overlap PE headers.");

        var protectedRanges = new List<Range>();
        for (var i = 0; i < directoryCount; i++)
        {
            if (i == 2) continue;
            var directory = optional.DataDirectory[i];
            var address = directory.VirtualAddress;
            var length = directory.Size;
            if (address == 0 && length == 0) continue;
            // IMAGE_DIRECTORY_ENTRY_GLOBALPTR has an address but a prescribed zero size.
            if (address == 0 || (length == 0 && i != 8)) throw Invalid("Invalid PE data directory.");
            if (length == 0) length = 1;
            var offset = i == 4 ? address : Map(address, length); // Security uses a file offset.
            if (offset < 0 || offset + length > stream.Length) throw Invalid("Truncated PE data directory.");
            protectedRanges.Add(new Range(offset, length));
        }

        var bytes = ReadAt(stream, resourceOffset, (int)resourceSize);
        var tree = new ResourceTree(bytes, resourceRva);
        tree.ReadDirectory(0, 0);
        tree.ValidateRanges();
        if (tree.FirstGroupNameDirectory is not { } groupName)
            throw Invalid("No group icon resource.");
        var frames = new Dictionary<uint, Frame>();
        foreach (var group in tree.Resources.Where(r => r.Type == 14 && r.NameDirectory == groupName))
        {
            var data = bytes.AsSpan(group.Offset, group.Length);
            if (data.Length < 6 || U16(data, 0) != 0 || U16(data, 2) != 1)
                throw Invalid("Unsupported group icon header.");
            var count = U16(data, 4);
            if (count is 0 or > 64 || data.Length != 6 + count * 14)
                throw Invalid("Invalid group icon length.");
            var ids = new HashSet<uint>();
            for (var i = 0; i < count; i++)
            {
                var entry = data.Slice(6 + i * 14, 14);
                var width = entry[0] == 0 ? 256 : entry[0];
                var height = entry[1] == 0 ? 256 : entry[1];
                var frame = new Frame(width, U32(entry, 8));
                var id = (uint)U16(entry, 12);
                if (width != height || entry[2] != 0 || entry[3] != 0 ||
                    U16(entry, 4) != 1 || U16(entry, 6) != 32 || frame.Length is 0 or > MaxIconSize ||
                    !ids.Add(id) || (frames.TryGetValue(id, out var prior) && prior != frame))
                    throw Invalid("Unsupported or inconsistent group icon frame.");
                frames[id] = frame;
            }
        }
        if (frames.Count == 0) throw Invalid("Empty group icon.");
        var slots = new List<Slot>();
        foreach (var (id, frame) in frames)
        {
            var variants = tree.Resources.Where(r => r.Type == 3 && r.Name == id).ToArray();
            if (variants.Length == 0) throw Invalid("Group icon references a missing icon.");
            foreach (var resource in variants)
            {
                var data = bytes.AsSpan(resource.Offset, resource.Length);
                var range = new Range(resourceOffset + resource.Offset, resource.Length);
                if (resource.Length != frame.Length || resource.Length > MaxIconSize ||
                    !MacOSGameIconRenderer.TryGetDibSize(data, out var size) || size is < 1 or > 256 || size != frame.Size ||
                    protectedRanges.Any(range.Overlaps))
                    throw Invalid("Unsupported, inconsistent, or shared icon payload.");
                slots.Add(new Slot(range.Start, data.ToArray()));
            }
        }
        return slots.OrderBy(slot => slot.Offset).ToArray();
    }

    private sealed class ResourceTree(byte[] bytes, uint rva)
    {
        private readonly HashSet<int> _directories = [];
        private readonly List<Range> _ranges = [];
        private int _entryCount;
        internal List<Resource> Resources { get; } = [];
        internal int? FirstGroupNameDirectory { get; private set; }

        private ReadOnlySpan<byte> Slice(int offset, int length)
        {
            if (offset < 0 || length < 0 || offset > bytes.Length - length)
                throw Invalid("Resource extends outside the resource directory.");
            return bytes.AsSpan(offset, length);
        }

        internal void ReadDirectory(int offset, int depth, uint? type = null, uint? name = null, int nameDirectory = -1)
        {
            if (depth > 2 || (offset & 3) != 0 || !_directories.Add(offset))
                throw Invalid("Cyclic, aliased, or misaligned resource directory.");
            var header = Slice(offset, 16);
            var named = U16(header, 12);
            var count = named + U16(header, 14);
            _entryCount += count;
            if (count == 0 || _entryCount > MaxEntries) throw Invalid("Invalid resource entry count.");
            Slice(offset, 16 + count * 8);
            _ranges.Add(new Range(offset, 16 + count * 8));
            var keys = new HashSet<string>(StringComparer.Ordinal);
            for (var i = 0; i < count; i++)
            {
                var entry = Slice(offset + 16 + i * 8, 8);
                var rawName = U32(entry, 0);
                var target = U32(entry, 4);
                var isNamed = (rawName & 0x80000000) != 0;
                uint? id = null;
                string key;
                if (isNamed)
                {
                    if (i >= named || depth == 2) throw Invalid("Invalid named resource entry.");
                    var stringOffset = (int)(rawName & 0x7fffffff);
                    var length = U16(Slice(stringOffset, 2), 0);
                    if (length is 0 or > 1024 || (stringOffset & 1) != 0)
                        throw Invalid("Invalid resource name.");
                    var text = Slice(stringOffset + 2, length * 2);
                    try
                    {
                        key = "@" + new UnicodeEncoding(false, false, true).GetString(text);
                    }
                    catch (DecoderFallbackException error)
                    {
                        throw new InvalidDataException("Invalid resource name encoding.", error);
                    }
                    _ranges.Add(new Range(stringOffset, 2 + length * 2));
                }
                else
                {
                    if (i < named || rawName > ushort.MaxValue) throw Invalid("Invalid resource identifier.");
                    id = rawName;
                    key = "#" + rawName;
                }
                if (!keys.Add(key) || ((target & 0x80000000) != 0) != (depth < 2))
                    throw Invalid("Duplicate resource name or unsupported resource depth.");
                var child = (int)(target & 0x7fffffff);
                if (depth == 0) ReadDirectory(child, 1, id);
                else if (depth == 1)
                {
                    if (type == 14) FirstGroupNameDirectory ??= child;
                    ReadDirectory(child, 2, type, id, child);
                }
                else
                {
                    if ((child & 3) != 0) throw Invalid("Misaligned resource data entry.");
                    var data = Slice(child, 16);
                    var dataRva = U32(data, 0);
                    var length = U32(data, 4);
                    if (dataRva < rva || length == 0 || length > bytes.Length || U32(data, 12) != 0 ||
                        (long)dataRva - rva > bytes.Length - (long)length)
                        throw Invalid("Invalid resource data bounds.");
                    var start = (int)(dataRva - rva);
                    _ranges.Add(new Range(child, 16));
                    _ranges.Add(new Range(start, length));
                    Resources.Add(new Resource(type, name, nameDirectory, start, (int)length));
                }
            }
        }

        internal void ValidateRanges()
        {
            var ordered = _ranges.OrderBy(range => range.Start).ToArray();
            for (var i = 1; i < ordered.Length; i++)
                if (ordered[i - 1].Overlaps(ordered[i]))
                    throw Invalid("Overlapping resource metadata or payloads.");
        }
    }

    private static byte[] ReadAt(Stream stream, long offset, int length)
    {
        if (offset < 0 || length < 0 || offset > stream.Length - length) throw Invalid("Truncated PE file.");
        var bytes = new byte[length];
        stream.Position = offset;
        try
        {
            stream.ReadExactly(bytes);
        }
        catch (EndOfStreamException error)
        {
            throw new InvalidDataException("Truncated PE file.", error);
        }
        return bytes;
    }

    private static ushort U16(ReadOnlySpan<byte> bytes, int offset) => BinaryPrimitives.ReadUInt16LittleEndian(bytes[offset..]);
    private static uint U32(ReadOnlySpan<byte> bytes, int offset) => BinaryPrimitives.ReadUInt32LittleEndian(bytes[offset..]);
    private static InvalidDataException Invalid(string message) => new(message);
}
