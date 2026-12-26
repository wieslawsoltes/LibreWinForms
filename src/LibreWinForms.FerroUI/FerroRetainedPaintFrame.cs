// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Buffers;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using FerroUI.Host.Interop;
using LibreWinForms.Drawing.Abstractions;
using LibreWinForms.Platform;

namespace LibreWinForms.FerroUI;

/// <summary>
/// Extended frame-scoped retained control layer providing both canonical <see cref="System.Drawing.Graphics"/>
/// and direct zero-P/Invoke <see cref="ILibreDrawingCommandSink"/> access into the control's <c>'FHS1'</c> visual.
/// </summary>
public interface IFerroPaintLayer : ILibrePaintLayer
{
    /// <summary>The native compositor visual ID owned by this control layer.</summary>
    uint VisualId { get; }

    /// <summary><see langword="true"/> when the layer was skipped because it did not intersect the dirty rect.</summary>
    bool IsRetainedUnchanged { get; }

    /// <summary>
    /// Direct zero-allocation <c>'FHS1'</c> command sink for this layer, or <see langword="null"/>
    /// when <see cref="IsRetainedUnchanged"/> is <see langword="true"/>.
    /// </summary>
    ILibreDrawingCommandSink? CommandSink { get; }
}

/// <summary>
/// Frame-scoped <see cref="ILibreRetainedPaintFrame"/> backed by <see cref="FerroRetainedSceneTree"/>
/// and <see cref="FerroSceneWriter"/> (<c>'FHS1'</c>).
/// </summary>
public sealed class FerroRetainedPaintFrame : ILibreRetainedPaintFrame
{
    private readonly FerroRetainedSceneTree _tree;
    private readonly FerroSceneWriter _frameWriter;
    private readonly FerroSceneWriter _fallbackWriter;
    private readonly Func<LibreRectangle, FerroGraphicsSurface?>? _graphicsSurfaceFactory;
    private readonly FerroRenderer? _renderer;
    private readonly HashSet<LibreHandle> _visited = [];
    private readonly List<uint> _orderedVisualIds = [];
    private FerroDrawingCommandSink? _fallbackSink;
    private FerroGraphicsSurface? _fallbackSurface;
    private bool _fallbackStarted;
    private int _repaintedLayers;
    private int _reusedLayers;
    private bool _completed;

    internal FerroRetainedPaintFrame(
        FerroRetainedSceneTree tree,
        FerroSceneWriter frameWriter,
        FerroSceneWriter fallbackWriter,
        LibreRectangle surfaceBounds,
        LibreRectangle dirtyRectangle,
        Func<LibreRectangle, FerroGraphicsSurface?>? graphicsSurfaceFactory,
        FerroRenderer? renderer)
    {
        _tree = tree ?? throw new ArgumentNullException(nameof(tree));
        _frameWriter = frameWriter ?? throw new ArgumentNullException(nameof(frameWriter));
        _fallbackWriter = fallbackWriter ?? throw new ArgumentNullException(nameof(fallbackWriter));
        SurfaceBounds = surfaceBounds;
        DirtyRectangle = dirtyRectangle;
        _graphicsSurfaceFactory = graphicsSurfaceFactory;
        _renderer = renderer;
    }

    public LibreRectangle SurfaceBounds { get; }

    public LibreRectangle DirtyRectangle { get; }

    /// <summary>
    /// Direct zero-P/Invoke <c>'FHS1'</c> command sink targeting Band 1 (fallback visual).
    /// </summary>
    public ILibreDrawingCommandSink FallbackSink
    {
        get
        {
            ObjectDisposedException.ThrowIf(_completed, this);
            EnsureFallbackStarted();
            _fallbackSink ??= new FerroDrawingCommandSink(_fallbackWriter, ownsWriter: false);
            return _fallbackSink;
        }
    }

    /// <summary>
    /// Lazily creates a canonical <see cref="System.Drawing.Graphics"/> surface for Band 1 (fallback visual).
    /// Accessing only <see cref="FallbackSink"/> or <see cref="OpenFerroLayer"/> avoids allocating any
    /// <see cref="System.Drawing.Bitmap"/> or <see cref="System.Drawing.Graphics"/> instance.
    /// </summary>
    public Graphics Graphics
    {
        get
        {
            ObjectDisposedException.ThrowIf(_completed, this);
            if (_fallbackSurface is null)
            {
                EnsureFallbackStarted();
                _fallbackSurface = CreateGraphicsSurface(SurfaceBounds);
            }

            return _fallbackSurface.Graphics;
        }
    }

    public ILibrePaintLayer OpenLayer(
        LibreHandle target,
        LibreRectangle bounds,
        LibreRectangle clipRectangle)
        => OpenFerroLayer(target, bounds, clipRectangle);

