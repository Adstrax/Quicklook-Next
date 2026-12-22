// Copyright © 2017-2026 QL-Win Contributors
//
// This file is part of QuickLookNext program.
//
// This program is free software: you can redistribute it and/or modify
// it under the terms of the GNU General Public License as published by
// the Free Software Foundation, either version 3 of the License, or
// (at your option) any later version.

using System;
using System.IO;
using System.Security;
using System.Xml;

namespace QuickLook.Plugin.OfficeViewer;

/// <summary>
/// Turns parser exceptions into a short explanation a reader can act on.
/// Technical exception text remains in the diagnostic log.
/// </summary>
internal static class OfficeFailureDetails
{
    internal static string Describe(Exception error)
    {
        var cause = error?.GetBaseException();
        if (cause is null)
            return "The preview renderer could not read this file.";

        if (cause is UnauthorizedAccessException or SecurityException)
            return "Windows denied access to this file.";

        if (cause is FileNotFoundException or DirectoryNotFoundException)
            return "The file is no longer available.";

        if (cause is InvalidDataException invalidData)
        {
            var message = invalidData.Message.Trim();
            if (IsMissingPackagePart(message))
                return message;

            return "The file is damaged or incomplete.";
        }

        if (cause is XmlException)
            return "The file contains malformed content and cannot be displayed.";

        if (cause is NotSupportedException)
            return "This Office format is not supported by the built-in preview.";

        if (cause is IOException)
            return "The file could not be read. Close any app that is using it and try again.";

        return "The preview renderer could not read this file.";
    }

    private static bool IsMissingPackagePart(string message)
    {
        return message.EndsWith("is missing.", StringComparison.Ordinal) &&
               message.Contains('/', StringComparison.Ordinal);
    }
}
