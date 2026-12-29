// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

namespace LibreWinForms.Drawing.Abstractions;

/// <summary>An immutable backend-owned 2D bitmap resource.</summary>
public interface ILibreDrawingBitmap : IDisposable
{
    int Width { get; }

    int Height { get; }

    /// <summary>Opaque backend resource identifier (0 when managed-only).</summary>
    ulong NativeHandle { get; }
}

/// <summary>An immutable backend-owned vector path or boolean-combined geometry.</summary>
public interface ILibreDrawingGeometry : IDisposable
{
    /// <summary>Opaque backend resource identifier (0 when managed-only).</summary>
    ulong NativeHandle { get; }

    LibreDrawingRectF GetBounds();

    bool HitTest(float x, float y, float strokeWidth = 0f);
}

/// <summary>An immutable backend-owned shaped glyph run ready for repeated drawing.</summary>
public interface ILibreDrawingGlyphRun : IDisposable
{
    /// <summary>Opaque backend resource identifier (0 when managed-only).</summary>
    ulong NativeHandle { get; }

    LibreDrawingTextMetrics Metrics { get; }
}
