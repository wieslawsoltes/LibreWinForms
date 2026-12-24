// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#if LIBREWINFORMS_PORTABLE
using System.Drawing;
using LibreWinForms.Platform;

namespace System.Windows.Forms;

public unsafe partial class Control
{
    private const DragDropEffects PortableValidDragDropEffects =
        DragDropEffects.Copy | DragDropEffects.Move | DragDropEffects.Link | DragDropEffects.Scroll;

    internal DragDropEffects DoPortableDragDrop(
        DataObject dataObject,
        DragDropEffects allowedEffects,
        Bitmap? dragImage,
        Point cursorOffset,
        bool useDefaultDragImage,
        ISupportOleDropSource? dropSource = null)
    {
        PortableDragDropSession session = new(
            dropSource ?? this,
            dataObject,
            allowedEffects,
            dragImage,
            cursorOffset,
            useDefaultDragImage);
        LibreDragDropRequest request = new(
            _window.PortableHandle,
            new PortableDataTransfer(dataObject),
            ToLibreDragDropEffects(allowedEffects & PortableValidDragDropEffects),
            new LibrePoint(cursorOffset.X, cursorOffset.Y),
            useDefaultDragImage)
        {
            // Hosted menu editors retain their actual popup source window,
            // not the Form that lends them keyboard focus. Do not create one.
            SourceWindow = GetPortableTopLevelControl()._window.PortableWindow?.Handle ?? default
        };
        LibreDragDropEffects result = LibrePlatform.Current.DragDrop.DoDragDrop(request, session);
        return ToDragDropEffects(result) & allowedEffects & PortableValidDragDropEffects;
    }

    private static LibreDragDropEffects ToLibreDragDropEffects(DragDropEffects effects)
        => (LibreDragDropEffects)(int)effects;

    private static DragDropEffects ToDragDropEffects(LibreDragDropEffects effects)
        => (DragDropEffects)(int)effects;

    private sealed class PortableDataTransfer(DataObject dataObject) : ILibreDataTransfer
    {
        public IReadOnlyList<string> Formats => dataObject.GetFormats(autoConvert: false);

        public bool Contains(string format, bool autoConvert)
            => dataObject.GetDataPresent(format, autoConvert);

#pragma warning disable WFDEV005 // The platform data-transfer boundary preserves arbitrary IDataObject payloads.
        public object? GetData(string format, bool autoConvert)
            => dataObject.GetData(format, autoConvert);
#pragma warning restore WFDEV005
    }

