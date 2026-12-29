using System.Runtime.InteropServices;

namespace ScreenFamiliars;

// The documented Windows 10+ interface moves only windows owned by this app.
// A deleted desktop or a shell without this service leaves the pet here.
static class VirtualDesktops
{
    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    [Guid("A5CD92FF-29BE-454C-8D04-D82879FB3F1B")]
    interface IManager
    {
        [PreserveSig] int IsWindowOnCurrentVirtualDesktop(IntPtr window, out int current);
        [PreserveSig] int GetWindowDesktopId(IntPtr window, out Guid id);
        [PreserveSig] int MoveWindowToDesktop(IntPtr window, in Guid id);
    }

    static IManager? Create()
    {
        try
        {
            var type = Type.GetTypeFromCLSID(new Guid("AA509086-5CA9-4C25-8F95-589D3C07B48A"));
            return type == null ? null : Activator.CreateInstance(type) as IManager;
        }
        catch (COMException) { return null; }
    }
    static readonly IManager? manager = Create();
    public static Guid Read(IntPtr handle)
    {
        try
        {
            if (manager != null && manager.GetWindowDesktopId(handle, out var id) == 0) return id;
        }
        catch (COMException) { }
        return Guid.Empty;
    }
    public static void Move(IntPtr handle, Guid id)
    {
        if (id == Guid.Empty || Read(handle) == id) return;
        try { manager?.MoveWindowToDesktop(handle, in id); }
        catch (COMException) { }
    }
}
