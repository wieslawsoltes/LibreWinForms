// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.ComponentModel;
using System.Drawing;
using System.Drawing.Design;
using System.Runtime.InteropServices;
using System.Runtime.Serialization;
#if LIBREWINFORMS_PORTABLE
using LibreWinForms.Platform;
#endif
using Windows.Win32.System.Com;
using Windows.Win32.System.Ole;

namespace System.Windows.Forms;

/// <summary>
///  Represents the image used to paint the mouse pointer. Different cursor shapes are used to inform the user
///  what operation the mouse will have.
/// </summary>
[TypeConverter(typeof(CursorConverter))]
[Editor($"System.Drawing.Design.CursorEditor, {(Assemblies.SystemDrawingDesign)}", typeof(UITypeEditor))]
public sealed class Cursor : IDisposable, ISerializable, IHandle<HICON>, IHandle<HANDLE>, IHandle<HCURSOR>
{
    private static Size s_cursorSize = Size.Empty;

    private readonly byte[]? _cursorData;
    private HCURSOR _handle;
#if !LIBREWINFORMS_PORTABLE
    private readonly bool _freeHandle;
#endif
#if LIBREWINFORMS_PORTABLE
    private readonly LibreCursorShape? _portableShape;
    private readonly Bitmap? _portableBitmap;
    private readonly Point _portableHotSpot;
    private bool _portableDisposed;
    [ThreadStatic]
    private static Cursor? s_portableCurrent;
    [ThreadStatic]
    private static bool s_portableCurrentInitialized;
    [ThreadStatic]
    private static int s_portableDisplayCount;
#endif

    /// <summary>
    ///  If created by the <see cref="Cursors"/> class, this is the property name that created it.
    /// </summary>
    internal string? CursorsProperty { get; }

    internal unsafe Cursor(PCWSTR nResourceId, string cursorsProperty)
    {
        GC.SuppressFinalize(this);
#if !LIBREWINFORMS_PORTABLE
        _freeHandle = false;
#endif
        CursorsProperty = cursorsProperty;
#if LIBREWINFORMS_PORTABLE
        _portableShape = GetPortableShape(cursorsProperty);
#else
        _handle = PInvoke.LoadCursor(HINSTANCE.Null, nResourceId);
        if (_handle.IsNull)
        {
            throw new Win32Exception(string.Format(SR.FailedToLoadCursor, Marshal.GetLastWin32Error()));
        }
#endif
    }

    internal Cursor(string resource, string cursorsProperty)
#if !LIBREWINFORMS_PORTABLE
        : this(typeof(Cursors).Assembly.GetManifestResourceStream(typeof(Cursor), resource).OrThrowIfNull())
#endif
    {
        GC.SuppressFinalize(this);
        CursorsProperty = cursorsProperty;
#if !LIBREWINFORMS_PORTABLE
        _freeHandle = false;
#endif
#if LIBREWINFORMS_PORTABLE
        _portableShape = GetPortableShape(cursorsProperty);
#endif
    }

#if LIBREWINFORMS_PORTABLE
    internal LibreCursorShape PortableShape
        => _portableShape
            ?? throw new PlatformNotSupportedException("Only platform-provided cursors can be applied by the portable backend.");

