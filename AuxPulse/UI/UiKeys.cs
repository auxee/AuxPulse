using Dalamud.Game.ClientState.Keys;

namespace AuxPulse.UI;

public static class UiKeys
{
    public static readonly VirtualKey[] PanicKeys =
    {
        VirtualKey.END,
        VirtualKey.HOME,
        VirtualKey.PAUSE,
        VirtualKey.INSERT,
        VirtualKey.DELETE,
        VirtualKey.PRIOR,
        VirtualKey.NEXT,
        VirtualKey.SCROLL,
        VirtualKey.F1,
        VirtualKey.F2,
        VirtualKey.F3,
        VirtualKey.F4,
        VirtualKey.F5,
        VirtualKey.F6,
        VirtualKey.F7,
        VirtualKey.F8,
        VirtualKey.F9,
        VirtualKey.F10,
        VirtualKey.F11,
        VirtualKey.F12,
    };

    public static string Name(int key) => (VirtualKey)key switch
    {
        VirtualKey.END => "End",
        VirtualKey.HOME => "Home",
        VirtualKey.PAUSE => "Pause",
        VirtualKey.INSERT => "Insert",
        VirtualKey.DELETE => "Delete",
        VirtualKey.PRIOR => "Page Up",
        VirtualKey.NEXT => "Page Down",
        VirtualKey.SCROLL => "Scroll Lock",
        var other => other.ToString(),
    };
}
