// Copyright © 2017-2026 QL-Win Contributors
//
// This file is part of QuickLookNext program.
//
// This program is free software: you can redistribute it and/or modify
// it under the terms of the GNU General Public License as published by
// the Free Software Foundation, either version 3 of the License, or
// (at your option) any later version.
//
// This program is distributed in the hope that it will be useful,
// but WITHOUT ANY WARRANTY; without even the implied warranty of
// MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
// GNU General Public License for more details.
//
// You should have received a copy of the GNU General Public License
// along with this program.  If not, see <http://www.gnu.org/licenses/>.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;

namespace QuickLook.Plugin.ImageViewer.AnimatedImage.Providers;

/// <summary>
/// Reads the RIFF/ACON container used by Windows animated cursors without
/// involving ImageMagick. Magick.NET has no ANI decoder, so asking it for the
/// first frame used to produce a visible preview delay and an exception in the
/// diagnostic log even though the Shell can render the cursor.
/// </summary>
internal static class CursorAnimationDecoder
{
    private const int MaxStoredFrames = 256;
    private const int MaxSteps = 2048;
    private const long MaxIconBytes = 32L * 1024 * 1024;
    private const long MaxStoredIconBytes = 64L * 1024 * 1024;

    internal static CursorAnimationData ReadFile(string path, CancellationToken cancellationToken)
    {
        using var stream = new FileStream(
            path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        return Read(stream, cancellationToken);
    }

    internal static CursorAnimationData Read(Stream stream, CancellationToken cancellationToken)
    {
        if (stream == null || !stream.CanRead || !stream.CanSeek)
            throw new InvalidDataException("The animated cursor stream must be readable and seekable.");

        cancellationToken.ThrowIfCancellationRequested();

        using var reader = new BinaryReader(stream, Encoding.ASCII, leaveOpen: true);

        if (ReadFourCc(reader) != "RIFF")
            throw new InvalidDataException("The file is not a RIFF animated cursor.");

        _ = reader.ReadUInt32();
        if (ReadFourCc(reader) != "ACON")
            throw new InvalidDataException("The RIFF file is not in ACON animated-cursor format.");

        var icons = new List<byte[]>();
        var rates = new List<uint>();
        var sequence = new List<int>();
        uint declaredFrames = 0;
        uint declaredSteps = 0;
        uint defaultRate = 0;
        long storedIconBytes = 0;

        while (reader.BaseStream.Position + 8 <= reader.BaseStream.Length)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var chunkId = ReadFourCc(reader);
            var chunkSize = reader.ReadUInt32();
            var dataStart = reader.BaseStream.Position;
            var dataEnd = CheckedEnd(dataStart, chunkSize, reader.BaseStream.Length);

            switch (chunkId)
            {
                case "anih":
                    if (chunkSize >= 36)
                    {
                        _ = reader.ReadUInt32(); // cbSize
                        declaredFrames = reader.ReadUInt32();
                        declaredSteps = reader.ReadUInt32();
                        reader.BaseStream.Position = dataStart + 28;
                        defaultRate = reader.ReadUInt32();
                    }
                    break;

                case "rate":
                    ReadDwordValues(reader, dataEnd, rates);
                    break;

                case "seq ":
                    ReadSequence(reader, dataEnd, sequence);
                    break;

                case "LIST":
                    if (chunkSize >= 4 && ReadFourCc(reader) == "fram")
                    {
                        ReadFrameList(
                            reader, dataEnd, icons, ref storedIconBytes, cancellationToken);
                    }
                    break;
            }

            reader.BaseStream.Position = dataEnd + (chunkSize & 1);
        }

        if (icons.Count == 0)
            throw new InvalidDataException("The animated cursor contains no icon frames.");

        if (declaredFrames > 0)
            icons.RemoveRange(
                Math.Min((int)Math.Min(declaredFrames, MaxStoredFrames), icons.Count),
                Math.Max(0, icons.Count - (int)Math.Min(declaredFrames, MaxStoredFrames)));

        var stepCount = declaredSteps > 0
            ? (int)Math.Min(declaredSteps, MaxSteps)
            : Math.Max(sequence.Count, icons.Count);

        if (sequence.Count == 0)
            sequence.AddRange(Enumerable.Range(0, icons.Count));

        var steps = new List<CursorAnimationStep>(Math.Min(stepCount, MaxSteps));
        for (var step = 0; step < stepCount && steps.Count < MaxSteps; step++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var iconIndex = sequence[step % sequence.Count];
            if (iconIndex < 0 || iconIndex >= icons.Count)
                continue;

            var jiffies = step < rates.Count ? rates[step] : defaultRate;
            if (jiffies == 0)
                jiffies = 1;

            var duration = TimeSpan.FromMilliseconds(
                Math.Clamp(jiffies * 1000d / 60d, 10d, 60_000d));
            steps.Add(new CursorAnimationStep(iconIndex, duration));
        }

        if (steps.Count == 0)
            steps.Add(new CursorAnimationStep(0, TimeSpan.FromMilliseconds(10)));

        return new CursorAnimationData(icons, steps);
    }

