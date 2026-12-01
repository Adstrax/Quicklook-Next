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

namespace QuickLook.Plugin.ImageViewer.AnimatedImage.Providers;

internal static class GifTiming
{
    internal const int DefaultFrameDelayMilliseconds = 100;
    internal const int MinimumFrameDelayMilliseconds = 20;
    internal const int MaximumFrameDelayMilliseconds = 60_000;

    public static int[] GetFrameDelays(byte[] propertyData, int frameCount)
    {
        if (frameCount <= 0)
            return [];

        var delays = new int[frameCount];
        for (var index = 0; index < frameCount; index++)
        {
            var offset = index * sizeof(int);
            if (propertyData == null || offset + sizeof(int) > propertyData.Length)
            {
                delays[index] = DefaultFrameDelayMilliseconds;
                continue;
            }

            var centiseconds = BitConverter.ToInt32(propertyData, offset);
            var milliseconds = centiseconds <= 0
                ? DefaultFrameDelayMilliseconds
                : centiseconds * 10L;

            delays[index] = (int)Math.Clamp(
                milliseconds,
                MinimumFrameDelayMilliseconds,
                MaximumFrameDelayMilliseconds);
        }

        return delays;
    }

    public static int GetLoopCount(byte[] propertyData)
    {
        // A missing NETSCAPE loop extension means the GIF has no finite loop count.
        return propertyData is { Length: >= sizeof(ushort) }
            ? BitConverter.ToUInt16(propertyData, 0)
            : 0;
    }
}
