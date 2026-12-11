using Avalonia.Input;

namespace ShoresVid.App.Tests;

public class KioskExitTests
{
    [Fact]
    public void Control_shift_q_is_the_documented_exit_gesture()
    {
        Assert.True(KioskExit.IsExitGesture(KeyModifiers.Control | KeyModifiers.Shift, Key.Q));
    }

    [Fact]
    public void Control_q_alone_does_not_exit()
    {
        Assert.False(KioskExit.IsExitGesture(KeyModifiers.Control, Key.Q));
    }

    [Fact]
    public void Shift_q_alone_does_not_exit()
    {
        Assert.False(KioskExit.IsExitGesture(KeyModifiers.Shift, Key.Q));
    }

    [Fact]
    public void Control_shift_w_does_not_exit()
    {
        Assert.False(KioskExit.IsExitGesture(KeyModifiers.Control | KeyModifiers.Shift, Key.W));
    }

    [Fact]
    public void Control_shift_q_with_alt_also_exits()
    {
        Assert.True(KioskExit.IsExitGesture(
            KeyModifiers.Control | KeyModifiers.Shift | KeyModifiers.Alt,
            Key.Q));
    }
}
