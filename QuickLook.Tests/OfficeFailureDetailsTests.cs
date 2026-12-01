// Copyright © 2017-2026 QL-Win Contributors
//
// This file is part of QuickLookNext program.
//
// This program is free software: you can redistribute it and/or modify
// it under the terms of the GNU General Public License as published by
// the Free Software Foundation, either version 3 of the License, or
// (at your option) any later version.

using QuickLook.Plugin.OfficeViewer;
using System;
using System.IO;
using System.Security;
using System.Xml;

namespace QuickLook.Tests;

internal class OfficeFailureDetailsTests
{
    public void MissingPackagePartKeepsTheActionablePartPath()
    {
        var error = new InvalidDataException(
            "Required package part 'word/document.xml' is missing.");

        Assert.Equal(
            "Required package part 'word/document.xml' is missing.",
            OfficeFailureDetails.Describe(error),
            "the missing package part remains identifiable");
    }

    public void DamagedZipUsesAShortExplanation()
    {
        Assert.Equal(
            "The file is damaged or incomplete.",
            OfficeFailureDetails.Describe(
                new InvalidDataException("End of Central Directory record could not be found.")),
            "technical ZIP text is not shown to the reader");
    }

    public void MalformedXmlUsesAShortExplanation()
    {
        Assert.Equal(
            "The file contains malformed content and cannot be displayed.",
            OfficeFailureDetails.Describe(new XmlException("Unexpected end tag.")),
            "malformed OOXML is explained without exposing parser internals");
    }

    public void AccessErrorsExplainTheWindowsPermission()
    {
        Assert.Equal(
            "Windows denied access to this file.",
            OfficeFailureDetails.Describe(new UnauthorizedAccessException("Access is denied.")),
            "permission failures are actionable");
        Assert.Equal(
            "Windows denied access to this file.",
            OfficeFailureDetails.Describe(new SecurityException("Security error.")),
            "security failures use the same stable explanation");
    }

    public void UnknownErrorsDoNotExposeTechnicalMessages()
    {
        var detail = OfficeFailureDetails.Describe(
            new InvalidOperationException("SECRET internal parser state"));

        Assert.Equal(
            "The preview renderer could not read this file.",
            detail,
            "unknown exception text remains in diagnostics only");
    }
}
