// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Drawing;
using System.Windows.Forms;
using FluentAssertions;
using LibreWinForms.Platform;
using Xunit;

namespace LibreWinForms.CanonicalLifecycle.Tests;

public partial class CanonicalLifecycleTests
{
    [Fact]
    public void PortableToolStripAllowDropAndReorderRegisterWithoutOle32()
    {
        HeadlessPlatform platform = UseHeadlessPlatform(autoCloseWindows: false);
        using Form form = new() { ClientSize = new Size(360, 180), ShowIcon = false };
        using ToolStrip strip = new() { Dock = DockStyle.Top };
        using ToolStripButton button = new("Action");
        strip.Items.Add(button);
        form.Controls.Add(strip);

        // Pre-handle and post-handle AllowDrop / ToolStripItem.AllowDrop / AllowItemReorder
        // must route through LibrePlatform.Current.DragDrop instead of OLE32 RegisterDragDrop.
        strip.AllowDrop = true;
        form.Show();
        LibreHandle stripHandle = new(strip.Handle, LibreHandleKind.LogicalControl);
        platform.DragDropTargets.Should().Contain(stripHandle);

        strip.AllowDrop = false;
        platform.DragDropTargets.Should().NotContain(stripHandle);

        button.AllowDrop = true;
        platform.DragDropTargets.Should().Contain(stripHandle);

        button.AllowDrop = false;
        strip.Items.Remove(button);
        platform.DragDropTargets.Should().NotContain(stripHandle);

        strip.AllowItemReorder = true;
        platform.DragDropTargets.Should().Contain(stripHandle);

        strip.AllowItemReorder = false;
        platform.DragDropTargets.Should().NotContain(stripHandle);
    }

    [Fact]
    public void PortableToolStripItemDoDragDropRoutesToItemDropTargetWithoutOle32()
    {
        HeadlessPlatform platform = UseHeadlessPlatform(autoCloseWindows: false);
        using Form form = new() { ClientSize = new Size(360, 180), ShowIcon = false };
        using ToolStrip strip = new() { Dock = DockStyle.Top };
        using ToolStripButton sourceButton = new("Source");
        using ToolStripButton targetButton = new("Target") { AllowDrop = true };
        strip.Items.Add(sourceButton);
        strip.Items.Add(targetButton);
        form.Controls.Add(strip);
        form.Show();
        LibreHandle stripHandle = new(strip.Handle, LibreHandleKind.LogicalControl);

        string? droppedPayload = null;
        targetButton.DragEnter += (_, e) =>
        {
            if (e.Data?.GetDataPresent(typeof(string)) == true)
            {
                e.Effect = DragDropEffects.Copy;
            }
        };
        targetButton.DragDrop += (_, e) => droppedPayload = e.Data?.GetData(typeof(string)) as string;

        Point targetCenterScreen = strip.PointToScreen(new Point(
            targetButton.Bounds.Left + (targetButton.Bounds.Width / 2),
            targetButton.Bounds.Top + (targetButton.Bounds.Height / 2)));

        platform.DragDropHandler = (_, session) =>
        {
            LibreHandle hit = session.HitTest(new LibrePoint(targetCenterScreen.X, targetCenterScreen.Y));
            hit.Should().Be(stripHandle);
            LibreDragTransition entered = session.Enter(
                hit,
                keyState: 1,
                new LibrePoint(targetCenterScreen.X, targetCenterScreen.Y),
                LibreDragDropEffects.Copy);
            entered.Target.Should().Be(stripHandle);
            entered.Effect.Should().Be(LibreDragDropEffects.Copy);
            return session.Drop(
                entered.Target,
                keyState: 0,
                new LibrePoint(targetCenterScreen.X, targetCenterScreen.Y),
                entered.Effect);
        };

        DragDropEffects effect = sourceButton.DoDragDrop("toolstrip-item-payload", DragDropEffects.Copy);

        effect.Should().Be(DragDropEffects.Copy);
        droppedPayload.Should().Be("toolstrip-item-payload");
    }
}