    private static LibreCursorShape GetPortableShape(string cursorsProperty)
        => cursorsProperty switch
        {
            nameof(Cursors.AppStarting) => LibreCursorShape.AppStarting,
            nameof(Cursors.Arrow) or nameof(Cursors.Default) => LibreCursorShape.Arrow,
            nameof(Cursors.Cross) => LibreCursorShape.Cross,
            nameof(Cursors.IBeam) => LibreCursorShape.IBeam,
            nameof(Cursors.No) => LibreCursorShape.No,
            nameof(Cursors.SizeAll) => LibreCursorShape.SizeAll,
            nameof(Cursors.SizeNESW) => LibreCursorShape.SizeNESW,
            nameof(Cursors.SizeNS) => LibreCursorShape.SizeNS,
            nameof(Cursors.SizeNWSE) => LibreCursorShape.SizeNWSE,
            nameof(Cursors.SizeWE) => LibreCursorShape.SizeWE,
            nameof(Cursors.UpArrow) => LibreCursorShape.UpArrow,
            nameof(Cursors.WaitCursor) => LibreCursorShape.Wait,
            nameof(Cursors.Help) => LibreCursorShape.Help,
            nameof(Cursors.Hand) => LibreCursorShape.Hand,
            nameof(Cursors.HSplit) => LibreCursorShape.HSplit,
            nameof(Cursors.VSplit) => LibreCursorShape.VSplit,
            nameof(Cursors.NoMove2D) => LibreCursorShape.NoMove2D,
            nameof(Cursors.NoMoveHoriz) => LibreCursorShape.NoMoveHoriz,
            nameof(Cursors.NoMoveVert) => LibreCursorShape.NoMoveVert,
            nameof(Cursors.PanEast) => LibreCursorShape.PanEast,
            nameof(Cursors.PanNE) => LibreCursorShape.PanNE,
            nameof(Cursors.PanNorth) => LibreCursorShape.PanNorth,
            nameof(Cursors.PanNW) => LibreCursorShape.PanNW,
            nameof(Cursors.PanSE) => LibreCursorShape.PanSE,
            nameof(Cursors.PanSouth) => LibreCursorShape.PanSouth,
            nameof(Cursors.PanSW) => LibreCursorShape.PanSW,
            nameof(Cursors.PanWest) => LibreCursorShape.PanWest,
            _ => throw new ArgumentOutOfRangeException(
                nameof(cursorsProperty),
                cursorsProperty,
                "Unknown platform cursor property."),
        };
#endif

    /// <summary>
    ///  Initializes a new instance of the <see cref="Cursor"/> class from the specified <paramref name="handle"/>.
    /// </summary>
    public Cursor(IntPtr handle)
    {
        GC.SuppressFinalize(this);
        if (handle == 0)
        {
            throw new ArgumentException(string.Format(SR.InvalidGDIHandle, (typeof(Cursor)).Name), nameof(handle));
        }

#if !LIBREWINFORMS_PORTABLE
        _freeHandle = false;
#endif
        _handle = (HCURSOR)handle;
    }

    /// <summary>
    ///  Initializes a new instance of the <see cref="Cursor"/> class with the specified <paramref name="fileName"/>.
    /// </summary>
    public Cursor(string fileName)
    {
        _cursorData = File.ReadAllBytes(fileName);
#if !LIBREWINFORMS_PORTABLE
        _freeHandle = true;
#endif
#if LIBREWINFORMS_PORTABLE
        _portableBitmap = PortableCursorDecoder.Decode(_cursorData, out _portableHotSpot);
#else
        LoadPicture(
            new ComManagedStream(new MemoryStream(_cursorData)),
            nameof(fileName));
#endif
    }

    /// <summary>
    ///  Initializes a new instance of the <see cref="Cursor"/> class from the specified <paramref name="resource"/>.
    /// </summary>
    public Cursor(Type type, string resource)
        : this(type.OrThrowIfNull().Module.Assembly.GetManifestResourceStream(type, resource)!)
    {
    }

    /// <summary>
    ///  Initializes a new instance of the <see cref="Cursor"/> class from the
    ///  specified data <paramref name="stream"/>.
    /// </summary>
    public Cursor(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        using MemoryStream memoryStream = new();

        // Reset stream position to start, there are no gaurantees it is at the start.
        if (stream.CanSeek)
        {
            stream.Position = 0;
        }

        stream.CopyTo(memoryStream);
        _cursorData = memoryStream.ToArray();
#if !LIBREWINFORMS_PORTABLE
        _freeHandle = true;
#endif

#if LIBREWINFORMS_PORTABLE
        _portableBitmap = PortableCursorDecoder.Decode(_cursorData, out _portableHotSpot);
#else
        // stream.CopyTo causes both streams to advance. So reset it for LoadPicture.
        memoryStream.Position = 0;
        LoadPicture(
            new ComManagedStream(memoryStream),
            nameof(stream));
#endif
    }

