using System;
using System.Numerics;

namespace Echokraut.Windows.Native;

/// <summary>
/// The confirm popups of the main window. Each question keeps its own field, so opening one never drops another
/// that is still open; the window's title is the first paragraph unless one is given.
/// </summary>
public sealed unsafe partial class NativeConfigWindow
{
    private static void OpenConfirm(ref NativeConfirmWindow? field, string internalName, Vector2 size,
        string[] paragraphs, string confirm, string cancel, Action onConfirm, Action onCancel, string? title = null) =>
        ConfirmPopup.Replace(ref field, () => new NativeConfirmWindow(paragraphs, confirm, cancel, onConfirm, onCancel)
        {
            InternalName = internalName,
            Title = title ?? paragraphs[0],
            Size = size,
        });

    private static void CloseConfirm(ref NativeConfirmWindow? field) => ConfirmPopup.Close(ref field);
}
