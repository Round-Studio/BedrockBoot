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
using BedrockBoot.MacOS.Models.Game;
using Xunit;

namespace BedrockBoot.Theme.Tests;

public sealed class WineIconResourcesTests
{
    [Theory]
    [InlineData(16)]
    [InlineData(24)]
    [InlineData(32)]
    [InlineData(48)]
    [InlineData(64)]
    [InlineData(128)]
    [InlineData(256)]
    public void ReadsNativeDibWithoutChangingAnyBytesOrStreamPosition(int size)
    {
        var bytes = WineIconTestPe.Create(size);
        var before = bytes.ToArray();
        using var stream = new MemoryStream(bytes, writable: false) { Position = 17 };
        var slot = Assert.Single(WineIconResources.Read(stream));
        Assert.Equal(WineIconTestPe.IconOffset, slot.Offset);
        Assert.Equal(WineIconTestPe.Dib(size), slot.Data);
        Assert.Equal(17, stream.Position);
        Assert.Equal(before, bytes);
        Assert.True(stream.CanRead);
        slot.Data[40] ^= 0xff;
        Assert.Equal(before, bytes);
    }

    [Fact]
    public void FirstGroupIncludesAllReferencedSizesAndAllIconAndGroupLanguages()
    {
        var small = WineIconTestPe.Dib(32);
        var large = WineIconTestPe.Dib(64);
        var bytes = WineIconTestPe.Build(
            new(3, 1, 1033, small), new(3, 1, 2052, small.ToArray()),
            new(3, 2, 1031, large), new(3, 2, 1033, large.ToArray()),
            new(3, 3, 1033, [0x89, 0x50, 0x4e, 0x47]),
            new(14, 10, 1033, WineIconTestPe.Group((1, 32))),
            new(14, 10, 2052, WineIconTestPe.Group((2, 64))),
            new(14, 11, 1033, [0, 0, 0]), // An unrelated group is deliberately unsupported.
            new(16, 1, 1033, [10, 20, 30]));
        using var stream = new MemoryStream(bytes, writable: false);
        var slots = WineIconResources.Read(stream);
        Assert.Equal(4, slots.Count);
        Assert.Equal(new[] { small.Length, small.Length, large.Length, large.Length }, slots.Select(s => s.Data.Length));
        Assert.Equal(slots.Select(s => s.Offset).Order(), slots.Select(s => s.Offset));
    }

    [Fact]
    public void NamedGroupPrecedesNumericGroups()
    {
        var bytes = WineIconTestPe.Build(
            new(3, 1, 1033, WineIconTestPe.Dib(32)),
            new(3, 2, 1033, WineIconTestPe.Dib(64)),
            new(14, 1, 1033, WineIconTestPe.Group((1, 32))),
            new(14, 0, 1033, WineIconTestPe.Group((2, 64)), "FIRST"));
        using var stream = new MemoryStream(bytes, writable: false);
        Assert.Equal(WineIconTestPe.Dib(64), Assert.Single(WineIconResources.Read(stream)).Data);
    }

    [Fact]
    public void AnyUnsupportedSelectedLanguageRejectsTheEntireFeature()
    {
        var bytes = WineIconTestPe.Build(
            new(3, 1, 1033, WineIconTestPe.Dib(64)),
            new(3, 1, 2052, [0x89, 0x50, 0x4e, 0x47, 13, 10, 26, 10]),
            new(14, 1, 1033, WineIconTestPe.Group((1, 64))));
        Reject(bytes);
    }

