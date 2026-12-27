// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.ComponentModel;
using System.Drawing;
using System.Reflection;
using System.Windows.Forms;
using Xunit;

namespace LibreWinForms.CanonicalLifecycle.Tests;

public partial class CanonicalLifecycleTests
{
    /// <summary>
    ///  These properties can be set on a shown control without a call into Windows. Each value of an enumeration,
    ///  both values of a flag and a few numbers, colors and image lists are tried.
    /// </summary>
    [Theory]
    [InlineData(typeof(Form), nameof(Form.FormScreenCaptureMode))]
    [InlineData(typeof(ListBox), nameof(ListBox.ColumnWidth))]
    [InlineData(typeof(TreeView), nameof(TreeView.BackColor))]
    [InlineData(typeof(TreeView), nameof(TreeView.ForeColor))]
    [InlineData(typeof(TreeView), nameof(TreeView.LineColor))]
    [InlineData(typeof(TreeView), nameof(TreeView.ItemHeight))]
    [InlineData(typeof(TreeView), nameof(TreeView.ImageList))]
    [InlineData(typeof(TreeView), nameof(TreeView.StateImageList))]
    public void PropertyOfAShownControlNeedsNoNativeCall(Type type, string name)
    {
        UseHeadlessPlatform(autoCloseWindows: false);
        List<string> failures = [];

        SweepProperties(type, name, failures);

        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
    }

    private static void SweepProperties(Type type, string name, List<string> failures)
    {
        foreach (PropertyDescriptor property in TypeDescriptor.GetProperties(type))
        {
            if (property.Name != name)
            {
                continue;
            }

            Form? form = null;
            try
            {
                Control control = (Control)Activator.CreateInstance(type)!;
                form = control as Form;
                if (form is null)
                {
                    form = new Form();
                    if (control is TabPage page)
                    {
                        TabControl tabs = new();
                        tabs.TabPages.Add(page);
                        form.Controls.Add(tabs);
                    }
                    else if (control is not ToolStripDropDown)
                    {
                        Fill(control);
                        form.Controls.Add(control);
                    }
                }

                form.ShowIcon = false;
                form.Show();
                (control as ToolStripDropDown)?.Show(form, Point.Empty);
                foreach (object? value in GetSweepValues(property, control))
                {
                    try
                    {
                        property.SetValue(control, value);
                    }
                    catch (Exception exception) when (!IsNativeCall(exception))
                    {
                        // A value that the property does not take.
                    }
                }
            }
            catch (Exception exception)
            {
                Exception inner = exception;
                while (inner is TargetInvocationException { InnerException: { } next })
                {
                    inner = next;
                }

                string at = inner.StackTrace?.Split('\n').Select(line => line.Trim()).FirstOrDefault(line => line.Contains(" System.Windows.Forms.", StringComparison.Ordinal)
                    && !line.Contains("NativeMethods", StringComparison.Ordinal)) ?? "";
                int end = at.IndexOf('(', StringComparison.Ordinal);
                failures.Add($"{type.Name}.{property.Name}: {inner.GetType().Name} {inner.Message.Split('\n')[0].Split(" or one of")[0]} {(end < 0 ? at : at[..end])}");
            }
            finally
            {
                form?.Dispose();
            }
        }
    }

    private static void Fill(Control control)
    {
        switch (control)
        {
            case ListBox list:
                list.Items.AddRange(["One", "Two"]);
                list.SelectedIndex = 0;
                break;
            case ComboBox combo:
                combo.Items.AddRange(["One", "Two"]);
                combo.SelectedIndex = 0;
                break;
            case ListView list:
                list.Items.Add(new ListViewItem(["One", "Two"]) { Selected = true });
                break;
            case TreeView tree:
                tree.Nodes.Add("One").Nodes.Add("Child");
                tree.ExpandAll();
                break;
            case TabControl tabs:
                tabs.TabPages.Add("One");
                tabs.TabPages.Add("Two");
                break;
            case DataGridView grid:
                grid.Columns.Add("a", "A");
                grid.Rows.Add("One");
                break;
            case ToolStrip strip:
                strip.Items.AddRange([new ToolStripMenuItem("One"), new ToolStripButton("Two"), new ToolStripLabel("Three")]);
                break;
            case PropertyGrid grid:
                grid.SelectedObject = new Point(1, 2);
                break;
        }
    }

    private static bool IsNativeCall(Exception exception) => exception switch
    {
        TargetInvocationException { InnerException: { } inner } => IsNativeCall(inner),
        EntryPointNotFoundException or DllNotFoundException or PlatformNotSupportedException => true,
        _ => false,
    };

    private static IEnumerable<object?> GetSweepValues(PropertyDescriptor property, Control control)
    {
        object? old = property.GetValue(control);
        Type type = property.PropertyType;
        if (type == typeof(bool))
        {
            yield return old is false;
        }
        else if (type.IsEnum)
        {
            foreach (object value in Enum.GetValues(type))
            {
                yield return value;
            }
        }
        else if (type == typeof(int))
        {
            yield return (int)old! + 1;
            yield return (int)old! + 20;
        }
        else if (type == typeof(Color))
        {
            yield return Color.Olive;
        }
        else if (type == typeof(string))
        {
            yield return "text";
        }
        else if (type == typeof(Font))
        {
            yield return new Font(control.Font.FontFamily, 14);
        }
        else if (type == typeof(Size))
        {
            yield return new Size(90, 40);
        }
        else if (type == typeof(Point))
        {
            yield return new Point(7, 9);
        }
        else if (type == typeof(Padding))
        {
            yield return new Padding(3);
        }
        else if (type == typeof(Cursor))
        {
            yield return Cursors.Hand;
        }
        else if (type == typeof(DateTime))
        {
            yield return new DateTime(2020, 5, 4);
        }
        else if (type == typeof(decimal))
        {
            yield return (decimal)old! + 1;
        }
        else if (type.IsAssignableFrom(typeof(Bitmap)))
        {
            yield return new Bitmap(16, 16);
        }
        else if (type == typeof(ImageList))
        {
            ImageList list = new();
            list.Images.Add(new Bitmap(16, 16));
            yield return list;
        }
        else if (type == typeof(ContextMenuStrip))
        {
            yield return new ContextMenuStrip();
        }

        yield return old;
    }
}