    /// <summary>
    ///  Gets or sets a <see cref="Rectangle"/> that represents the current clipping
    ///  rectangle for this <see cref="Cursor"/> in screen coordinates.
    /// </summary>
    public static unsafe Rectangle Clip
    {
        get
        {
#if LIBREWINFORMS_PORTABLE
            return Rectangle.Empty;
#else
            PInvoke.GetClipCursor(out RECT rect);
            return rect;
#endif
        }
        set
        {
#if LIBREWINFORMS_PORTABLE
            if (!value.IsEmpty)
            {
                throw new PlatformNotSupportedException("Cursor confinement requires a platform cursor-clipping service.");
            }
#else
            if (value.IsEmpty)
            {
                PInvoke.ClipCursor((RECT*)null);
            }
            else
            {
                RECT rect = value;
                PInvoke.ClipCursor(&rect);
            }
#endif
        }
    }

    /// <summary>
    ///  Gets or sets a <see cref="Cursor"/> that represents the current mouse cursor.
    ///  The value is <see langword="null"/> if the current mouse cursor is not visible.
    /// </summary>
    public static Cursor? Current
    {
        get
        {
#if LIBREWINFORMS_PORTABLE
            return s_portableCurrentInitialized ? s_portableCurrent : Cursors.Default;
#else
            HCURSOR cursor = PInvoke.GetCursor();
            return cursor.IsNull ? null : new Cursor(cursor);
#endif
        }
        set
        {
#if LIBREWINFORMS_PORTABLE
            s_portableCurrent = value;
            s_portableCurrentInitialized = true;
            Control.ApplyPortableCursorOverride(value);
#else
            PInvoke.SetCursor(value?._handle ?? HCURSOR.Null);
#endif
        }
    }

#if LIBREWINFORMS_PORTABLE
    internal static void SetPortableCurrentFromInput(Cursor cursor)
    {
        s_portableCurrent = cursor;
        s_portableCurrentInitialized = true;
    }
#endif

    /// <summary>
    ///  Gets the Win32 handle for this <see cref="Cursor"/>.
    /// </summary>
    public IntPtr Handle
    {
        get
        {
#if LIBREWINFORMS_PORTABLE
            if (_portableShape is not null)
            {
                throw new PlatformNotSupportedException("Platform-provided portable cursors do not expose Win32 handles.");
            }
#endif
            ObjectDisposedException.ThrowIf(_handle.IsNull, this);
            return (nint)_handle;
        }
    }

    /// <summary>
    ///  Returns the "hot" location of the cursor.
    /// </summary>
    public Point HotSpot
    {
        get
        {
#if LIBREWINFORMS_PORTABLE
            ObjectDisposedException.ThrowIf(_portableDisposed, this);
            if (_portableBitmap is not null)
            {
                return _portableHotSpot;
            }

            // The system draws these; Windows' own pictures of them are 32 pixels wide and point with these places.
            if (_portableShape is { } shape)
            {
                return shape switch
                {
                    LibreCursorShape.Arrow or LibreCursorShape.AppStarting or LibreCursorShape.Help => Point.Empty,
                    LibreCursorShape.Hand => new Point(6, 0),
                    LibreCursorShape.UpArrow => new Point(Size.Width / 2, 0),
                    _ => new Point(Size.Width / 2, Size.Height / 2),
                };
            }
#endif
            using ICONINFO info = PInvokeCore.GetIconInfo(this);
            return new Point((int)info.xHotspot, (int)info.yHotspot);
        }
    }

    /// <summary>
    ///  Gets or sets a <see cref="Point"/> that specifies the current cursor position in screen coordinates.
    /// </summary>
    public static Point Position
    {
        get
        {
#if LIBREWINFORMS_PORTABLE
            return Control.MousePosition;
#else
            PInvoke.GetCursorPos(out Point p);
            return p;
#endif
        }
        set
        {
#if LIBREWINFORMS_PORTABLE
            throw new PlatformNotSupportedException("Cursor positioning requires a typed platform pointer-warp service.");
#else
            PInvoke.SetCursorPos(value.X, value.Y);
#endif
        }
    }

    /// <summary>
    ///  Gets the size of this <see cref="Cursor"/> object.
    /// </summary>
    public Size Size
    {
        get
        {
#if LIBREWINFORMS_PORTABLE
            ObjectDisposedException.ThrowIf(_portableDisposed, this);
            if (_portableBitmap is not null)
            {
                return _portableBitmap.Size;
            }
#endif

            if (s_cursorSize.IsEmpty)
            {
                s_cursorSize = SystemInformation.CursorSize;
            }

            return s_cursorSize;
        }
    }