    [Fact]
    public void GroupMustReferenceExistingIconsWithConsistentMetadata()
    {
        Reject(WineIconTestPe.Build(new(3, 2, 1033, WineIconTestPe.Dib(64)),
            new(14, 1, 1033, WineIconTestPe.Group((1, 64)))));
        Reject(WineIconTestPe.Build(new(3, 1, 1033, WineIconTestPe.Dib(32)),
            new(14, 1, 1033, WineIconTestPe.Group((1, 64)))));
        Reject(WineIconTestPe.Build(new(3, 1, 1033, WineIconTestPe.Dib(64)),
            new(14, 1, 1033, WineIconTestPe.Group((1, 64))),
            new(14, 1, 2052, WineIconTestPe.Group((1, 32)))));
        Reject(WineIconTestPe.Build(new WineIconTestPe.Entry(16, 1, 1033, [1, 2, 3])));
    }

    [Theory]
    [InlineData("png")]
    [InlineData("bpp")]
    [InlineData("planes")]
    [InlineData("compression")]
    [InlineData("nonsquare")]
    [InlineData("large")]
    [InlineData("mask")]
    [InlineData("group-length")]
    [InlineData("group-count")]
    [InlineData("group-bpp")]
    [InlineData("group-planes")]
    [InlineData("group-dimensions")]
    [InlineData("group-duplicate")]
    public void RejectsUnsupportedPayloadOrGroup(string change)
    {
        var dib = WineIconTestPe.Dib(64);
        var group = WineIconTestPe.Group((1, 64));
        switch (change)
        {
            case "png": dib = [0x89, 0x50, 0x4e, 0x47, 13, 10, 26, 10]; break;
            case "bpp": WineIconTestPe.U16(dib, 14, 24); break;
            case "planes": WineIconTestPe.U16(dib, 12, 2); break;
            case "compression": WineIconTestPe.U32(dib, 16, 3); break;
            case "nonsquare": WineIconTestPe.U32(dib, 8, 64); break;
            case "large": dib = WineIconTestPe.Dib(257); break;
            case "mask": dib = dib[..^4]; break;
            case "group-length": group = [.. group, 0]; break;
            case "group-count": WineIconTestPe.U16(group, 4, 65); break;
            case "group-bpp": WineIconTestPe.U16(group, 12, 24); break;
            case "group-planes": WineIconTestPe.U16(group, 10, 2); break;
            case "group-dimensions": group[6] = 32; break;
            case "group-duplicate": group = WineIconTestPe.Group((1, 64), (1, 64)); break;
        }
        Reject(WineIconTestPe.Build(new(3, 1, 1033, dib), new(14, 1, 1033, group)));
    }

    [Theory]
    [InlineData("cycle")]
    [InlineData("directory-alias")]
    [InlineData("early-leaf")]
    [InlineData("extra-depth")]
    [InlineData("outside-directory")]
    [InlineData("entry-count")]
    [InlineData("data-alias")]
    [InlineData("metadata-overlap")]
    [InlineData("non-target-metadata-overlap")]
    [InlineData("outside-payload")]
    [InlineData("reserved-data")]
    [InlineData("resource-limit")]
    [InlineData("raw-overlap")]
    [InlineData("header-overlap")]
    [InlineData("virtual-overlap")]
    public void RejectsInvalidLayoutAnywhereInTheResourceTree(string change)
    {
        var bytes = WineIconTestPe.Create();
        var iconEntry = WineIconTestPe.DataEntryOffset(bytes, 3, 1, 1033);
        var otherEntry = WineIconTestPe.DataEntryOffset(bytes, 16, 1, 1033);
        var root = WineIconTestPe.ResourceOffset;
        switch (change)
        {
            case "cycle": WineIconTestPe.U32(bytes, root + 20, 0x80000000); break;
            case "directory-alias": WineIconTestPe.U32(bytes, root + 28, WineIconTestPe.U32(bytes, root + 20)); break;
            case "early-leaf": WineIconTestPe.U32(bytes, root + 20, 0); break;
            case "extra-depth": WineIconTestPe.U32(bytes, WineIconTestPe.DirectoryEntryOffset(bytes, 3, 1, 1033) + 4, 0x80000000); break;
            case "outside-directory": WineIconTestPe.U32(bytes, root + 20, 0xfffffffc); break;
            case "entry-count": WineIconTestPe.U16(bytes, root + 14, 4097); break;
            case "data-alias": WineIconTestPe.U32(bytes, otherEntry, WineIconTestPe.U32(bytes, iconEntry)); break;
            case "metadata-overlap": WineIconTestPe.U32(bytes, iconEntry, WineIconTestPe.ResourceRva); break;
            case "non-target-metadata-overlap": WineIconTestPe.U32(bytes, otherEntry, WineIconTestPe.ResourceRva); break;
            case "outside-payload": WineIconTestPe.U32(bytes, iconEntry, uint.MaxValue); break;
            case "reserved-data": WineIconTestPe.U32(bytes, otherEntry + 12, 1); break;
            case "resource-limit": WineIconTestPe.U32(bytes, WineIconTestPe.DataDirectoryOffset + 20, 16 * 1024 * 1024 + 1); break;
            case "raw-overlap": WineIconTestPe.U32(bytes, WineIconTestPe.ResourceSectionOffset + 20, 0x200); break;
            case "header-overlap": WineIconTestPe.U32(bytes, WineIconTestPe.ResourceSectionOffset + 20, 0x100); break;
            case "virtual-overlap": WineIconTestPe.U32(bytes, WineIconTestPe.ResourceSectionOffset + 12, 0x1000); break;
        }
        Reject(bytes);
    }

