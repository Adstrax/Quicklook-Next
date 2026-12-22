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

using QuickLook.Plugin.ImageViewer.AnimatedImage.Providers;
using System;
using System.IO;
using System.Linq;
using System.Threading;

namespace QuickLook.Tests;

internal sealed class CursorAnimationTests
{
    public void WindowsAnimatedCursorCanBeReadAndDecoded()
    {
        var path = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.Windows),
            "Cursors",
            "aero_busy.ani");

        Assert.True(File.Exists(path), "the standard Windows animated busy cursor is available");

        var data = CursorAnimationDecoder.ReadFile(path, CancellationToken.None);

        Assert.True(data.Icons.Count > 1, "an ANI file contributes more than one icon image");
        Assert.True(data.Steps.Count > 1, "an ANI file contributes more than one animation step");
        Assert.True(
            data.Steps.All(step =>
                step.IconIndex >= 0 &&
                step.IconIndex < data.Icons.Count &&
                step.Duration >= TimeSpan.FromMilliseconds(10)),
            "every animation step points at a frame and has a usable duration");

        using var bitmap = CursorAnimationDecoder.DecodeIcon(data.Icons[0]);
        Assert.True(bitmap.Width > 0 && bitmap.Height > 0, "the first ANI frame decodes to a bitmap");
    }

    public void TruncatedAnimatedCursorDataIsRejected()
    {
        using var stream = new MemoryStream([
            (byte)'R', (byte)'I', (byte)'F', (byte)'F',
            4, 0, 0, 0,
            (byte)'A', (byte)'C', (byte)'O', (byte)'N',
        ]);

        Assert.Throws<InvalidDataException>(
            () => CursorAnimationDecoder.Read(stream, CancellationToken.None),
            "a truncated ACON file must not be treated as a previewable cursor");
    }

    public void StaticWindowsCursorStillUsesTheShellFallback()
    {
        var path = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.Windows),
            "Cursors",
            "aero_arrow.cur");

        Assert.True(File.Exists(path), "the standard Windows arrow cursor is available");

        using var bitmap = CursorAnimationDecoder.DecodeShellIcon(path);

        Assert.True(
            bitmap.Width > 0 && bitmap.Height > 0,
            "a static CUR file decodes through the Shell icon fallback");
    }
}