    [SRCategory(nameof(SR.CatData))]
    [Localizable(false)]
    [Bindable(true)]
    [SRDescription(nameof(SR.ControlTagDescr))]
    [DefaultValue(null)]
    [TypeConverter(typeof(StringConverter))]
    public object? Tag { get; set; }

    HICON IHandle<HICON>.Handle => (HICON)Handle;

    HANDLE IHandle<HANDLE>.Handle => (HANDLE)Handle;
    HCURSOR IHandle<HCURSOR>.Handle => _handle;

    /// <summary>
    ///  Duplicates this the Win32 handle of this <see cref="Cursor"/>.
    /// </summary>
    public IntPtr CopyHandle()
    {
        Size sz = Size;
        return (nint)PInvokeCore.CopyCursor(this, sz.Width, sz.Height, IMAGE_FLAGS.LR_DEFAULTCOLOR);
    }

    /// <summary>
    ///  Cleans up the resources allocated by this object. Once called, the cursor object is no longer useful.
    /// </summary>
    public void Dispose()
    {
#if LIBREWINFORMS_PORTABLE
        if (_portableBitmap is not null && !_portableDisposed)
        {
            _portableDisposed = true;
            _portableBitmap.Dispose();
        }
#else
        if (!_handle.IsNull && _freeHandle)
        {
            PInvoke.DestroyCursor(_handle);
            _handle = HCURSOR.Null;
        }
#endif

        GC.SuppressFinalize(this);
    }

