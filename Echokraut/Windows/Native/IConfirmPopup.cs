using System;

namespace Echokraut.Windows.Native;

/// <summary>A question popup a window owns in its own field (<see cref="NativeConfirmWindow"/>).</summary>
internal interface IConfirmPopup : IDisposable
{
    void Open();
    void Close();
}
