// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using FerroUI.Host.Interop;
using LibreWinForms.Platform;

namespace LibreWinForms.FerroUI;

internal enum FerroReversibleDrawingKind
{
    Frame,
    Line,
    FillRectangle,
}

internal readonly record struct FerroReversibleDrawingOperation(
    FerroReversibleDrawingKind Kind,
    LibreRectangle Rectangle,
    LibrePoint Start,
    LibrePoint End,
    LibreArgbColor BackColor,
    LibreReversibleFrameStyle FrameStyle)
{
    internal static FerroReversibleDrawingOperation CreateFrame(
        LibreRectangle rectangle,
        LibreArgbColor backColor,
        LibreReversibleFrameStyle style)
        => new(FerroReversibleDrawingKind.Frame, rectangle, default, default, backColor, style);

    internal static FerroReversibleDrawingOperation CreateLine(
        LibrePoint start,
        LibrePoint end,
        LibreArgbColor backColor)
        => new(FerroReversibleDrawingKind.Line, default, start, end, backColor, default);

    internal static FerroReversibleDrawingOperation CreateFillRectangle(
        LibreRectangle rectangle,
        LibreArgbColor backColor)
        => new(FerroReversibleDrawingKind.FillRectangle, rectangle, default, default, backColor, default);
}

/// <summary>
/// Stores retained reversible screen-feedback operations. Issuing an identical operation a second
/// time toggles it off, matching canonical WinForms <c>ControlPaint.DrawReversible*</c> semantics
/// and rendering directly via <c>'FHS1'</c> compositor primitives.
/// </summary>
internal sealed class FerroReversibleDrawingStore
{
    private readonly Lock _lock = new();
    private readonly List<FerroReversibleDrawingOperation> _operations = [];

    internal IReadOnlyList<FerroReversibleDrawingOperation> Toggle(FerroReversibleDrawingOperation operation)
    {
        lock (_lock)
        {
            int index = _operations.IndexOf(operation);
            if (index >= 0)
            {
                _operations.RemoveAt(index);
            }
            else
            {
                _operations.Add(operation);
            }

            return [.. _operations];
        }
    }

    internal IReadOnlyList<FerroReversibleDrawingOperation> Snapshot()
    {
        lock (_lock)
        {
            return [.. _operations];
        }
    }

    internal static void EncodeOperations(
        FerroSceneWriter writer,
        LibrePoint windowOrigin,
        IReadOnlyList<FerroReversibleDrawingOperation> operations)
    {
        for (int i = 0; i < operations.Count; i++)
        {
            FerroReversibleDrawingOperation op = operations[i];
            uint strokeColor = InvertColorToRgba8(op.BackColor);
            switch (op.Kind)
            {
                case FerroReversibleDrawingKind.Frame:
                {
                    float x = op.Rectangle.X - windowOrigin.X;
                    float y = op.Rectangle.Y - windowOrigin.Y;
                    float w = op.Rectangle.Width;
                    float h = op.Rectangle.Height;
                    float strokeWidth = op.FrameStyle == LibreReversibleFrameStyle.Thick ? 2f : 1f;
                    writer.DrawRect(x, y, w, h, 0f, 0f, 0u, strokeColor, strokeWidth);
                    break;
                }

                case FerroReversibleDrawingKind.Line:
                {
                    writer.DrawLine(
                        op.Start.X - windowOrigin.X,
                        op.Start.Y - windowOrigin.Y,
                        op.End.X - windowOrigin.X,
                        op.End.Y - windowOrigin.Y,
                        strokeColor,
                        1f,
                        FerroHostLineCap.Flat);
                    break;
                }

                case FerroReversibleDrawingKind.FillRectangle:
                {
                    float x = op.Rectangle.X - windowOrigin.X;
                    float y = op.Rectangle.Y - windowOrigin.Y;
                    uint fillColor = (strokeColor & 0xFFFFFF00u) | 0x80u;
                    writer.DrawRect(x, y, op.Rectangle.Width, op.Rectangle.Height, 0f, 0f, fillColor, 0u, 0f);
                    break;
                }
            }
        }
    }

    private static uint InvertColorToRgba8(LibreArgbColor backColor)
    {
        uint u = unchecked((uint)backColor.Value);
        byte r = (byte)(255 - ((u >> 16) & 0xFFu));
        byte g = (byte)(255 - ((u >> 8) & 0xFFu));
        byte b = (byte)(255 - (u & 0xFFu));
        return FerroHostColor.FromRgba(r, g, b, 0xFF);
    }
}
