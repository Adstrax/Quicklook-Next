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

using PdfiumViewer;
using QuickLook.Common.Helpers;
using QuickLook.Common.Plugin;
using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace QuickLook.Plugin.PDFViewer;

public sealed class Plugin : IViewer, IPreviewQuiesce
{
    private ContextObject _context;
    private string _path;
    private PdfViewerControl _pdfControl;
    private PasswordControl _passwordControl;
    private bool _disposed;
    private CancellationTokenSource _load;
    private bool _lowMemoryMode;

    public int Priority => -1;

    public void Init()
    {
    }

    public bool CanHandle(string path)
    {
        if (Directory.Exists(path))
            return false;

        var extension = Path.GetExtension(path);
        if (extension.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase))
            return true;

        // v1.2.35: files with a known extension are matched by extension only, so
        // previewing e.g. txt/zip files no longer opens the file on the UI thread
        // for nothing. Magic-number detection is reserved for extensionless files.
        if (extension.Length > 0)
            return false;

        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        byte[] buffer = new byte[4];
        if (fs.Read(buffer, 0, 4) < 4) return false;
        return buffer[0] == (byte)'%' &&
        buffer[1] == (byte)'P' &&
        buffer[2] == (byte)'D' &&
        buffer[3] == (byte)'F';
    }

    public void Prepare(string path, ContextObject context)
    {
        _context = context;
        _path = path;
        _lowMemoryMode = context.IsLowMemoryMode;

        // v6.1.3: in low memory mode the caches we keep for a previous preview
        // are exactly the memory the host is trying to give back.
        if (_lowMemoryMode)
        {
            PdfDocumentCache.Clear();
            PdfPageBitmapCache.Shared.Clear();
        }

        // Don't load the document just to size the window. View loads it once
        // and resizes afterwards, so the PDF is not parsed twice.
        context.PreferredSize = ContextObject.DefaultPreviewSize;
        context.DeferResizeUntilReady = true;
    }

    public void View(string path, ContextObject context)
    {
        // Parse in parallel with panel construction. Register delivery only
        // after the panel exists, even if a constructor pumps dispatcher events.
        PdfDocumentWrapper cached = null;
        Task<PdfDocumentWrapper> loading = null;
        var token = CancellationToken.None;
        if (_lowMemoryMode || !PdfDocumentCache.TryTake(path, out cached))
        {
            _load = new CancellationTokenSource();
            token = _load.Token;
            loading = Task.Run(() =>
            {
                using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                return new PdfDocumentWrapper(stream, null, token);
            }, token);
        }

        try
        {
            _pdfControl = new PdfViewerControl { LowMemoryMode = _lowMemoryMode };
        }
        catch
        {
            _load?.Cancel();
            cached?.Dispose();
            throw;
        }
        finally
        {
            if (loading != null)
                CompleteLoad(loading, token, path, context, Dispatcher.CurrentDispatcher);
        }

        if (cached != null)
            ApplyDocument(cached, path, context);
    }

    private void CompleteLoad(Task<PdfDocumentWrapper> loading, CancellationToken token,
        string path, ContextObject context, Dispatcher dispatcher)
    {
        _ = loading.ContinueWith(t =>
        {
            var result = BackgroundTaskResult<PdfDocumentWrapper>.Read(t);
            if (token.IsCancellationRequested)
            {
                if (result.IsSuccess)
                    result.Value.Dispose();
                return;
            }

            try
            {
                dispatcher.BeginInvoke(new Action(() =>
                {
                    if (_disposed || token.IsCancellationRequested || _pdfControl == null)
                    {
                        if (result.IsSuccess)
                            result.Value.Dispose();
                        return;
                    }

                    if (result.State == BackgroundTaskState.Canceled)
                        return;

                    if (!result.IsSuccess)
                    {
                        ProcessHelper.WriteLog(
                            $"[PDF] Failed to load \"{path}\": {result.Error}");

                        if (result.Error is PdfException pe &&
                            pe.Message == "Password required or incorrect password")
                        {
                            ShowPasswordControl(path, context);
                            return;
                        }

                        ShowError(
                            context,
                            result.Error?.ToString() ?? "Failed to load PDF.");
                        return;
                    }

                    ApplyDocument(result.Value, path, context);
                }), DispatcherPriority.Background);
            }
            catch (Exception e)
            {
                if (result.IsSuccess)
                    result.Value.Dispose();

                ProcessHelper.WriteLog(
                    $"[PDF] Could not dispatch the loaded document for \"{path}\": " +
                    e.GetBaseException().Message);
            }
        }, TaskScheduler.Default);
    }

    /// <summary>
    /// Shows an already-parsed document. Runs on the UI thread for both the
    /// background-load path and the cache-hit path, so the first page behaves
    /// identically however the document arrived.
    /// </summary>
    private void ApplyDocument(PdfDocumentWrapper document, string path, ContextObject context)
    {
        try
        {
            // Keep the previous preview visible during the file copy and parse.
            context.ViewerContent = _pdfControl;
            _pdfControl.FirstPagePresented += OnFirstPagePresented;
            _pdfControl.LoadPdf(document, deferPageRender: true, sourcePath: path);

            ResizeWindowToContent(context);

            context.Title = $"1 / {_pdfControl.TotalPages}: {Path.GetFileName(path)}";

            _pdfControl.CurrentPageChanged += UpdateWindowCaption;

            // The window resize above is synchronous, but WPF still needs a
            // layout pass before the page panel reports its final size. Waiting
            // for Loaded priority is one dispatcher turn, not a timer, and keeps
            // the first page from being fitted to the pre-resize viewport.
            _pdfControl.UpdateLayout();
            _ = _pdfControl.Dispatcher.BeginInvoke(
                new Action(() =>
                {
                    if (!_disposed)
                        _pdfControl?.BeginFirstPageRender();
                }),
                DispatcherPriority.Loaded);
        }
        catch (Exception ex)
        {
            // The control may already own the document; detach so it is released
            // exactly once and cannot be handed back to the cache half-alive.
            var owned = _pdfControl?.DetachDocument();
            (owned ?? document).Dispose();
            ShowError(context, ex.ToString());
        }
    }

    public void Quiesce()
    {
        if (_disposed)
            return;
        _disposed = true;
        _load?.Cancel();
        _pdfControl?.Quiesce();
    }

    public void Cleanup()
    {
        GC.SuppressFinalize(this);
        Quiesce();
        _load?.Dispose();
        _load = null;
        _passwordControl = null;
        if (_pdfControl != null)
        {
            _pdfControl.CurrentPageChanged -= UpdateWindowCaption;
            _pdfControl.FirstPagePresented -= OnFirstPagePresented;
        }

        // v6.1.3: keep the parsed document for the next preview instead of
        // throwing it away; the cache decides whether it is safe to reuse.
        var document = _pdfControl?.DetachDocument();
        _pdfControl?.Dispose();
        _pdfControl = null;

        if (document != null && !_lowMemoryMode)
            PdfDocumentCache.GiveBack(_path, document);
        else
            document?.Dispose();

        if (_lowMemoryMode)
            PdfPageBitmapCache.Shared.Clear();

        _path = null;
        _context = null;
    }

    /// <summary>
    /// v3.23.0: password-protected PDF flow. The retry re-reads the file on
    /// the UI thread; it only happens on an explicit user action (typing the
    /// password), so it does not block preview startup.
    /// </summary>
    private void ShowPasswordControl(string path, ContextObject context)
    {
        _passwordControl = new PasswordControl();
        _passwordControl.PasswordRequested += (string password) =>
        {
            if (_disposed)
                return false;
            try
            {
                context.ViewerContent = _pdfControl;
                context.IsBusy = true;
                _pdfControl.LoadPdf(path, password);

                ResizeWindowToContent(context);

                context.Title = $"1 / {_pdfControl.TotalPages}: {Path.GetFileName(path)}";

                _pdfControl.CurrentPageChanged += UpdateWindowCaption;
                context.IsBusy = false;
            }
            catch (PdfException ex) when (ex.Message == "Password required or incorrect password")
            {
                // This password is not accepted
                return false;
            }

            // This password is accepted
            return true;
        };

        context.ViewerContent = _passwordControl;
        context.Title = $"[PASSWORD PROTECTED] {Path.GetFileName(path)}";
        context.IsBusy = false;
    }

    private static void ShowError(ContextObject context, string message)
    {
        context.ViewerContent = new TextBlock
        {
            Text = message,
            TextWrapping = TextWrapping.Wrap,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            FontSize = 14,
            Margin = new Thickness(24),
        };
        context.IsBusy = false;
    }

    private void UpdateWindowCaption(object sender, EventArgs e2)
    {
        _context.Title = $"{_pdfControl.CurrentPage + 1} / {_pdfControl.TotalPages}: {Path.GetFileName(_path)}";
    }

    private void OnFirstPagePresented(object sender, EventArgs e)
    {
        if (_disposed)
            return;

        _context.IsBusy = false;
    }

    private void ResizeWindowToContent(ContextObject context)
    {
        context.SetPreferredPageSize(_pdfControl.GetDesiredControlSize(), _pdfControl.TotalPages > 1);

        // v3.31.0: ask the host through the public ContextObject API instead of
        // reflecting into QuickLookNext.ViewerWindow's private
        // ResizeAndCentreExistingWindow method. The plugin only needs
        // QuickLook.Common, so host internals can change freely again.
        if (context.ApplyPreferredSizeNow())
            context.DeferResizeUntilReady = false;
    }
}