    [Theory]
    [InlineData(1)] // Import
    [InlineData(4)] // Certificate table uses file offsets rather than RVAs.
    [InlineData(6)] // Debug
    [InlineData(8)] // Global pointer has zero declared size.
    [InlineData(12)] // IAT
    public void TargetCannotOverlapAnotherPeDataDirectory(int directory)
    {
        var bytes = WineIconTestPe.Create();
        var address = directory == 4 ? WineIconTestPe.IconOffset :
            WineIconTestPe.ResourceRva + WineIconTestPe.IconOffset - WineIconTestPe.ResourceOffset;
        WineIconTestPe.U32(bytes, WineIconTestPe.DataDirectoryOffset + directory * 8, (uint)address);
        WineIconTestPe.U32(bytes, WineIconTestPe.DataDirectoryOffset + directory * 8 + 4, directory == 8 ? 0u : 16u);
        Reject(bytes);
    }

    [Fact]
    public void UnrelatedCodeAndCertificateOverlayRemainReadOnly()
    {
        var bytes = WineIconTestPe.Create();
        WineIconTestPe.U32(bytes, WineIconTestPe.DataDirectoryOffset + 8, 0x1000);
        WineIconTestPe.U32(bytes, WineIconTestPe.DataDirectoryOffset + 12, 16);
        WineIconTestPe.U32(bytes, WineIconTestPe.DataDirectoryOffset + 32, (uint)(bytes.Length - 32));
        WineIconTestPe.U32(bytes, WineIconTestPe.DataDirectoryOffset + 36, 32);
        var before = bytes.ToArray();
        using var stream = new MemoryStream(bytes, writable: false);
        Assert.Single(WineIconResources.Read(stream));
        Assert.Equal(before, bytes);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(63)]
    [InlineData(128)]
    [InlineData(512)]
    [InlineData(WineIconTestPe.IconOffset + 5)]
    public void TruncatedPeIsRejectedWithoutWriting(int length) => Reject(WineIconTestPe.Create()[..length]);

    private static void Reject(byte[] bytes)
    {
        var before = bytes.ToArray();
        using var stream = new MemoryStream(bytes, writable: false);
        Assert.Throws<InvalidDataException>(() => WineIconResources.Read(stream));
        Assert.Equal(before, bytes);
        Assert.Equal(0, stream.Position);
    }
}

