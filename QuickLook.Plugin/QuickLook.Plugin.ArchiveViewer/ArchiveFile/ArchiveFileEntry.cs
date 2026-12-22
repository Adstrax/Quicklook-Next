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
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;

namespace QuickLook.Plugin.ArchiveViewer.ArchiveFile;

public class ArchiveFileEntry : IComparable<ArchiveFileEntry>, INotifyPropertyChanged
{
    private readonly ArchiveFileEntry _parent;
    private SortedList<ArchiveFileEntry, bool> _children;
    private int _cachedLevel = -1;
    private bool _isExpanded;
    private bool _isSelected;

    public ArchiveFileEntry(
        string name,
        bool isFolder,
        ArchiveFileEntry parent = null,
        string archivePath = null)
    {
        Name = name;
        IsFolder = isFolder;
        ArchivePath = archivePath ?? string.Empty;

        _parent = parent;
        _parent?.Children.Add(this, false);
    }

    public SortedList<ArchiveFileEntry, bool> Children
    {
        get => _children ??= [];
        set => _children = value;
    }

    // Reading a leaf during binding or search should not allocate a sorted list.
    public IList<ArchiveFileEntry> ChildEntries => _children?.Keys ?? Array.Empty<ArchiveFileEntry>();

    public string Name { get; set; }
    public string ArchivePath { get; set; }
    public bool Encrypted { get; set; }
    public bool IsFolder { get; set; }
    public ulong Size { get; set; }
    public DateTime ModifiedDate { get; set; }
    public bool IsExpanded
    {
        get => _isExpanded;
        set => SetField(ref _isExpanded, value);
    }
    public bool IsSelected
    {
        get => _isSelected;
        set => SetField(ref _isSelected, value);
    }
    public bool IsSearchMatch { get; set; }
    public string SearchQuery { get; set; }
    public ArchiveFileEntry Parent => _parent;
    public IEnumerable<ArchiveFileEntry> Folders =>
        ChildEntries.Where(entry => entry.IsFolder);
    public string DisplayPath => string.IsNullOrWhiteSpace(ArchivePath)
        ? Name ?? string.Empty
        : QuickLook.Plugin.ArchiveViewer.ArchiveFile.ArchivePath.Normalize(ArchivePath);

    public event PropertyChangedEventHandler PropertyChanged;

    /// <summary>
    /// Returns the maximum depth of all siblings
    /// </summary>
    public int Level
    {
        get
        {
            if (_cachedLevel != -1)
                return _cachedLevel;

            var ancestor = this;
            int distance = 0;
            while (ancestor._cachedLevel == -1 && ancestor._parent != null)
            {
                ancestor = ancestor._parent;
                distance++;
            }
            if (ancestor._cachedLevel == -1)
                ancestor._cachedLevel = ancestor.GetDepth();

            int level = ancestor._cachedLevel - distance;
            for (var node = this; node != ancestor; node = node._parent)
                node._cachedLevel = level++;
            return _cachedLevel;
        }
    }

    public int CompareTo(ArchiveFileEntry other)
    {
        if (IsFolder == other.IsFolder)
            return string.Compare(Name, other.Name, StringComparison.CurrentCulture);

        if (IsFolder)
            return -1;

        return 1;
    }

    /// <summary>
    /// Returns the number of nodes in the longest path to a leaf
    /// </summary>
    private int GetDepth()
    {
        // Keep one frame per ancestor, even for very wide archives.
        var stack = new Stack<(ArchiveFileEntry Node, int Next)>();
        stack.Push((this, 0));
        int depth = 1;
        while (stack.TryPop(out var frame))
        {
            var children = frame.Node.ChildEntries;
            if (frame.Next >= children.Count)
                continue;

            stack.Push((frame.Node, frame.Next + 1));
            depth = Math.Max(depth, stack.Count + 1);
            var child = children[frame.Next];
            if (child.ChildEntries.Count > 0)
                stack.Push((child, 0));
        }
        return depth;
    }

    private void SetField<T>(
        ref T field,
        T value,
        [CallerMemberName] string propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
            return;

        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }

    public override string ToString()
    {
        if (IsFolder)
            return $"{Name}";

        var en = Encrypted ? "*" : string.Empty;
        return $"{Name}{en},{IsFolder},{Size},{ModifiedDate}";
    }
}
