using System;

namespace Echokraut.Windows.Native;

/// <summary>
/// Opens and closes a popup held in its owner's field. A replaced or closed popup is closed before it is disposed:
/// <c>Close</c> only queues the ATK detach (<c>window-teardown.md</c>).
/// </summary>
internal static class ConfirmPopup
{
    internal static void Replace<T>(ref T? field, Func<T> create) where T : class, IConfirmPopup
    {
        Close(ref field);
        field = create();
        field.Open();
    }

    internal static void Close<T>(ref T? field) where T : class, IConfirmPopup
    {
        field?.Close();
        field?.Dispose();
        field = null;
    }
}