    public IFerroPaintLayer OpenFerroLayer(
        LibreHandle target,
        LibreRectangle bounds,
        LibreRectangle clipRectangle)
    {
        ObjectDisposedException.ThrowIf(_completed, this);
        if (target.IsNull)
        {
            throw new ArgumentException("A retained paint layer requires a live control handle.", nameof(target));
        }

        if (!_visited.Add(target))
        {
            throw new InvalidOperationException("A control can open only one retained layer per paint frame.");
        }

        FerroRetainedSceneTree.LayerOpenResult result = _tree.OpenOrReuseLayer(
            target,
            bounds,
            clipRectangle,
            DirtyRectangle,
            _orderedVisualIds);

        if (!result.NeedsRepaint)
        {
            _reusedLayers++;
            return new EmptyFerroPaintLayer(result.State.VisualId);
        }

        _repaintedLayers++;
        _frameWriter.BeginDrawList(result.State.VisualId);
        return new RecordingFerroPaintLayer(
            this,
            result.State,
            _frameWriter,
            bounds,
            clipRectangle,
            _renderer);
    }

    internal void Complete()
    {
        if (_completed)
        {
            return;
        }

        _completed = true;

        if (_fallbackSurface is not null)
        {
            if (_renderer is not null)
            {
                FerroBitmap? bitmap = _fallbackSurface.UploadToFerroBitmap(_renderer);
                _tree.ReplaceFallbackBitmap(bitmap);
                if (bitmap is not null)
                {
                    _fallbackWriter.DrawBitmap(
                        bitmap,
                        0f,
                        0f,
                        _fallbackSurface.Width,
                        _fallbackSurface.Height,
                        0f,
                        0f,
                        SurfaceBounds.Width,
                        SurfaceBounds.Height);
                }
            }

            _fallbackSurface.Dispose();
            _fallbackSurface = null;
        }

        _fallbackSink?.Dispose();
        _fallbackSink = null;

        _tree.CompleteFrame(
            _visited,
            _orderedVisualIds,
            _repaintedLayers,
            _reusedLayers,
            _fallbackStarted);
    }

    private void EnsureFallbackStarted()
    {
        if (!_fallbackStarted)
        {
            _fallbackStarted = true;
            _fallbackWriter.BeginDrawList(FerroRetainedSceneTree.FallbackVisualId);
        }
    }

    internal FerroGraphicsSurface CreateGraphicsSurface(LibreRectangle bounds)
    {
        FerroGraphicsSurface? custom = _graphicsSurfaceFactory?.Invoke(bounds);
        if (custom is not null)
        {
            return custom;
        }

        return FerroGraphicsSurface.CreateBitmapBacked(
            Math.Max(1, bounds.Width),
            Math.Max(1, bounds.Height));
    }

    private sealed class RecordingFerroPaintLayer : IFerroPaintLayer
    {
        private readonly FerroRetainedPaintFrame _owner;
        private readonly FerroRetainedSceneTree.RetainedLayerState _state;
        private readonly FerroSceneWriter _writer;
        private readonly LibreRectangle _bounds;
        private readonly LibreRectangle _clipRectangle;
        private readonly FerroRenderer? _renderer;
        private readonly FerroDrawingCommandSink _sink;
        private FerroGraphicsSurface? _surface;
        private int _disposed;

        internal RecordingFerroPaintLayer(
            FerroRetainedPaintFrame owner,
            FerroRetainedSceneTree.RetainedLayerState state,
            FerroSceneWriter writer,
            LibreRectangle bounds,
            LibreRectangle clipRectangle,
            FerroRenderer? renderer)
        {
            _owner = owner;
            _state = state;
            _writer = writer;
            _bounds = bounds;
            _clipRectangle = clipRectangle;
            _renderer = renderer;
            _sink = new FerroDrawingCommandSink(writer, ownsWriter: false);
        }

        public uint VisualId => _state.VisualId;

        public bool IsRetainedUnchanged => false;

        public ILibreDrawingCommandSink? CommandSink => Volatile.Read(ref _disposed) == 0 ? _sink : null;

