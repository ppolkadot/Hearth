using System.Runtime.InteropServices;

namespace Hearth;

/// <summary>The RECT of Windows.</summary>
[StructLayout(LayoutKind.Sequential)]struct RectI{public int left,top,right,bottom;}

/// <summary>What Windows says about the display that a window is on. This only reads.</summary>
static class Display
{
    /// <summary>
    /// The refresh rate of the display mode, as Windows rounds it. It belongs to the mode, not to what the display shows: a variable rate can differ.
    /// Null where Windows has no such number, in a remote session, and for a window that is on two displays or on none.
    /// </summary>
    public static int? Hz(nint window){
        if(GetSystemMetrics(0x1000)!=0||!On(window,out var monitor))return null; // SM_REMOTESESSION
        var mode=new Mode{Size=(short)Marshal.SizeOf<Mode>()};
        return EnumDisplaySettings(monitor.Name,-1,ref mode)?Known(mode.Fields,mode.Hz):null; // ENUM_CURRENT_SETTINGS
    }
    /// <summary>0 and 1 stand for whatever the hardware does by default.</summary>
    internal static int? Known(int fields,int hz)=>(fields&0x400000)!=0&&hz>1?hz:null; // DM_DISPLAYFREQUENCY
    /// <summary>A maximized window can reach a few pixels into the next display. That does not count as being on two.</summary>
    internal static bool Mostly(RectI window,RectI display){
        long width=window.right-window.left,height=window.bottom-window.top;
        long across=Math.Min(window.right,display.right)-Math.Max(window.left,display.left),down=Math.Min(window.bottom,display.bottom)-Math.Max(window.top,display.top);
        return width>0&&height>0&&across>0&&down>0&&across*down*10>=width*height*9;
    }
    /// <summary>The display of the window without its taskbar, in the pixels that this process sees. Null for a window that is on no display.</summary>
    public static RectI? WorkArea(nint window){
        var monitor=new Monitor{Size=Marshal.SizeOf<Monitor>()};
        nint found=MonitorFromWindow(window,0);
        return found!=0&&GetMonitorInfo(found,ref monitor)?monitor.Work:null;
    }
    /// <summary>
    /// Size and start of a window that has to stay between two edges, for one direction. Windows counts the edges in pixels, WPF has its own units: scale pixels each.
    /// </summary>
    internal static (double size,double start) Fit(double wanted,double start,int first,int last,double scale){
        double from=first/scale,to=last/scale,size=Math.Min(wanted,to-from);
        // The division can leave to-size a little below from, so this is no Math.Clamp, which would throw.
        return (size,Math.Max(from,Math.Min(start,to-size)));
    }
    static bool On(nint window,out Monitor monitor){
        monitor=new(){Size=Marshal.SizeOf<Monitor>()};
        nint found=MonitorFromWindow(window,0);
        return found!=0&&GetMonitorInfo(found,ref monitor)&&GetWindowRect(window,out var r)&&Mostly(r,monitor.Area);
    }

    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    struct Monitor{public int Size;public RectI Area,Work;public int Flags;[MarshalAs(UnmanagedType.ByValTStr,SizeConst=32)]public string Name;}
    // DEVMODEW, without names for what nobody reads here.
    [StructLayout(LayoutKind.Explicit,Size=220)]
    struct Mode{[FieldOffset(68)]public short Size;[FieldOffset(72)]public int Fields;[FieldOffset(184)]public int Hz;}
    [DllImport("user32")]static extern nint MonitorFromWindow(nint window,uint otherwise);
    [DllImport("user32",EntryPoint="GetMonitorInfoW",CharSet=CharSet.Unicode)]static extern bool GetMonitorInfo(nint monitor,ref Monitor info);
    [DllImport("user32",EntryPoint="EnumDisplaySettingsW",CharSet=CharSet.Unicode)]static extern bool EnumDisplaySettings(string device,int mode,ref Mode result);
    [DllImport("user32")]static extern bool GetWindowRect(nint window,out RectI r);
    [DllImport("user32")]static extern int GetSystemMetrics(int index);
}