    internal static Bitmap DecodeIcon(byte[] iconData)
    {
        if (iconData == null || iconData.Length < 6)
            throw new InvalidDataException("The cursor frame is not a complete icon image.");

        var requestedSize = GetLargestIconSize(iconData);

        // An ANI's icon chunks contain a complete CUR resource. System.Drawing.Icon
        // validates the resource type and accepts ICO only, although the directory
        // entries and image payload are otherwise identical. Present an in-memory
        // ICO copy so the image decoder can read the cursor frame.
        var iconResource = (byte[])iconData.Clone();
        iconResource[2] = 1;
        iconResource[3] = 0;

        using var stream = new MemoryStream(iconResource, writable: false);
        using var icon = requestedSize > 0
            ? new Icon(stream, requestedSize, requestedSize)
            : new Icon(stream);
        using var source = icon.ToBitmap();

        var rectangle = new Rectangle(0, 0, source.Width, source.Height);
        return source.Clone(rectangle, PixelFormat.Format32bppArgb);
    }

    internal static Bitmap DecodeShellIcon(string path)
    {
        var handle = ExtractIcon(IntPtr.Zero, path, 0);
        if (handle == IntPtr.Zero)
            throw new InvalidDataException("Windows could not extract an icon from the cursor file.");

        try
        {
            using var icon = Icon.FromHandle(handle);
            using var source = icon.ToBitmap();
            var rectangle = new Rectangle(0, 0, source.Width, source.Height);
            return source.Clone(rectangle, PixelFormat.Format32bppArgb);
        }
        finally
        {
            DestroyIcon(handle);
        }
    }

    private static void ReadFrameList(
        BinaryReader reader,
        long listEnd,
        List<byte[]> icons,
        ref long storedIconBytes,
        CancellationToken cancellationToken)
    {
        while (reader.BaseStream.Position + 8 <= listEnd && icons.Count < MaxStoredFrames)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var chunkId = ReadFourCc(reader);
            var chunkSize = reader.ReadUInt32();
            var dataStart = reader.BaseStream.Position;
            var dataEnd = CheckedEnd(dataStart, chunkSize, listEnd);

            if (chunkId == "icon" && chunkSize > 0 && chunkSize <= MaxIconBytes)
            {
                if (storedIconBytes + chunkSize > MaxStoredIconBytes)
                    break;

                var bytes = reader.ReadBytes((int)chunkSize);
                if (bytes.Length != chunkSize)
                    throw new EndOfStreamException();

                icons.Add(bytes);
                storedIconBytes += chunkSize;
            }

            reader.BaseStream.Position = dataEnd + (chunkSize & 1);
        }
    }

    private static void ReadDwordValues(BinaryReader reader, long end, List<uint> values)
    {
        while (reader.BaseStream.Position + 4 <= end && values.Count < MaxSteps)
            values.Add(reader.ReadUInt32());
    }

    private static void ReadSequence(BinaryReader reader, long end, List<int> sequence)
    {
        while (reader.BaseStream.Position + 4 <= end && sequence.Count < MaxSteps)
        {
            var value = reader.ReadUInt32();
            if (value <= int.MaxValue)
                sequence.Add((int)value);
        }
    }

    private static int GetLargestIconSize(byte[] iconData)
    {
        if (iconData.Length < 6)
            return 0;

        var reserved = BitConverter.ToUInt16(iconData, 0);
        var type = BitConverter.ToUInt16(iconData, 2);
        var count = BitConverter.ToUInt16(iconData, 4);
        if (reserved != 0 || (type != 1 && type != 2) || count == 0)
            return 0;

        var largest = 0;
        var entries = Math.Min(count, (iconData.Length - 6) / 16);
        for (var i = 0; i < entries; i++)
        {
            var width = iconData[6 + i * 16];
            var height = iconData[7 + i * 16];
            var candidate = Math.Max(width == 0 ? 256 : width, height == 0 ? 256 : height);
            largest = Math.Max(largest, candidate);
        }

        return largest;
    }

    private static long CheckedEnd(long start, uint size, long limit)
    {
        var end = start + (long)size;
        if (end < start || end > limit)
            throw new InvalidDataException("An animated-cursor chunk extends beyond the file.");

        return end;
    }

    private static string ReadFourCc(BinaryReader reader)
    {
        var bytes = reader.ReadBytes(4);
        if (bytes.Length != 4)
            throw new EndOfStreamException();

        return Encoding.ASCII.GetString(bytes);
    }

    [System.Runtime.InteropServices.DllImport("shell32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern IntPtr ExtractIcon(IntPtr instance, string fileName, int iconIndex);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static extern bool DestroyIcon(IntPtr icon);
}

internal sealed class CursorAnimationData(
    IReadOnlyList<byte[]> icons,
    IReadOnlyList<CursorAnimationStep> steps)
{
    public IReadOnlyList<byte[]> Icons { get; } = icons;
    public IReadOnlyList<CursorAnimationStep> Steps { get; } = steps;
}

internal readonly struct CursorAnimationStep(int iconIndex, TimeSpan duration)
{
    public int IconIndex { get; } = iconIndex;
    public TimeSpan Duration { get; } = duration;
}
