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
using System.IO;
using System.Text;

namespace QuickLook.Plugin.ImageViewer.AnimatedImage.Providers;

internal static class ApngDetector
{
    private static readonly byte[] PngSignature =
        [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    public static bool IsAnimated(Stream stream)
    {
        if (stream == null || !stream.CanRead || !stream.CanSeek)
            return false;

        var originalPosition = stream.Position;
        try
        {
            if (stream.Length - stream.Position < PngSignature.Length)
                return false;

            var signature = new byte[PngSignature.Length];
            if (stream.Read(signature, 0, signature.Length) != signature.Length)
                return false;

            for (var index = 0; index < PngSignature.Length; index++)
            {
                if (signature[index] != PngSignature[index])
                    return false;
            }

            var chunkHeader = new byte[8];
            while (stream.Position + chunkHeader.Length <= stream.Length)
            {
                if (stream.Read(chunkHeader, 0, chunkHeader.Length) != chunkHeader.Length)
                    return false;

                var dataLength = ReadUInt32BigEndian(chunkHeader, 0);
                var chunkName = Encoding.ASCII.GetString(chunkHeader, 4, 4);
                var dataStart = stream.Position;

                if (chunkName == "IDAT")
                    return false;

                if (chunkName == "acTL")
                    return dataLength >= 8 && dataStart + dataLength + 4 <= stream.Length;

                var nextChunk = dataStart + dataLength + 4L;
                if (nextChunk <= dataStart || nextChunk > stream.Length)
                    return false;

                stream.Position = nextChunk;
            }

            return false;
        }
        catch (IOException)
        {
            return false;
        }
        catch (ArgumentException)
        {
            return false;
        }
        finally
        {
            try
            {
                stream.Position = originalPosition;
            }
            catch (IOException)
            {
            }
        }
    }

    private static uint ReadUInt32BigEndian(byte[] data, int offset)
    {
        return (uint)(
            data[offset] << 24 |
            data[offset + 1] << 16 |
            data[offset + 2] << 8 |
            data[offset + 3]);
    }
}
