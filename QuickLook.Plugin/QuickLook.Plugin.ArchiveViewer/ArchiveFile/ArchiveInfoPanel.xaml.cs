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

using PureSharpCompress.Archives;
using PureSharpCompress.Common;
using PureSharpCompress.Readers;
using QuickLook.Common.Annotations;
using QuickLook.Common.ExtensionMethods;
using QuickLook.Common.Helpers;
using QuickLook.Common.Plugin;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace QuickLook.Plugin.ArchiveViewer.ArchiveFile;

public partial class ArchiveInfoPanel : UserControl, IDisposable, INotifyPropertyChanged
{
    private const string SettingsDomain = "QuickLook.Plugin.ArchiveViewer";
    private static readonly TimeSpan SelectionPreviewDelay = TimeSpan.FromMilliseconds(50);

    private readonly Dictionary<string, ArchiveFileEntry> _fileEntries =
        new(StringComparer.OrdinalIgnoreCase);
    private readonly ArchiveEntryPreviewCache _embeddedPreviewCache = new();
    private readonly string _archivePath;
    private readonly string _translationsPath;
    private volatile bool _disposed;
    private CancellationTokenSource _archiveLoadCancellation;
    private double _loadPercent;
    private int _previewVersion;
    private CancellationTokenSource _previewCancellation;
    private IDetachedPreviewSession _detachedPreview;
    private string _detachedPreviewTitle;
    private string _temporaryDirectory;
    private readonly DispatcherTimer _selectionPreviewTimer;
    private IEmbeddedPreviewSession _embeddedPreview;
    private CancellationTokenSource _embeddedPreviewCancellation;
    private string _embeddedPreviewTitle;
    private ArchiveFileEntry _pendingSelectionPreview;
    private int _embeddedPreviewVersion;
    private ulong _totalZippedSize;
    private string _type;

    public ArchiveInfoPanel(string path)
    {
        _selectionPreviewTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = SelectionPreviewDelay
        };

