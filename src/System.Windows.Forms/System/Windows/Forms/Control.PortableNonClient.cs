// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#if LIBREWINFORMS_PORTABLE
using System.Drawing;
using System.Drawing.Drawing2D;

namespace System.Windows.Forms;

public partial class Control
{
    // Logical child controls own these source adornments. Native top-level
    // decorations remain outside the backend's drawable client surface.
    internal virtual Padding PortableNonClientInsets => Padding.Empty;
    internal virtual Padding PortableWindowAdornments => PortableNonClientInsets;
    private Padding PortableClientSizeInsets => IsHandleCreated ? PortableNonClientInsets : PortableWindowAdornments;

    internal virtual void PaintPortableNonClient(PaintEventArgs e) { }
    internal virtual void PaintPortableClientBorder(PaintEventArgs e) { }

    internal Rectangle PortableClientRectangle
    {
        get
        {
            Padding insets = PortableNonClientInsets;
            return new Rectangle(0, 0, Math.Max(0, Width - insets.Horizontal), Math.Max(0, Height - insets.Vertical));
        }
    }

    private Rectangle PortableClientBoundsInWindow
    {
        get
        {
            Padding insets = PortableNonClientInsets;
            return new Rectangle(new Point(insets.Left, insets.Top), PortableClientRectangle.Size);
        }
    }

    private void PaintPortableClientAndFrame(Graphics graphics, Rectangle windowClip)
    {
        if (PortableNonClientInsets == Padding.Empty)
        {
            PaintPortableClient(graphics, windowClip);
            return;
        }

        GraphicsState state = graphics.Save();
        try
        {
            graphics.SetClip(windowClip, CombineMode.Intersect);
            graphics.ExcludeClip(PortableClientBoundsInWindow);
            using (PaintEventArgs frame = new(graphics, windowClip))
            {
                PaintPortableNonClient(frame);
            }
        }
        finally { graphics.Restore(state); }

        Rectangle client = PortableClientBoundsInWindow;
        Rectangle clip = Rectangle.Intersect(windowClip, client);
        if (clip.Width <= 0 || clip.Height <= 0) return;
        clip.Offset(-client.X, -client.Y);
        using PortableWindowPainting painting = new(graphics, client.Location, clip);
        PaintPortableClient(graphics, clip);
    }

    // Paints a control, or its client area, at its place in a Graphics it shares with others. The position and the
    // clip stay in force when OnPaint resets the transform or the clip, as in a device context of its own.
    private readonly ref struct PortableWindowPainting
    {
        private readonly Graphics _graphics;
        private readonly GraphicsState _state;
        private readonly GraphicsContainer _window;

        internal PortableWindowPainting(Graphics graphics, Point origin, Rectangle clip)
        {
            _graphics = graphics;
            _state = graphics.Save();
            graphics.SetClip(new Rectangle(origin.X + clip.X, origin.Y + clip.Y, clip.Width, clip.Height), CombineMode.Intersect);
            _window = graphics.BeginWindow(origin, clip);
        }

        public void Dispose()
        {
            _graphics.EndContainer(_window);
            _graphics.Restore(_state);
        }
    }

    private void PaintPortableClient(Graphics graphics, Rectangle clip)
    {
        using PaintEventArgs paint = new(graphics, clip,
            DrawingEventFlags.SaveState | DrawingEventFlags.GraphicsStateUnclean);
        PaintWithErrorHandling(paint, PaintLayerBackground);
        paint.ResetGraphics();
        PaintPortableClientBorder(paint);
        paint.ResetGraphics();
        PaintWithErrorHandling(paint, PaintLayerForeground);
    }
}
#endif
