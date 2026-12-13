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

using CsvHelper;
using QuickLook.Common.Plugin;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using UtfUnknown;

namespace QuickLook.Plugin.CsvViewer;

public partial class CsvViewerPanel : UserControl
{
    public CsvViewerPanel()
    {
        InitializeComponent();

        searchPanel.Visibility = Visibility.Collapsed;
        searchPanel.SearchTextChanged += SearchPanel_SearchTextChanged;
        searchPanel.MatchCaseChanged += SearchPanel_MatchCaseChanged;
        searchPanel.FindNextRequested += SearchPanel_FindNextRequested;
        searchPanel.FindPreviousRequested += SearchPanel_FindPreviousRequested;
        searchPanel.CloseRequested += SearchPanel_CloseRequested;

        PreviewKeyDown += CsvViewerPanel_PreviewKeyDown;
        dataGrid.LoadingRow += DataGrid_LoadingRow;
        dataGrid.UnloadingRow += (_, e) => _realizedRows.Remove(e.Row);
    }

    public List<string[]> Rows { get; private set; } = [];

    private List<(int RowIndex, int ColumnIndex)> _matches = [];
    private readonly HashSet<DataGridRow> _realizedRows = [];
    private readonly LatestPreviewRequest _search = new();
    private bool _searchPending;
    private int _pendingMoves;
    private int _currentMatchIndex = -1;

    /// <summary>
    /// Parses the file off the UI thread and applies the rows when done. A
    /// large file therefore no longer freezes the preview window, and a newer
    /// preview can cancel the parse instead of waiting for it to finish.
    /// </summary>
    public async Task LoadFileAsync(string path, CancellationToken cancellationToken)
    {
        ResetView();

        var rows = await Task.Run(() => ParseFile(path, cancellationToken), cancellationToken);

        if (cancellationToken.IsCancellationRequested)
            return;

        ApplyFile(rows);
    }

    /// <summary>
    /// Replaces the grid with a message, used when the file could not be parsed.
    /// </summary>
    public void ShowMessage(string message)
    {
        dataGrid.Visibility = Visibility.Collapsed;
        messageLabel.Text = message;
        messageLabel.Visibility = Visibility.Visible;
    }

    private void ResetView()
    {
        Rows = [];
        dataGrid.Columns.Clear();
        CancelSearch();
        _matches = [];
        _currentMatchIndex = -1;
        searchPanel.SetMatchCount(0, 0);
        searchPanel.Visibility = Visibility.Collapsed;
        messageLabel.Visibility = Visibility.Collapsed;
        dataGrid.Visibility = Visibility.Visible;
    }

    private void ApplyFile(List<string[]> rows)
    {
        Rows = rows;

        // The XAML binding cannot see a replaced list, so re-point the grid
        // once instead of notifying once per parsed row.
        dataGrid.ItemsSource = null;
        dataGrid.Columns.Clear();

        if (rows.Count > 0)
        {
            SetupColumnBinding(rows[0].Length);
            dataGrid.ItemsSource = Rows;
        }

        dataGrid.Visibility = Visibility.Visible;
        messageLabel.Visibility = Visibility.Collapsed;
    }

    private static List<string[]> ParseFile(string path, CancellationToken cancellationToken)
    {
        const int limit = 10000;
        var rows = new List<string[]>();

        var encoding = CharsetDetector.DetectFromFile(path).Detected?.Encoding ??
                       Encoding.Default;

        using var sr = new StreamReader(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite), encoding);

        // Use fixed delimiters for known extensions to avoid mis-detection on small samples.
        var extension = Path.GetExtension(path);
        char? delimiter = extension.Equals(".tsv", StringComparison.OrdinalIgnoreCase)
            ? '\t'
            : extension.Equals(".psv", StringComparison.OrdinalIgnoreCase)
                ? '|'
                : null;

        var options = new CsvReaderOptions
        {
            HasHeader = false,
            Separator = delimiter,
            Encoding = encoding,
        };