    private sealed class PortableDragDropSession(
        ISupportOleDropSource source,
        DataObject dataObject,
        DragDropEffects allowedEffects,
        Bitmap? dragImage,
        Point cursorOffset,
        bool useDefaultDragImage) : ILibreDragDropSession
    {
        public LibreHandle HitTest(LibrePoint screenPosition)
        {
            Point screenPoint = new(screenPosition.X, screenPosition.Y);
            Form? active = Form.ActiveForm;
            Control? target = active is null ? null : HitTestForm(active, screenPoint);
            if (target is not null)
            {
                return target.PortableHandle;
            }

            FormCollection openForms = Application.OpenForms;
            for (int index = openForms.Count - 1; index >= 0; index--)
            {
                Form? form = openForms[index];
                if (form is null || ReferenceEquals(form, active))
                {
                    continue;
                }

                target = HitTestForm(form, screenPoint);
                if (target is not null)
                {
                    return target.PortableHandle;
                }
            }

            return default;
        }

        public LibreDragTransition Enter(
            LibreHandle hitTarget,
            int keyState,
            LibrePoint screenPosition,
            LibreDragDropEffects effect)
        {
            Control? target = ResolveAllowedTarget(hitTarget);
            if (target is null)
            {
                return default;
            }

            DragEventArgs args = CreateArgs(keyState, screenPosition, effect);
            if (target is ToolStrip { ExistingDropTargetManager: { } dropTargetManager })
            {
                dropTargetManager.OnDragEnter(args);
            }
            else
            {
                target.OnDragEnter(args);
            }

            return new LibreDragTransition(
                target._window.PortableHandle,
                ToLibreDragDropEffects(Normalize(args.Effect)));
        }

        public LibreDragDropEffects Over(
            LibreHandle targetHandle,
            int keyState,
            LibrePoint screenPosition,
            LibreDragDropEffects effect)
        {
            Control? target = ResolveActiveTarget(targetHandle);
            if (target is null)
            {
                return LibreDragDropEffects.None;
            }

            DragEventArgs args = CreateArgs(keyState, screenPosition, effect);
            if (target is ToolStrip { ExistingDropTargetManager: { } dropTargetManager })
            {
                dropTargetManager.OnDragOver(args);
            }
            else
            {
                target.OnDragOver(args);
            }

            return ToLibreDragDropEffects(Normalize(args.Effect));
        }

        public void Leave(LibreHandle target)
        {
            Control? resolved = ResolveTarget(target);
            if (resolved is ToolStrip { ExistingDropTargetManager: { } dropTargetManager })
            {
                dropTargetManager.OnDragLeave(EventArgs.Empty);
            }
            else
            {
                resolved?.OnDragLeave(EventArgs.Empty);
            }
        }

        public LibreDragDropEffects Drop(
            LibreHandle targetHandle,
            int keyState,
            LibrePoint screenPosition,
            LibreDragDropEffects effect)
        {
            Control? target = ResolveActiveTarget(targetHandle);
            if (target is null)
            {
                return LibreDragDropEffects.None;
            }

            DragEventArgs args = CreateArgs(keyState, screenPosition, effect);
            if (target is ToolStrip { ExistingDropTargetManager: { } dropTargetManager })
            {
                dropTargetManager.OnDragDrop(args);
            }
            else
            {
                target.OnDragDrop(args);
            }

            return ToLibreDragDropEffects(Normalize(args.Effect));
        }

        public LibreDragAction QueryContinue(int keyState, bool escapePressed)
        {
            QueryContinueDragEventArgs args = new(keyState, escapePressed, DragAction.Continue);
            source.OnQueryContinueDrag(args);
            return (LibreDragAction)(int)args.Action;
        }

        public bool GiveFeedback(LibreDragDropEffects effect)
        {
            GiveFeedbackEventArgs args = new(
                ToDragDropEffects(effect),
                useDefaultCursors: true,
                dragImage,
                cursorOffset,
                useDefaultDragImage);
            source.OnGiveFeedback(args);
            return args.UseDefaultCursors;
        }

        private DragEventArgs CreateArgs(
            int keyState,
            LibrePoint screenPosition,
            LibreDragDropEffects effect)
            => new(
                dataObject,
                keyState,
                screenPosition.X,
                screenPosition.Y,
                allowedEffects,
                Normalize(ToDragDropEffects(effect)));

        private DragDropEffects Normalize(DragDropEffects effect)
            => effect & allowedEffects & PortableValidDragDropEffects;

        private static bool AcceptsPortableDrops(Control target)
            => target.AllowDrop || target is ToolStrip { ExistingDropTargetManager: not null };

        private static Control? ResolveAllowedTarget(LibreHandle handle)
        {
            Control? target = ResolveTarget(handle);
            while (target is not null && !AcceptsPortableDrops(target))
            {
                target = target.ParentInternal;
            }

            return target;
        }

        private static Control? ResolveActiveTarget(LibreHandle handle)
        {
            Control? target = ResolveTarget(handle);
            return target is not null && AcceptsPortableDrops(target) ? target : null;
        }

        private static Control? HitTestForm(Form form, Point screenPoint)
        {
            if (!form.Visible || !form.Enabled || !form.Bounds.Contains(screenPoint))
            {
                return null;
            }

            Control current = form;
            while (true)
            {
                Point clientPoint = current.PointToClient(screenPoint);
                if (!current.ClientRectangle.Contains(clientPoint))
                {
                    break;
                }

                Control? child = current.GetChildAtPoint(
                    clientPoint,
                    GetChildAtPointSkip.Invisible | GetChildAtPointSkip.Disabled);
                if (child is null)
                {
                    break;
                }

                current = child;
            }

            while (!AcceptsPortableDrops(current))
            {
                if (current.ParentInternal is not { } parent)
                {
                    return null;
                }

                current = parent;
            }

            return current;
        }

        private static Control? ResolveTarget(LibreHandle handle)
            => handle.Kind is LibreHandleKind.LogicalControl or LibreHandleKind.Window
                ? FromHandle(handle.Value)
                : null;
    }
}
#endif
