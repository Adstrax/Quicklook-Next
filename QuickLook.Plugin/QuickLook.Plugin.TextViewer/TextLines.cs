using System;
using System.Text;
using System.Threading;

namespace QuickLook.Plugin.TextViewer;

internal static class TextLines
{
    internal const int Limit = 10000;
    internal const string Marker = "⁞⁞[TRUNCATED]⁞⁞";

    internal static bool Truncate(ref string text, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        StringBuilder output = null;
        int copied = 0;
        int start = 0;
        int checkpoint = 65536;
        while (text.Length - start > Limit)
        {
            if (start >= checkpoint)
            {
                token.ThrowIfCancellationRequested();
                checkpoint = start + 65536;
            }

            int length = text.AsSpan(start).IndexOfAny('\r', '\n');
            if (length < 0)
                length = text.Length - start;
            if (length > Limit)
            {
                output ??= new StringBuilder();
                int keep = Limit - Marker.Length;
                if (char.IsSurrogatePair(text, start + keep - 1))
                    keep--;
                output.Append(text, copied, start - copied + keep).Append(Marker);
                copied = start + length;
            }
            // Keep line endings in the untouched spans, including both halves of CRLF.
            start += length;
            if (start == text.Length)
                break;
            if (text[start++] == '\r' && start < text.Length && text[start] == '\n')
                start++;
        }
        if (output == null)
            return false;
        text = output.Append(text, copied, text.Length - copied).ToString();
        return true;
    }
}
