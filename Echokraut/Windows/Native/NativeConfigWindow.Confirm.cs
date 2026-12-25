using System;
using System.Numerics;

namespace Echokraut.Windows.Native;

/// <summary>
/// The confirm popups of the main window. Each question keeps its own field, so opening one never drops another
/// that is still open; the window's title is the first paragraph.
/// </summary>
public sealed unsafe partial class NativeConfigWindow
{
    private static void OpenConfirm(ref NativeConfirmWindow? field, string internalName, Vector2 size,
        string[] paragraphs, string confirm, string cancel, Action onConfirm, Action onCancel)
    {
        CloseConfirm(ref field);
        field = new NativeConfirmWindow(paragraphs, confirm, cancel, onConfirm, onCancel)
        {
            InternalName = internalName,
            Title = paragraphs[0],
            Size = size,
        };
        field.Open();
    }

    /// <summary>Close before Dispose: <c>Close</c> only queues the ATK detach (<c>window-teardown.md</c>).</summary>
    private static void CloseConfirm(ref NativeConfirmWindow? field)
    {
        field?.Close();
        field?.Dispose();
        field = null;
    }
}