        using var parser = CsvReader.Create(sr, options);
        var i = 0;
        while (parser.Read())
        {
            cancellationToken.ThrowIfCancellationRequested();

            var row = parser.Current.ToArray();
            row = Concat([$"{i++ + 1}".PadLeft(6)], row);

            if (i > limit)
            {
                rows.Add([.. Enumerable.Repeat("...", row.Length)]);
                break;
            }

            rows.Add(row);
        }

        return rows;
    }

    private void SetupColumnBinding(int rowLength)
    {
        for (var i = 0; i < rowLength; i++)
        {
            var col = new DataGridTextColumn
            {
                FontFamily = new FontFamily("Consolas"),
                FontWeight = FontWeight.FromOpenTypeWeight(i == 0 ? 700 : 400),
                Binding = new Binding($"[{i}]")
            };
            dataGrid.Columns.Add(col);
        }
    }

    private void SearchPanel_SearchTextChanged(object sender, string searchText)
    {
        ExecuteSearch();
    }

    private void SearchPanel_MatchCaseChanged(object sender, bool matchCase)
    {
        ExecuteSearch();
    }

    private void SearchPanel_FindNextRequested(object sender, EventArgs e)
    {
        MoveMatch(1);
    }

    private void SearchPanel_FindPreviousRequested(object sender, EventArgs e)
    {
        MoveMatch(-1);
    }

    private void SearchPanel_CloseRequested(object sender, EventArgs e)
    {
        HideSearchPanel();
    }

    private void CsvViewerPanel_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.F && Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
        {
            ShowSearchPanel();
            e.Handled = true;
            return;
        }

        if (e.Key == Key.F3)
        {
            MoveMatch(Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? -1 : 1);
            e.Handled = true;
            return;
        }

        if (e.Key == Key.Escape && searchPanel.Visibility == Visibility.Visible)
        {
            HideSearchPanel();
            e.Handled = true;
        }
    }

    private void DataGrid_LoadingRow(object sender, DataGridRowEventArgs e)
    {
        _realizedRows.Add(e.Row);
        UpdateRowHighlights(e.Row);
    }

    private void UpdateRowHighlights(DataGridRow row)
    {
        if (row.Item is not string[])
        {
            return;
        }

        var rowIndex = row.GetIndex();
        var presenter = FindVisualChild<DataGridCellsPresenter>(row);
        if (presenter == null)
        {
            row.ApplyTemplate();
            presenter = FindVisualChild<DataGridCellsPresenter>(row);
        }
        if (presenter == null)
            return;

        var next = _matches.BinarySearch((rowIndex, 0));
        if (next < 0)
            next = ~next;
        for (int column = 0; column < dataGrid.Columns.Count; column++)
        {
            bool match = next < _matches.Count && _matches[next] == (rowIndex, column);
            if (presenter.ItemContainerGenerator.ContainerFromIndex(column) is DataGridCell cell)
            {
                if (match)
                    cell.Background = next == _currentMatchIndex ? CurrentMatchBrush : MatchBrush;
                else
                    cell.ClearValue(BackgroundProperty);
            }
            if (match)
                next++;
        }
    }

    internal void CancelSearch()
    {
        _search.Invalidate();
        _searchPending = false;
        _pendingMoves = 0;
    }

    private async void ExecuteSearch()
    {
        CancelSearch();
        var query = searchPanel.SearchText;
        var rows = Rows;
        var columns = dataGrid.Columns.Count;
        var matchCase = searchPanel.MatchCase;
        _matches = [];
        _currentMatchIndex = -1;
        searchPanel.SetMatchCount(0, 0);
        dataGrid.SelectedCells.Clear();
        UpdateVisibleCellHighlights();
        if (string.IsNullOrEmpty(query))
            return;

        var request = _search.Begin();
        _searchPending = true;
        try
        {
            await Task.Delay(120, request);
            var matches = await Task.Run(() => CsvSearch.Find(rows, columns, query, matchCase, request), request);
            if (!_search.IsCurrent(request))
                return;

            _matches = matches;
            _searchPending = false;
            if (matches.Count > 0)
            {
                _currentMatchIndex = ((_pendingMoves % matches.Count) + matches.Count) % matches.Count;
                UpdateCurrentMatchSelection();
            }
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { }
    }

    private void MoveMatch(int direction)
    {
        if (_searchPending)
        {
            _pendingMoves += direction;
            return;
        }

        if (_matches.Count == 0)
        {
            return;
        }

        _currentMatchIndex = (_currentMatchIndex + direction + _matches.Count) % _matches.Count;
        UpdateCurrentMatchSelection();
    }

    private void UpdateCurrentMatchSelection()
    {
        if (_matches.Count == 0)
        {
            dataGrid.SelectedCells.Clear();
            return;
        }

        var (RowIndex, ColumnIndex) = _matches[_currentMatchIndex];
        if (RowIndex < 0 || RowIndex >= Rows.Count)
        {
            return;
        }

        var rowItem = Rows[RowIndex];
        if (ColumnIndex < 0 || ColumnIndex >= dataGrid.Columns.Count)
        {
            return;
        }

        var column = dataGrid.Columns[ColumnIndex];
        dataGrid.SelectedCells.Clear();
        var cellInfo = new DataGridCellInfo(rowItem, column);
        dataGrid.CurrentCell = cellInfo;
        dataGrid.SelectedCells.Add(cellInfo);
        dataGrid.ScrollIntoView(rowItem, column);

        // Leave keyboard focus in the search field while typing.
        Dispatcher.BeginInvoke(new Action(UpdateVisibleCellHighlights),
            System.Windows.Threading.DispatcherPriority.Background);

        searchPanel.SetMatchCount(_currentMatchIndex + 1, _matches.Count);
    }

    private void ShowSearchPanel()
    {
        searchPanel.Visibility = Visibility.Visible;
        // The formerly collapsed TextBox needs its first layout before it can take focus.
        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (searchPanel.IsVisible)
                searchPanel.FocusSearchText();
        }), System.Windows.Threading.DispatcherPriority.Input);
        if (!_searchPending && _matches.Count == 0 && !string.IsNullOrEmpty(searchPanel.SearchText))
            ExecuteSearch();
    }

    private void HideSearchPanel()
    {
        searchPanel.Visibility = Visibility.Collapsed;
        dataGrid.SelectedCells.Clear();
        CancelSearch();
        _matches = [];
        _currentMatchIndex = -1;
        searchPanel.SetMatchCount(0, 0);
        UpdateVisibleCellHighlights();
    }

    private void UpdateVisibleCellHighlights()
    {
        foreach (var row in _realizedRows)
            UpdateRowHighlights(row);
    }

    private static T FindVisualChild<T>(DependencyObject parent)
        where T : DependencyObject
    {
        if (parent == null)
        {
            return null;
        }

        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T typedChild)
            {
                return typedChild;
            }

            var foundChild = FindVisualChild<T>(child);
            if (foundChild != null)
            {
                return foundChild;
            }
        }

        return null;
    }

    private static readonly Brush MatchBrush = CreateFrozenBrush(Color.FromArgb(0x55, 0xFF, 0xFF, 0x00));
    private static readonly Brush CurrentMatchBrush = CreateFrozenBrush(Color.FromArgb(0xAA, 0xFF, 0xD3, 0x00));

    private static Brush CreateFrozenBrush(Color color)
    {
        var brush = new SolidColorBrush(color);
        if (brush.CanFreeze)
        {
            brush.Freeze();
        }

        return brush;
    }

    public static T[] Concat<T>(T[] x, T[] y)
    {
        if (x == null) throw new ArgumentNullException("x");
        if (y == null) throw new ArgumentNullException("y");
        var oldLen = x.Length;
        Array.Resize(ref x, x.Length + y.Length);
        Array.Copy(y, 0, x, oldLen, y.Length);
        return x;
    }
}
