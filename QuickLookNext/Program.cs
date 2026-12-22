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
using System.IO;
using System.Reflection;
using System.Threading.Tasks;

namespace QuickLookNext;

public static class Program
{
    // v3.3.0: once-per-process index of every DLL under the app directory
    // (simple assembly name -> full path). The release package keeps
    // third-party libraries in lib\, so most AssemblyResolve hits are served
    // by an O(1) lookup instead of a recursive directory scan per miss.
    private static readonly Lazy<Dictionary<string, string>> AssemblyIndex = new(BuildAssemblyIndex);

    private static Dictionary<string, string> BuildAssemblyIndex()
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (var dll in Directory.EnumerateFiles(AppContext.BaseDirectory, "*.dll", SearchOption.AllDirectories))
            {
                map.TryAdd(Path.GetFileNameWithoutExtension(dll), dll);
            }
        }
        catch
        {
            // Indexing is best-effort; the recursive fallback below still works.
        }

        return map;
    }

    /// <summary>
    /// Application entry point. A second instance exists only to forward the
    /// requested path to the running instance; doing that before WPF starts
    /// skips the ~400 ms of PresentationFramework/XAML initialization every
    /// preview invocation used to pay. When the forwarder cannot reach a
    /// running instance, fall back to the normal WPF startup.
    /// </summary>
    [STAThread]
    public static void Main()
    {
        // v3.2.0: register the assembly-resolution fallback before anything
        // touches App (or any third-party assembly). The release package keeps
        // the root clean by moving every non-entry DLL into lib\; resolution
        // falls back to searching the whole app directory recursively.
        AppDomain.CurrentDomain.AssemblyResolve += (_, e) =>
        {
            // Ignore the resource fails
            // e.g. "QuickLookNext.resources, Version=0.0.0.0, Culture=neutral, PublicKeyToken=null"
            if (e.Name.Contains(".resources,"))
            {
                return null;
            }

            try
            {
                // Manually resolve the assembly fails
                // https://github.com/QL-Win/QuickLook/issues/1618
                // e.g. "System.Memory, Version=0.0.0.0, Culture=neutral, PublicKeyToken=null"
                // v3.22.0: slice the simple name instead of
                // Split(',').FirstOrDefault(), so the resolve hot path (every
                // plugin assembly load) allocates no extra array/string.
                var comma = e.Name.IndexOf(',');
                var assemblyName = comma < 0 ? e.Name : e.Name[..comma];
                if (AssemblyIndex.Value.TryGetValue(assemblyName, out var indexedPath))
                {
                    return Assembly.LoadFrom(indexedPath);
                }

                // Fallback for files added after startup (rare): scan once.
                foreach (var libPath in FetchFiles(AppDomain.CurrentDomain.BaseDirectory, assemblyName + ".dll"))
                {
                    return Assembly.LoadFrom(libPath);
                }
            }
            catch
            {
                // There is no way to resolve it
            }

            return null;

            static IEnumerable<string> FetchFiles(string rootPath, string targetFileName)
            {
                foreach (var file in Directory.EnumerateFiles(rootPath, targetFileName, SearchOption.AllDirectories))
                {
                    if (string.Equals(Path.GetFileName(file), targetFileName, StringComparison.OrdinalIgnoreCase))
                    {
                        yield return file;
                    }
                }
            }
        };

        if (StartupForwarder.TryForwardToRunningInstance())
            return;

        // v3.22.0: build the assembly index in the background so the first
        // AssemblyResolve hit (e.g. the first plugin or third-party assembly
        // touched by a preview) never pays the recursive directory scan on the
        // resolving thread. AssemblyIndex.Value is thread-safe; a concurrent
        // reader only waits for this background build, which overlaps with the
        // rest of startup instead of happening at the first preview.
        _ = Task.Run(() => AssemblyIndex.Value);

        StartDesktop();
    }

    // Keep WPF type resolution out of the JIT path of a forwarding process.
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static void StartDesktop()
    {
        App.Main();
    }
}