    /// <summary>
    ///  Draws this image to a graphics object. The drawing command originates on the graphics
    ///  object, but a graphics object generally has no idea how to render a given image. So,
    ///  it passes the call to the actual image. This version crops the image to the given
    ///  dimensions and allows the user to specify a rectangle within the image to draw.
    /// </summary>
    private void DrawImageCore(Graphics graphics, Rectangle imageRect, Rectangle targetRect, bool stretch)
    {
        ArgumentNullException.ThrowIfNull(graphics);

#if LIBREWINFORMS_PORTABLE
        ObjectDisposedException.ThrowIf(_portableDisposed, this);
        if (_portableBitmap is null)
        {
            throw new NotSupportedException(
                "Platform-provided cursors are rendered by the window host and do not expose bitmap pixels.");
        }

        int targetX = targetRect.IsEmpty ? 0 : targetRect.X;
        int targetY = targetRect.IsEmpty ? 0 : targetRect.Y;
        int targetWidth = targetRect.IsEmpty ? _portableBitmap.Width : Math.Max(0, targetRect.Width);
        int targetHeight = targetRect.IsEmpty ? _portableBitmap.Height : Math.Max(0, targetRect.Height);
        int sourceX = imageRect.IsEmpty ? 0 : imageRect.X;
        int sourceY = imageRect.IsEmpty ? 0 : imageRect.Y;
        int sourceWidth = imageRect.IsEmpty ? _portableBitmap.Width : Math.Max(0, imageRect.Width);
        int sourceHeight = imageRect.IsEmpty ? _portableBitmap.Height : Math.Max(0, imageRect.Height);

        if (!stretch)
        {
            targetWidth = Math.Min(targetWidth, sourceWidth);
            targetHeight = Math.Min(targetHeight, sourceHeight);
            sourceWidth = targetWidth;
            sourceHeight = targetHeight;
        }

        if (targetWidth == 0 || targetHeight == 0 || sourceWidth == 0 || sourceHeight == 0)
        {
            return;
        }

        graphics.DrawImage(
            _portableBitmap,
            new Rectangle(targetX, targetY, targetWidth, targetHeight),
            new Rectangle(sourceX, sourceY, sourceWidth, sourceHeight),
            GraphicsUnit.Pixel);
#else
        // Support GDI+ Translate method
        targetRect.X += (int)graphics.Transform.OffsetX;
        targetRect.Y += (int)graphics.Transform.OffsetY;

        using DeviceContextHdcScope dc = graphics.ToHdcScope(ApplyGraphicsProperties.None);

        int imageX = 0;
        int imageY = 0;
        int imageWidth;
        int imageHeight;
        int targetX = 0;
        int targetY = 0;
        int targetWidth = 0;
        int targetHeight = 0;

        Size cursorSize = Size;

        // compute the dimensions of the icon, if needed
        if (!imageRect.IsEmpty)
        {
            imageX = imageRect.X;
            imageY = imageRect.Y;
            imageWidth = imageRect.Width;
            imageHeight = imageRect.Height;
        }
        else
        {
            imageWidth = cursorSize.Width;
            imageHeight = cursorSize.Height;
        }

        if (!targetRect.IsEmpty)
        {
            targetX = targetRect.X;
            targetY = targetRect.Y;
            targetWidth = targetRect.Width;
            targetHeight = targetRect.Height;
        }
        else
        {
            targetWidth = cursorSize.Width;
            targetHeight = cursorSize.Height;
        }

        int drawWidth, drawHeight;
        int clipWidth, clipHeight;

        if (stretch)
        {
            // Short circuit the simple case of blasting an icon to the screen
            if (targetWidth == imageWidth && targetHeight == imageHeight
                && imageX == 0 && imageY == 0
                && imageWidth == cursorSize.Width && imageHeight == cursorSize.Height)
            {
                PInvokeCore.DrawIcon(dc, targetX, targetY, this);
                return;
            }

            drawWidth = cursorSize.Width * targetWidth / imageWidth;
            drawHeight = cursorSize.Height * targetHeight / imageHeight;
            clipWidth = targetWidth;
            clipHeight = targetHeight;
        }
        else
        {
            // Short circuit the simple case of blasting an icon to the screen
            if (imageX == 0 && imageY == 0
                && cursorSize.Width <= targetWidth && cursorSize.Height <= targetHeight
                && cursorSize.Width == imageWidth && cursorSize.Height == imageHeight)
            {
                PInvokeCore.DrawIcon(dc, targetX, targetY, this);
                return;
            }

            drawWidth = cursorSize.Width;
            drawHeight = cursorSize.Height;
            clipWidth = targetWidth < imageWidth ? targetWidth : imageWidth;
            clipHeight = targetHeight < imageHeight ? targetHeight : imageHeight;
        }

        // The ROP is SRCCOPY, so we can be simple here and take advantage of clipping regions.
        // Drawing the cursor is merely a matter of offsetting and clipping.
        PInvoke.IntersectClipRect(dc, targetX, targetY, targetX + clipWidth, targetY + clipHeight);
        PInvokeCore.DrawIconEx(
            (HDC)dc,
            targetX - imageX,
            targetY - imageY,
            this,
            drawWidth,
            drawHeight);

        // Let GDI+ restore clipping
        return;
#endif
    }

    /// <summary>
    ///  Draws this <see cref="Cursor"/> to a <see cref="Graphics"/>.
    /// </summary>
    public void Draw(Graphics g, Rectangle targetRect)
    {
        DrawImageCore(g, Rectangle.Empty, targetRect, stretch: false);
    }

    /// <summary>
    ///  Draws this <see cref="Cursor"/> to a <see cref="Graphics"/>.
    /// </summary>
    public void DrawStretched(Graphics g, Rectangle targetRect)
    {
        DrawImageCore(g, Rectangle.Empty, targetRect, stretch: true);
    }

    ~Cursor() => Dispose();

    void ISerializable.GetObjectData(SerializationInfo si, StreamingContext context)
    {
        throw new PlatformNotSupportedException();
    }

    /// <summary>
    ///  Hides the cursor. For every call to Cursor.hide() there must be a balancing call to Cursor.show().
    /// </summary>
    public static void Hide()
    {
#if LIBREWINFORMS_PORTABLE
        if (--s_portableDisplayCount == -1)
        {
            Control.ApplyPortableCursorVisibility(visible: false);
        }
#else
        PInvoke.ShowCursor(bShow: false);
#endif
    }