/// <summary>Deterministic PE32+ fixture; no executable code, external binary, or compiler is needed.</summary>
internal static class WineIconTestPe
{
    internal const int IconOffset = 0x600;
    internal const int ResourceOffset = 0x400;
    internal const int ResourceRva = 0x2000;
    internal const int DataDirectoryOffset = 0x108;
    internal const int ResourceSectionOffset = 0x1b0;
    internal sealed record Entry(ushort Type, ushort Name, ushort Language, byte[] Data, string? Named = null);
    private sealed record Node(uint Id, string? Name, Node[] Children, byte[]? Data = null);

    internal static byte[] Create(int size = 64) => Build(
        new(3, 1, 1033, Dib(size)), new(14, 1, 1033, Group((1, size))), new(16, 1, 1033, [11, 22, 33, 44]));

    internal static byte[] Dib(int size)
    {
        var bytes = new byte[40 + size * size * 4 + ((size + 31) / 32 * 4) * size];
        U32(bytes, 0, 40);
        U32(bytes, 4, (uint)size);
        U32(bytes, 8, (uint)(size * 2));
        U16(bytes, 12, 1);
        U16(bytes, 14, 32);
        U32(bytes, 20, (uint)(size * size * 4));
        for (var i = 40; i < 40 + size * size * 4; i += 4)
        {
            bytes[i] = 27;
            bytes[i + 1] = 93;
            bytes[i + 2] = 171;
            bytes[i + 3] = 255;
        }
        return bytes;
    }

    internal static byte[] Group(params (int Id, int Size)[] frames)
    {
        var bytes = new byte[6 + frames.Length * 14];
        U16(bytes, 2, 1);
        U16(bytes, 4, (ushort)frames.Length);
        for (var i = 0; i < frames.Length; i++)
        {
            var start = 6 + i * 14;
            var (id, size) = frames[i];
            bytes[start] = bytes[start + 1] = (byte)(size == 256 ? 0 : size);
            U16(bytes, start + 4, 1);
            U16(bytes, start + 6, 32);
            U32(bytes, start + 8, (uint)Dib(size).Length);
            U16(bytes, start + 12, (ushort)id);
        }
        return bytes;
    }

