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
using System.Threading;
using PdfiumViewer;

namespace QuickLook.Plugin.PDFViewer;

public class PdfDocumentWrapper : IDisposable
{
    public PdfDocumentWrapper(Stream stream, string password = null)
        : this(stream, password, CancellationToken.None) { }

    internal PdfDocumentWrapper(Stream stream, string password, CancellationToken cancellation)
    {
        // Capture the identity of the open file, not a later replacement at the
        // same path. Streams without a stable identity stay out of shared caches.
        var before = CaptureVersion(stream);
        PdfStream = PdfStreamCopy.Read(stream, cancellation);
        if (string.IsNullOrEmpty(password) && before == CaptureVersion(stream))
            SourceVersion = before;
        try
        {
            cancellation.ThrowIfCancellationRequested();
            PdfDocument = PdfDocument.Load(PdfStream, password);
        }
        catch
        {
            PdfStream.Dispose();
            throw;
        }

        // v6.1.3: an unlocked document must never be handed to a later preview:
        // that preview would show protected content without asking for the
        // password again.
        IsCacheable = string.IsNullOrEmpty(password);
    }

    internal (string Path, long Length, long Ticks)? SourceVersion { get; }

    private static (string, long, long)? CaptureVersion(Stream stream)
    {
        if (stream is not FileStream file)
            return null;
        try
        {
            return (file.Name, file.Length, File.GetLastWriteTimeUtc(file.SafeFileHandle).Ticks);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return null;
        }
    }

    public PdfDocument PdfDocument { get; private set; }

    public MemoryStream PdfStream { get; private set; }

    public bool IsCacheable { get; }

    /// <summary>
    /// v6.1.3: the thumbnail strip asks for the same small pages again whenever
    /// the virtualized list recycles an item; this keeps them.
    /// </summary>
    internal PdfThumbnailCache ThumbnailCache { get; } = new();

    public void Dispose()
    {
        lock (PdfPageExtension.SyncRoot)
        {
            PdfDocument?.Dispose();
            PdfDocument = null;
            PdfStream?.Dispose();
            PdfStream = null;
        }
    }

}