    private Size GetIconSize(HICON iconHandle)
    {
        // this code is adapted from Icon.GetIconSize please take this into account when changing this

        using ICONINFO info = PInvokeCore.GetIconInfo(iconHandle);
        if (!info.hbmColor.IsNull)
        {
            PInvokeCore.GetObject(info.hbmColor, out BITMAP bitmap);
            return new Size(bitmap.bmWidth, bitmap.bmHeight);
        }
        else if (!info.hbmMask.IsNull)
        {
            PInvokeCore.GetObject(info.hbmMask, out BITMAP bitmap);
            return new Size(bitmap.bmWidth, bitmap.bmHeight / 2);
        }
        else
        {
            return Size;
        }
    }

    /// <summary>
    ///  Loads a picture from the requested stream.
    /// </summary>
    private unsafe void LoadPicture(IStream.Interface stream, string paramName)
    {
        Debug.Assert(stream is not null, "Stream should be validated before this method is called.");

        try
        {
            using ComScope<IPicture> picture = new(null);
            PInvokeCore.OleCreatePictureIndirect(lpPictDesc: null, IID.Get<IPicture>(), fOwn: true, picture).ThrowOnFailure();

            using ComScope<IPersistStream> persist = new(null);
            picture.Value->QueryInterface(IID.Get<IPersistStream>(), persist).ThrowOnFailure();

            using var pStream = ComHelpers.GetComScope<IStream>(stream);
            persist.Value->Load(pStream);
            picture.Value->get_Type(out PICTYPE type).ThrowOnFailure();

            if (type == PICTYPE.PICTYPE_ICON)
            {
                picture.Value->get_Handle(out OLE_HANDLE oleHandle);
                HICON cursorHandle = (HICON)oleHandle;
                Size picSize = ScaleHelper.ScaleToDpi(GetIconSize(cursorHandle), ScaleHelper.InitialSystemDpi);

                _handle = (HCURSOR)PInvokeCore.CopyImage(
                    (HANDLE)cursorHandle.Value,
                    GDI_IMAGE_TYPE.IMAGE_CURSOR,
                    picSize.Width,
                    picSize.Height,
                    IMAGE_FLAGS.LR_DEFAULTCOLOR).Value;

                if (_handle.IsNull)
                {
                    throw new Win32Exception(string.Format(SR.FailedToLoadCursor, Marshal.GetLastWin32Error()));
                }
            }
            else
            {
                throw new ArgumentException(string.Format(SR.InvalidPictureType, nameof(picture), nameof(Cursor)), paramName);
            }
        }
        catch (COMException e)
        {
            throw new ArgumentException(SR.InvalidPictureFormat, paramName, e);
        }
    }

    /// <summary>
    ///  Saves a picture from the requested stream.
    /// </summary>
    internal unsafe byte[] GetData()
    {
        if (_cursorData is null)
        {
            throw CursorsProperty is null
                ? new InvalidOperationException(SR.InvalidPictureFormat)
                : new FormatException(SR.CursorCannotCovertToBytes);
        }

        return (byte[])_cursorData.Clone();
    }

    /// <summary>
    ///  Displays the cursor. For every call to Cursor.show() there must have been
    ///  a previous call to Cursor.hide().
    /// </summary>
    public static void Show()
    {
#if LIBREWINFORMS_PORTABLE
        if (++s_portableDisplayCount == 0)
        {
            Control.ApplyPortableCursorVisibility(visible: true);
        }
#else
        PInvoke.ShowCursor(bShow: true);
#endif
    }

    /// <summary>
    ///  Retrieves a human readable string representing this <see cref="Cursor"/>.
    /// </summary>
    public override string ToString() => $"[Cursor: {CursorsProperty ?? base.ToString()}]";

    public static bool operator ==(Cursor? left, Cursor? right)
    {
        if (right is null || left is null)
        {
            return left is null && right is null;
        }

#if LIBREWINFORMS_PORTABLE
        if (left._portableShape is not null || right._portableShape is not null)
        {
            return left._portableShape == right._portableShape;
        }
#endif

        return left._handle == right._handle;
    }

    public static bool operator !=(Cursor? left, Cursor? right) => !(left == right);

    public override unsafe int GetHashCode()
    {
#if LIBREWINFORMS_PORTABLE
        if (_portableShape is { } shape)
        {
            return shape.GetHashCode();
        }
#endif

        return (int)_handle.Value;
    }

    public override bool Equals(object? obj) => obj is Cursor cursor && this == cursor;
}