        public Graphics? Graphics
        {
            get
            {
                if (Volatile.Read(ref _disposed) != 0)
                {
                    return null;
                }

                if (_surface is null)
                {
                    _surface = _owner.CreateGraphicsSurface(_bounds);
                    _surface.Graphics.SetClip(new RectangleF(
                        _clipRectangle.X - _bounds.X,
                        _clipRectangle.Y - _bounds.Y,
                        _clipRectangle.Width,
                        _clipRectangle.Height));
                }

                return _surface.Graphics;
            }
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
            {
                return;
            }

            if (_surface is not null)
            {
                if (_renderer is not null)
                {
                    FerroBitmap? uploaded = _surface.UploadToFerroBitmap(_renderer);
                    _state.ReplaceOwnedBitmap(uploaded);
                    if (uploaded is not null)
                    {
                        _writer.DrawBitmap(
                            uploaded,
                            0f,
                            0f,
                            _surface.Width,
                            _surface.Height,
                            0f,
                            0f,
                            _bounds.Width,
                            _bounds.Height);
                    }
                }

                _surface.Dispose();
                _surface = null;
            }

            _sink.Dispose();
            _writer.EndDrawList();
        }
    }

    private sealed class EmptyFerroPaintLayer(uint visualId) : IFerroPaintLayer
    {
        public uint VisualId { get; } = visualId;

        public bool IsRetainedUnchanged => true;

        public ILibreDrawingCommandSink? CommandSink => null;

        public Graphics? Graphics => null;

        public void Dispose()
        {
        }
    }
}

/// <summary>
/// Bitmap-backed <see cref="System.Drawing.Graphics"/> surface that bridges canonical GDI+ drawing calls
/// into FerroUI's RGBA8 native bitmap upload path.
/// </summary>
public sealed class FerroGraphicsSurface : IDisposable
{
    private readonly Bitmap _bitmap;
    private readonly Graphics _graphics;
    private readonly Action<FerroGraphicsSurface>? _onDispose;
    private int _disposed;

    private FerroGraphicsSurface(Bitmap bitmap, Graphics graphics, Action<FerroGraphicsSurface>? onDispose)
    {
        _bitmap = bitmap;
        _graphics = graphics;
        _onDispose = onDispose;
    }

    public int Width => _bitmap.Width;

    public int Height => _bitmap.Height;

    public Graphics Graphics => _graphics;

    public static FerroGraphicsSurface CreateBitmapBacked(
        int width,
        int height,
        Action<FerroGraphicsSurface>? onDispose = null)
    {
        int safeWidth = Math.Max(1, width);
        int safeHeight = Math.Max(1, height);
        Bitmap bitmap = new(safeWidth, safeHeight, PixelFormat.Format32bppArgb);
        try
        {
            Graphics graphics = Graphics.FromImage(bitmap);
            return new FerroGraphicsSurface(bitmap, graphics, onDispose);
        }
        catch
        {
            bitmap.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Converts the bitmap's 32bpp BGRA pixels into tightly packed RGBA8 and uploads them into
    /// a native <see cref="FerroBitmap"/> handle using a pooled staging buffer.
    /// </summary>
    public FerroBitmap? UploadToFerroBitmap(FerroRenderer renderer)
    {
        ArgumentNullException.ThrowIfNull(renderer);
        int width = _bitmap.Width;
        int height = _bitmap.Height;
        if (width <= 0 || height <= 0)
        {
            return null;
        }

        _graphics.Flush();
        int dstStride = checked(width * 4);
        int totalBytes = checked(dstStride * height);
        byte[] rgba = ArrayPool<byte>.Shared.Rent(totalBytes);
        try
        {
            Rectangle rect = new(0, 0, width, height);
            BitmapData data = _bitmap.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                int srcStride = data.Stride;
                int absStride = Math.Abs(srcStride);
                byte[] rowBuf = ArrayPool<byte>.Shared.Rent(absStride);
                try
                {
                    for (int y = 0; y < height; y++)
                    {
                        nint rowPtr = data.Scan0 + (y * srcStride);
                        Marshal.Copy(rowPtr, rowBuf, 0, dstStride);
                        int dstRow = y * dstStride;
                        for (int x = 0; x < dstStride; x += 4)
                        {
                            // Format32bppArgb in memory on little-endian is B, G, R, A -> swap to R, G, B, A.
                            rgba[dstRow + x + 0] = rowBuf[x + 2];
                            rgba[dstRow + x + 1] = rowBuf[x + 1];
                            rgba[dstRow + x + 2] = rowBuf[x + 0];
                            rgba[dstRow + x + 3] = rowBuf[x + 3];
                        }
                    }
                }
                finally
                {
                    ArrayPool<byte>.Shared.Return(rowBuf);
                }
            }
            finally
            {
                _bitmap.UnlockBits(data);
            }

            return renderer.CreateBitmapRgba((uint)width, (uint)height, (uint)dstStride, rgba.AsSpan(0, totalBytes));
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(rgba);
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        try
        {
            _onDispose?.Invoke(this);
        }
        finally
        {
            _graphics.Dispose();
            _bitmap.Dispose();
        }
    }
}
