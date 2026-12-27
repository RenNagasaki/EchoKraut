using Echokraut.Windows.Native;
using Xunit;

namespace Echokraut.Tests;

public class ConfirmPopupTests
{
    private sealed class FakePopup(string name) : IConfirmPopup
    {
        public string Name { get; } = name;
        public bool IsOpen { get; private set; }
        public bool IsDisposed { get; private set; }
        public bool WasOpenWhenDisposed { get; private set; }

        public void Open() => IsOpen = true;
        public void Close() => IsOpen = false;

        public void Dispose()
        {
            WasOpenWhenDisposed = IsOpen;
            IsDisposed = true;
        }
    }

    [Fact]
    public void Replace_EmptyField_OpensTheNewPopup()
    {
        FakePopup? field = null;

        ConfirmPopup.Replace(ref field, () => new FakePopup("first"));

        Assert.Equal("first", field!.Name);
        Assert.True(field.IsOpen);
        Assert.False(field.IsDisposed);
    }

    [Fact]
    public void Replace_OpenPopup_ClosesItBeforeDisposeAndOpensTheNewOne()
    {
        FakePopup? field = null;
        ConfirmPopup.Replace(ref field, () => new FakePopup("first"));
        var first = field!;

        ConfirmPopup.Replace(ref field, () => new FakePopup("second"));

        Assert.False(first.IsOpen);
        Assert.True(first.IsDisposed);
        Assert.False(first.WasOpenWhenDisposed);
        Assert.Equal("second", field!.Name);
        Assert.True(field.IsOpen);
    }

    [Fact]
    public void Close_OpenPopup_ClosesBeforeDisposeAndClearsTheField()
    {
        FakePopup? field = null;
        ConfirmPopup.Replace(ref field, () => new FakePopup("only"));
        var popup = field!;

        ConfirmPopup.Close(ref field);

        Assert.Null(field);
        Assert.False(popup.IsOpen);
        Assert.True(popup.IsDisposed);
        Assert.False(popup.WasOpenWhenDisposed);
    }

    [Fact]
    public void Close_EmptyField_StaysEmpty()
    {
        FakePopup? field = null;

        ConfirmPopup.Close(ref field);

        Assert.Null(field);
    }

    [Fact]
    public void Replace_OneField_LeavesThePopupOfAnotherFieldOpen()
    {
        FakePopup? engineSwitch = null;
        FakePopup? characterDelete = null;
        ConfirmPopup.Replace(ref engineSwitch, () => new FakePopup("engine"));

        ConfirmPopup.Replace(ref characterDelete, () => new FakePopup("character"));
        ConfirmPopup.Replace(ref characterDelete, () => new FakePopup("character again"));

        Assert.True(engineSwitch!.IsOpen);
        Assert.False(engineSwitch.IsDisposed);
        Assert.Equal("character again", characterDelete!.Name);
    }
}