        InitializeComponent();
        _archivePath = path;
        _translationsPath = Path.Combine(
            Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location) ?? string.Empty,
            "Translations.config");
        _ = Task.Run(ArchiveEntryExtractor.CleanupStalePreviewDirectories);

        // design-time only
        Resources.MergedDictionaries.Clear();

        fileListView.SetArchiveName(Path.GetFileName(path));
        fileListView.PreviewRequested += FileListView_PreviewRequested;
        fileListView.SelectionPreviewRequested += FileListView_SelectionPreviewRequested;
        _selectionPreviewTimer.Tick += SelectionPreviewTimer_Tick;
        lblLoading.Text = Translate("ArchivePreview_LoadingArchive", "Loading archive ...");

        BeginLoadArchive(path);
    }

    public double LoadPercent
    {
        get => _loadPercent;
        private set
        {
            if (value == _loadPercent) return;
            _loadPercent = value;
            OnPropertyChanged();
        }
    }

    internal void Quiesce()
    {
        if (_disposed)
            return;

        _disposed = true;
        _selectionPreviewTimer.Stop();
        _pendingSelectionPreview = null;
        var archiveLoad = Interlocked.Exchange(ref _archiveLoadCancellation, null);
        if (archiveLoad != null)
        {
            archiveLoad.Cancel();
            archiveLoad.Dispose();
        }
        CancelPendingEmbeddedPreview();
        StopCurrentPreview(deleteTemporary: false);
        if (_embeddedPreview is IPreviewQuiesce active)
            active.Quiesce();
    }

    public void Dispose()
    {
        GC.SuppressFinalize(this);
        Quiesce();

        fileListView.PreviewRequested -= FileListView_PreviewRequested;
        fileListView.SelectionPreviewRequested -= FileListView_SelectionPreviewRequested;
        _selectionPreviewTimer.Stop();
        _selectionPreviewTimer.Tick -= SelectionPreviewTimer_Tick;
        StopEmbeddedPreview();
        _embeddedPreviewCache.Dispose();
        if (_detachedPreview != null)
        {
            _detachedPreview.Closed -= DetachedPreview_Closed;
            _detachedPreview.Failed -= DetachedPreview_Failed;
            _detachedPreview.Dispose();
            _detachedPreview = null;
        }
        StopCurrentPreview();
        fileListView.Dispose();
    }

    public event PropertyChangedEventHandler PropertyChanged;

    private void FileListView_PreviewRequested(object sender, ArchiveFileSelectedEventArgs e)
    {
        if (_disposed || e.Entry is not { IsFolder: false })
            return;

        _selectionPreviewTimer.Stop();
        _pendingSelectionPreview = null;
        _ = PreviewEntryAsync(e.Entry);
    }

    private void FileListView_SelectionPreviewRequested(
        object sender,
        ArchiveFileSelectedEventArgs e)
    {
        if (_disposed || e.Entry is not { IsFolder: false })
            return;

        _pendingSelectionPreview = e.Entry;
        _selectionPreviewTimer.Stop();
        CancelPendingEmbeddedPreview();
        fileListView.ShowPreviewStatus(
            e.Entry.Name,
            Translate("ArchivePreview_Loading", "Preparing preview ..."),
            showProgress: true);
        _selectionPreviewTimer.Start();
    }

    private void SelectionPreviewTimer_Tick(object sender, EventArgs e)
    {
        _selectionPreviewTimer.Stop();
        var entry = _pendingSelectionPreview;
        _pendingSelectionPreview = null;
        if (entry != null)
            _ = PreviewSelectionAsync(entry);
    }

    private async Task PreviewSelectionAsync(ArchiveFileEntry entry)
    {
        if (entry.Encrypted)
        {
            fileListView.ShowPreviewStatus(
                entry.Name,
                Translate(
                    "ArchivePreview_Encrypted",
                    "Encrypted files cannot be previewed yet."),
                showProgress: false);
            return;
        }

        if (entry.Size > ArchiveEntryExtractor.MaxPreviewBytes)
        {
            fileListView.ShowPreviewStatus(
                entry.Name,
                Translate(
                    "ArchivePreview_TooLarge",
                    "This file is larger than 512 MB and was not extracted."),
                showProgress: false);
            return;
        }

        var version = ++_embeddedPreviewVersion;
        var cancellation = new CancellationTokenSource();
        _embeddedPreviewCancellation = cancellation;
        _embeddedPreviewTitle = entry.Name;
        fileListView.ShowPreviewStatus(
            entry.Name,
            Translate("ArchivePreview_Loading", "Preparing preview ..."),
            showProgress: true);

        ExtractedArchiveEntry extracted = null;
        try
        {
            extracted = await Task.Run(() =>
                GetOrExtractEmbeddedEntry(entry, cancellation.Token));

            if (_disposed || version != _embeddedPreviewVersion ||
                !ReferenceEquals(_embeddedPreviewCancellation, cancellation))
            {
                return;
            }

            var session = PluginHelper.CreateEmbeddedPreview(
                extracted.FilePath,
                fileListView);
            if (session == null)
            {
                fileListView.ShowPreviewStatus(
                    entry.Name,
                    Translate(
                        "ArchivePreview_Failed",
                        "Preview failed. See the diagnostic log for more details."),
                    showProgress: false);
                return;
            }

            using (cancellation.Token.Register(session.Dispose))
                await session.StartAsync();

            if (_disposed || version != _embeddedPreviewVersion ||
                !ReferenceEquals(_embeddedPreviewCancellation, cancellation))
            {
                session.Dispose();
                return;
            }

            SwapEmbeddedPreview(session, entry.Name);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            var failure = ArchivePreviewFailureClassifier.Classify(ex);
            if (failure is not (ArchivePreviewFailure.Encrypted or ArchivePreviewFailure.TooLarge))
                ProcessHelper.WriteLog(ex.ToString());

            if (version == _embeddedPreviewVersion && !_disposed)
            {
                fileListView.ShowPreviewStatus(
                    entry.Name,
                    GetFailureMessage(failure),
                    showProgress: false);
            }
        }
        finally
        {
            if (ReferenceEquals(_embeddedPreviewCancellation, cancellation))
                _embeddedPreviewCancellation = null;

            cancellation.Dispose();
        }
    }

    private void EmbeddedPreview_Changed(object sender, EventArgs e)
    {
        if (!_disposed && ReferenceEquals(sender, _embeddedPreview))
            UpdateEmbeddedPreview();
    }

    private ExtractedArchiveEntry GetOrExtractEmbeddedEntry(
        ArchiveFileEntry entry,
        CancellationToken cancellationToken)
    {
        if (_embeddedPreviewCache.TryGet(
            _archivePath,
            entry.ArchivePath,
            entry.Size,
            out var cached))
        {
            return cached;
        }

        var extracted = ArchiveEntryExtractor.Extract(
            _archivePath,
            entry.ArchivePath,
            entry.Size,
            cancellationToken);

        if (!_embeddedPreviewCache.TryAdd(
            _archivePath,
            entry.ArchivePath,
            entry.Size,
            extracted))
        {
            ArchiveEntryExtractor.DeleteDirectoryWhenUnused(
                extracted.TemporaryDirectory);
        }

        return extracted;
    }

    private void SwapEmbeddedPreview(
        IEmbeddedPreviewSession session,
        string title)
    {
        var previous = _embeddedPreview;
        _embeddedPreview = session;
        _embeddedPreviewTitle = title;
        session.Changed += EmbeddedPreview_Changed;
        UpdateEmbeddedPreview();

        if (previous != null)
        {
            previous.Changed -= EmbeddedPreview_Changed;
            previous.Dispose();
        }
    }

    private void UpdateEmbeddedPreview()
    {
        var session = _embeddedPreview;
        if (session == null || _disposed)
            return;

        if (!string.IsNullOrEmpty(session.Error))
        {
            fileListView.ShowPreviewStatus(
                _embeddedPreviewTitle,
                GetFailureMessage(ArchivePreviewFailure.Other),
                showProgress: false);
            return;
        }

        if (session.ViewerContent != null)
        {
            fileListView.ShowPreviewContent(
                _embeddedPreviewTitle,
                session.ViewerContent);
            return;
        }

        fileListView.ShowPreviewStatus(
            _embeddedPreviewTitle,
            session.IsBusy
                ? Translate("ArchivePreview_Loading", "Preparing preview ...")
                : Translate(
                    "No preview is available for this file.",
                    "此文件暂无可用的内容预览。"),
            session.IsBusy);
    }

    private void CancelPendingEmbeddedPreview()
    {
        ++_embeddedPreviewVersion;

        var cancellation = _embeddedPreviewCancellation;
        _embeddedPreviewCancellation = null;
        cancellation?.Cancel();
    }

    private void StopEmbeddedPreview()
    {
        CancelPendingEmbeddedPreview();

        var session = _embeddedPreview;
        _embeddedPreview = null;
        if (session != null)
        {
            session.Changed -= EmbeddedPreview_Changed;
            session.Dispose();
        }
    }

    private async Task PreviewEntryAsync(ArchiveFileEntry entry)
    {
        if (entry.Encrypted)
        {
            ShowPreviewMessage(entry.Name, Translate(
                "ArchivePreview_Encrypted",
                "Encrypted files cannot be previewed yet."));
            return;
        }

        if (entry.Size > ArchiveEntryExtractor.MaxPreviewBytes)
        {
            ShowPreviewMessage(entry.Name, Translate(
                "ArchivePreview_TooLarge",
                "This file is larger than 512 MB and was not extracted."));
            return;
        }

        StopCurrentPreview(deleteTemporary: false);
        var version = ++_previewVersion;
        var cancellation = new CancellationTokenSource();
        _previewCancellation = cancellation;

        ExtractedArchiveEntry extracted = null;
        try
        {
            extracted = await Task.Run(() => ArchiveEntryExtractor.Extract(
                _archivePath,
                entry.ArchivePath,
                entry.Size,
                cancellation.Token));

            if (_disposed || version != _previewVersion ||
                !ReferenceEquals(_previewCancellation, cancellation))
            {
                ArchiveEntryExtractor.TryDeleteDirectory(extracted.TemporaryDirectory);
                return;
            }

            var previousTemporaryDirectory = _temporaryDirectory;
            _temporaryDirectory = extracted.TemporaryDirectory;
            var preview = EnsureDetachedPreview();
            if (preview == null)
            {
                _temporaryDirectory = previousTemporaryDirectory;
                ArchiveEntryExtractor.DeleteDirectoryWhenUnused(
                    extracted.TemporaryDirectory);
                ShowPreviewMessage(entry.Name, Translate(
                    "ArchivePreview_Failed",
                    "Preview failed. See the diagnostic log for more details."));
                return;
            }

            try
            {
                _detachedPreviewTitle = entry.Name;
                await preview.ShowAsync(extracted.FilePath);
                ArchiveEntryExtractor.DeleteDirectoryWhenUnused(
                    previousTemporaryDirectory);
            }
            catch (Exception ex)
            {
                ProcessHelper.WriteLog(ex.ToString());
                if (version == _previewVersion &&
                    ReferenceEquals(_temporaryDirectory, extracted.TemporaryDirectory))
                {
                    _temporaryDirectory = previousTemporaryDirectory;
                }

                ArchiveEntryExtractor.DeleteDirectoryWhenUnused(
                    extracted.TemporaryDirectory);
                if (version == _previewVersion)
                {
                    ShowPreviewMessage(entry.Name, Translate(
                        "ArchivePreview_Failed",
                        "Preview failed. See the diagnostic log for more details."));
                }
            }
        }
        catch (OperationCanceledException)
        {
            if (extracted != null)
                ArchiveEntryExtractor.TryDeleteDirectory(extracted.TemporaryDirectory);
        }
        catch (Exception ex)
        {
            var failure = ArchivePreviewFailureClassifier.Classify(ex);
            if (failure is not (ArchivePreviewFailure.Encrypted or ArchivePreviewFailure.TooLarge))
                ProcessHelper.WriteLog(ex.ToString());

            if (version == _previewVersion)
                ShowPreviewMessage(entry.Name, GetFailureMessage(failure));
        }
        finally
        {
            if (ReferenceEquals(_previewCancellation, cancellation))
                _previewCancellation = null;

            cancellation.Dispose();
        }
    }

    private void StopCurrentPreview(bool deleteTemporary = true)
    {
        _previewVersion++;

        var cancellation = _previewCancellation;
        _previewCancellation = null;
        cancellation?.Cancel();

        if (deleteTemporary)
            DeleteCurrentTemporaryDirectory();
    }

    private void DeleteCurrentTemporaryDirectory()
    {
        var temporaryDirectory = _temporaryDirectory;
        _temporaryDirectory = null;
        ArchiveEntryExtractor.DeleteDirectoryWhenUnused(temporaryDirectory);
    }

    private IDetachedPreviewSession EnsureDetachedPreview()
    {
        if (_detachedPreview != null)
            return _detachedPreview;

        var owner = Window.GetWindow(this);
        if (owner == null)
            return null;

        _detachedPreview = PluginHelper.CreateDetachedPreview(owner, this);
        if (_detachedPreview != null)
        {
            _detachedPreview.Closed += DetachedPreview_Closed;
            _detachedPreview.Failed += DetachedPreview_Failed;
        }

        return _detachedPreview;
    }

    private void DetachedPreview_Closed(object sender, EventArgs e)
    {
        if (!ReferenceEquals(sender, _detachedPreview))
            return;

        _detachedPreview.Closed -= DetachedPreview_Closed;
        _detachedPreview.Failed -= DetachedPreview_Failed;
        _detachedPreview = null;
        _detachedPreviewTitle = null;
        DeleteCurrentTemporaryDirectory();
    }

    private void DetachedPreview_Failed(
        object sender,
        DetachedPreviewFailedEventArgs e)
    {
        if (_disposed || !ReferenceEquals(sender, _detachedPreview))
            return;

        var failure = ArchivePreviewFailureClassifier.Classify(e.Error);
        ShowPreviewMessage(
            _detachedPreviewTitle ?? Path.GetFileName(e.Path),
            GetFailureMessage(failure));
    }

    private void ShowPreviewMessage(string title, string message)
    {
        fileListView.ShowPreviewStatus(
            title,
            message,
            showProgress: false);
    }

    private string Translate(string id, string fallback)
    {
        return TranslationHelper.Get(id, _translationsPath, failsafe: fallback);
    }

    private void BeginLoadArchive(string path)
    {
        var cancellation = new CancellationTokenSource();
        _archiveLoadCancellation = cancellation;
        var token = cancellation.Token;
        _ = Task.Run(() => LoadArchiveInBackground(path, cancellation, token));
    }

    private void LoadArchiveInBackground(string path, CancellationTokenSource cancellation, CancellationToken token)
    {
        try
        {
            LoadArchiveCore(path, token);
        }
        finally
        {
            if (Interlocked.CompareExchange(ref _archiveLoadCancellation, null, cancellation) == cancellation)
                cancellation.Dispose();
        }
    }

    private void LoadArchiveCore(string path, CancellationToken token)
    {
        try
        {
            token.ThrowIfCancellationRequested();
            _totalZippedSize = (ulong)new FileInfo(path).Length;

            var root = new ArchiveFileEntry(Path.GetFileName(path), true);
            _fileEntries.Add(string.Empty, root);

            LoadItemsFromArchive(path, token);
            token.ThrowIfCancellationRequested();
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            return;
        }
        catch (Exception e)
        {
            if (token.IsCancellationRequested)
                return;

            ProcessHelper.WriteLog(e.ToString());
            QueueUiAction(() => ShowArchiveLoadFailure(e));
            return;
        }

        var folders = -1; // do not count root node
        var files = 0;
        ulong sizeU = 0L;
        _fileEntries.ForEach(e =>
        {
            if (e.Value.IsFolder)
                folders++;
            else
                files++;

            sizeU += e.Value.Size;
        });

        string t;
        var d = folders != 0 ? $"{folders} folders" : string.Empty;
        var f = files != 0 ? $"{files} files" : string.Empty;
        if (!string.IsNullOrEmpty(d) && !string.IsNullOrEmpty(f))
            t = $": {d} and {f}";
        else if (string.IsNullOrEmpty(d) && string.IsNullOrEmpty(f))
            t = string.Empty;
        else
            t = $": {d}{f}";

        QueueUiAction(() =>
        {
            if (_disposed || token.IsCancellationRequested)
                return;

            fileListView.SetDataContext(_fileEntries[string.Empty]);
            fileListView.SetArchiveSummary(
                $"{_type} archive{t}",
                $"Compressed size: {((long)_totalZippedSize).ToPrettySize(2)}",
                $"Uncompressed size: {((long)sizeU).ToPrettySize(2)}");
            LoadPercent = 100d;
        });
    }

    private void ReportLoadProgress(ArchiveLoadProgressThrottle throttle, FileStream fileStream)
    {
        var percent = fileStream.Length <= 0
            ? 100d
            : 100d * fileStream.Position / fileStream.Length;

        if (throttle.ShouldReport(percent, Environment.TickCount64))
            QueueUiAction(() =>
            {
                if (!_disposed)
                    LoadPercent = percent;
            });
    }

    private void QueueUiAction(Action action)
    {
        if (_disposed || Dispatcher.HasShutdownStarted || Dispatcher.HasShutdownFinished)
            return;

        try
        {
            Dispatcher.BeginInvoke(action);
        }
        catch (InvalidOperationException)
        {
            // The preview can be closed while its background scan is finishing.
        }
    }

    private void LoadItemsFromArchive(string path, CancellationToken cancellationToken)
    {
        using var fileStream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var progress = new ArchiveLoadProgressThrottle();

        // ReaderFactory is slow... so limit its usage
        string[] useReader = [".tar.gz", ".tgz", ".tar.bz2", ".tar.lz", ".tar.xz"];

        if (useReader.Any(ext => path.EndsWith(ext, StringComparison.OrdinalIgnoreCase)))
        {
            var reader = ReaderFactory.Open(fileStream, new ChardetReaderOptions());

            _type = reader.ArchiveType.ToString();

            while (reader.MoveToNextEntry())
            {
                cancellationToken.ThrowIfCancellationRequested();
                ReportLoadProgress(progress, fileStream);
                ProcessByLevel(reader.Entry);
            }
        }
        else
        {
            var archive = ArchiveFactory.Open(fileStream, new ChardetReaderOptions());

            _type = archive.Type.ToString();

            foreach (var entry in archive.Entries)
            {
                cancellationToken.ThrowIfCancellationRequested();
                ReportLoadProgress(progress, fileStream);
                ProcessByLevel(entry);
            }
        }

        cancellationToken.ThrowIfCancellationRequested();
    }

    private void ProcessByLevel(IEntry entry)
    {
        var normalizedPath = ArchivePath.Normalize(entry.Key);
        var pathParts = ArchivePath.GetAncestorPaths(normalizedPath).ToArray();
        if (pathParts.Length == 0)
            return;

        // process folders. When entry is a directory, all fragments are folders.
        var folderCount = entry.IsDirectory ? pathParts.Length : pathParts.Length - 1;
        for (var i = 0; i < folderCount; i++)
        {
            var folderPath = pathParts[i];
            if (_fileEntries.TryGetValue(folderPath, out var existing))
            {
                // A malformed archive can declare a file and a folder at the
                // same path. Keep the first object and ignore descendants that
                // cannot be attached to it without changing it into a folder.
                if (!existing.IsFolder)
                    return;

                continue;
            }

            var parentPath = ArchivePath.GetDirectoryName(folderPath);
            if (!string.IsNullOrEmpty(parentPath) &&
                (!_fileEntries.TryGetValue(parentPath, out var parent) || !parent.IsFolder))
            {
                return;
            }

            _fileEntries.TryGetValue(parentPath, out var folderParent);
            var folderName = ArchivePath.GetFileName(folderPath);
            if (folderName.Length == 0)
                return;

            _fileEntries.TryAdd(
                folderPath,
                new ArchiveFileEntry(folderName, true, folderParent, folderPath));
        }

        // Add the last path fragment, which is a file.
        if (!entry.IsDirectory)
        {
            var file = pathParts[^1];

            // ZIP and TAR archives can legally contain duplicate paths. The tree
            // has one node per path, so keep the first item and continue listing
            // the rest instead of failing the complete archive.
            if (_fileEntries.ContainsKey(file))
                return;

            var parentPath = ArchivePath.GetDirectoryName(file);
            if (!string.IsNullOrEmpty(parentPath) &&
                (!_fileEntries.TryGetValue(parentPath, out var parent) || !parent.IsFolder))
            {
                return;
            }

            _fileEntries.TryGetValue(parentPath, out var fileParent);
            var fileName = ArchivePath.GetFileName(file);
            if (fileName.Length == 0)
                return;

            _fileEntries.Add(file, new ArchiveFileEntry(fileName, false, fileParent, file)
            {
                Encrypted = entry.IsEncrypted,
                Size = entry.Size > 0 ? (ulong)entry.Size : 0,
                ModifiedDate = entry.LastModifiedTime ?? new DateTime()
            });
        }
    }

    private void ShowArchiveLoadFailure(Exception exception)
    {
        if (_disposed)
            return;

        loadingProgress.Visibility = Visibility.Collapsed;
        lblLoading.Text = GetFailureMessage(ArchivePreviewFailureClassifier.Classify(exception));
    }

    private string GetFailureMessage(ArchivePreviewFailure failure)
    {
        return failure switch
        {
            ArchivePreviewFailure.Encrypted => Translate(
                "ArchivePreview_Encrypted",
                "Encrypted files cannot be previewed yet."),
            ArchivePreviewFailure.TooLarge => Translate(
                "ArchivePreview_TooLarge",
                "This file is larger than 512 MB and was not extracted."),
            ArchivePreviewFailure.MissingEntry => Translate(
                "ArchivePreview_EntryMissing",
                "The selected file is no longer present in the archive."),
            ArchivePreviewFailure.Incomplete => Translate(
                "ArchivePreview_Incomplete",
                "The archive is incomplete or one of its volumes is missing."),
            ArchivePreviewFailure.InvalidFormat => Translate(
                "ArchivePreview_Invalid",
                "The archive is damaged or uses an unsupported format."),
            _ => Translate(
                "ArchivePreview_Failed",
                "Preview failed. See the diagnostic log for more details."),
        };
    }

    [NotifyPropertyChangedInvocator]
    protected virtual void OnPropertyChanged([CallerMemberName] string propertyName = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}