    internal static byte[] Build(params Entry[] entries)
    {
        var types = entries.GroupBy(e => e.Type).OrderBy(g => g.Key).Select(type =>
            new Node(type.Key, null, type.GroupBy(e => (e.Name, e.Named))
                .OrderBy(g => g.Key.Named is null ? 1 : 0).ThenBy(g => g.Key.Named, StringComparer.Ordinal).ThenBy(g => g.Key.Name)
                .Select(name => new Node(name.Key.Name, name.Key.Named,
                    name.OrderBy(e => e.Language).Select(e => new Node(e.Language, null, [], e.Data)).ToArray())).ToArray())).ToArray();
        var resource = new byte[0x4000 + entries.Sum(e => Align(e.Data.Length, 4))];
        var cursor = 0;
        var payloads = new List<(int Entry, byte[] Data)>();
        int Directory(Node[] children)
        {
            cursor = Align(cursor, 4);
            var offset = cursor;
            cursor += 16 + children.Length * 8;
            U16(resource, offset + 12, (ushort)children.Count(c => c.Name is not null));
            U16(resource, offset + 14, (ushort)children.Count(c => c.Name is null));
            for (var i = 0; i < children.Length; i++)
            {
                var node = children[i];
                var entry = offset + 16 + i * 8;
                if (node.Name is { } text)
                {
                    cursor = Align(cursor, 2);
                    U32(resource, entry, 0x80000000 | (uint)cursor);
                    U16(resource, cursor, (ushort)text.Length);
                    Encoding.Unicode.GetBytes(text).CopyTo(resource, cursor + 2);
                    cursor += 2 + text.Length * 2;
                }
                else U32(resource, entry, node.Id);
                if (node.Data is { } data)
                {
                    cursor = Align(cursor, 4);
                    U32(resource, entry + 4, (uint)cursor);
                    payloads.Add((cursor, data));
                    cursor += 16;
                }
                else U32(resource, entry + 4, 0x80000000 | (uint)Directory(node.Children));
            }
            return offset;
        }
        Directory(types);
        cursor = Math.Max(0x200, Align(cursor, 4));
        foreach (var payload in payloads)
        {
            U32(resource, payload.Entry, (uint)(ResourceRva + cursor));
            U32(resource, payload.Entry + 4, (uint)payload.Data.Length);
            payload.Data.CopyTo(resource, cursor);
            cursor = Align(cursor + payload.Data.Length, 4);
        }
        var rawSize = Align(cursor, 0x200);
        var bytes = new byte[ResourceOffset + rawSize + 32];
        U16(bytes, 0, 0x5a4d);
        U32(bytes, 0x3c, 0x80);
        U32(bytes, 0x80, 0x4550);
        U16(bytes, 0x84, 0x8664);
        U16(bytes, 0x86, 2);
        U16(bytes, 0x94, 240);
        U16(bytes, 0x96, 0x22);
        U16(bytes, 0x98, 0x20b);
        U32(bytes, 0xa8, 0x1000);
        U32(bytes, 0xb0, 0x400000);
        U32(bytes, 0xb8, 0x1000);
        U32(bytes, 0xbc, 0x200);
        U32(bytes, 0xd0, (uint)Align(ResourceRva + rawSize, 0x1000));
        U32(bytes, 0xd4, 0x200);
        U16(bytes, 0xdc, 2);
        U32(bytes, 0x104, 16);
        U32(bytes, DataDirectoryOffset + 16, ResourceRva);
        U32(bytes, DataDirectoryOffset + 20, (uint)cursor);
        Section(0x188, ".text", 0x1000, 0x200, 0x200, 0x60000020);
        Section(ResourceSectionOffset, ".rsrc", ResourceRva, rawSize, ResourceOffset, 0x40000040);
        bytes.AsSpan(0x200, 0x200).Fill(0x5a);
        resource.AsSpan(0, cursor).CopyTo(bytes.AsSpan(ResourceOffset));
        bytes.AsSpan(bytes.Length - 32).Fill(0xa7);
        return bytes;

        void Section(int offset, string name, int rva, int size, int raw, uint flags)
        {
            Encoding.ASCII.GetBytes(name).CopyTo(bytes, offset);
            U32(bytes, offset + 8, (uint)size);
            U32(bytes, offset + 12, (uint)rva);
            U32(bytes, offset + 16, (uint)size);
            U32(bytes, offset + 20, (uint)raw);
            U32(bytes, offset + 36, flags);
        }
    }

    internal static int DirectoryEntryOffset(byte[] bytes, params ushort[] path)
    {
        var directory = ResourceOffset;
        foreach (var id in path)
        {
            var count = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(directory + 12)) +
                        BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(directory + 14));
            var found = -1;
            for (var i = 0; i < count; i++)
                if (U32(bytes, directory + 16 + i * 8) == id) found = directory + 16 + i * 8;
            if (found < 0) throw new InvalidOperationException("Fixture entry was not found.");
            directory = ResourceOffset + (int)(U32(bytes, found + 4) & 0x7fffffff);
            if (id == path[^1] && path.Length == 1) return found;
            if ((U32(bytes, found + 4) & 0x80000000) == 0) return found;
        }
        throw new InvalidOperationException("Fixture path does not address a leaf.");
    }

    internal static int DataEntryOffset(byte[] bytes, params ushort[] path) =>
        ResourceOffset + (int)U32(bytes, DirectoryEntryOffset(bytes, path) + 4);
    internal static uint U32(byte[] bytes, int offset) => BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(offset));
    internal static void U32(byte[] bytes, int offset, uint value) => BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(offset), value);
    internal static void U16(byte[] bytes, int offset, ushort value) => BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(offset), value);
    private static int Align(int size, int alignment) => (size + alignment - 1) / alignment * alignment;
}
