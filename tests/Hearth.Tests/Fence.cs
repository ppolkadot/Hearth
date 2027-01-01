using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace Hearth;

/// <summary>
/// Keeps the windows of a test run off every display. Someone may be working on this PC.
/// Windows itself brings a window from far outside to the nearest display when it returns from the taskbar, so a place far outside is not enough.
/// </summary>
static class Fence
{
    /// <summary>What Windows wanted to put on a display, and the fence did not allow.</summary>
    public static readonly List<string> Stopped=[];
    /// <summary>What was visible on a display in spite of it.</summary>
    public static readonly List<string> Seen=[];
    /// <summary>Every window with a size that was visible anywhere, also outside of every display.</summary>
    public static readonly List<string> Shown=[];
    // The garbage collector must not take the callback away from Windows.
    static readonly EventHook watch=Look;

    /// <summary>
    /// Tools that change how windows look, such as the animation mods of Windhawk, work inside of every program. They draw their own pictures of a window that
    /// is minimized or returns, on the nearest display. They usually leave the helper processes of browsers alone, and those have this argument.
    /// That is no guarantee, so do not run the tests that open windows where such a picture would disturb someone.
    /// </summary>
    public const string Helper="--type=utility";
    /// <summary>For a window that a test shows by itself. Call it before that.</summary>
    public static void Around(Window window){
        void Add(object? sender,EventArgs e)=>HwndSource.FromHwnd(new WindowInteropHelper(window).Handle)!.AddHook(Move);
        if(PresentationSource.FromVisual(window)==null)window.SourceInitialized+=Add;
    }
    static nint Move(nint window,int message,nint what,nint place,ref bool handled){
        if(message!=0x46)return 0; // WM_WINDOWPOSCHANGING
        var p=Marshal.PtrToStructure<Place>(place);
        // Windows keeps minimized windows at -32000. That is no display.
        if((p.Flags&2)!=0||p.X<=-32000)return 0; // SWP_NOMOVE
        GetWindowRect(window,out var r);
        bool sized=(p.Flags&1)==0; // SWP_NOSIZE
        var to=new Rect4{Left=p.X,Top=p.Y,Right=p.X+(sized?p.Width:r.Right-r.Left),Bottom=p.Y+(sized?p.Height:r.Bottom-r.Top)};
        if(MonitorFromRect(ref to,0)==0)return 0;
        Stopped.Add($"{to.Left},{to.Top} to {to.Right},{to.Bottom}");
        p.X=p.Y=-20000;
        Marshal.StructureToPtr(p,place,false);
        return 0;
    }
    /// <summary>Watches every window of a process from now on, also the overlay.</summary>
    public static void Watch(int process)=>SetWinEventHook(0x8002,0x800B,0,watch,process,0,0); // EVENT_OBJECT_SHOW to EVENT_OBJECT_LOCATIONCHANGE
    static void Look(nint hook,uint kind,nint window,int item,int child,uint thread,uint time){
        if(item!=0||window==0||GetAncestor(window,2)!=window||!IsWindowVisible(window))return;
        GetWindowRect(window,out var r);
        // The message window of WPF and others like it have no size.
        if(r.Right<=r.Left||r.Bottom<=r.Top)return;
        var name=new System.Text.StringBuilder(200);
        GetWindowText(window,name,200);
        var kindOf=new System.Text.StringBuilder(200);
        GetClassName(window,kindOf,200);
        string text=$"\"{name}\" of class {kindOf}";
        if(!Shown.Contains(text))Shown.Add(text);
        if(IsIconic(window)||MonitorFromWindow(window,0)==0)return;
        text+=$" at {r.Left},{r.Top} to {r.Right},{r.Bottom}";
        if(!Seen.Contains(text))Seen.Add(text);
    }

    delegate void EventHook(nint hook,uint kind,nint window,int item,int child,uint thread,uint time);
    struct Rect4{public int Left,Top,Right,Bottom;}
    struct Place{public nint Window,After;public int X,Y,Width,Height;public uint Flags;}
    [DllImport("user32")]static extern nint SetWinEventHook(uint from,uint to,nint module,EventHook hook,int process,uint thread,uint flags);
    [DllImport("user32")]static extern nint GetAncestor(nint window,uint kind);
    [DllImport("user32")]static extern bool IsWindowVisible(nint window);
    [DllImport("user32")]static extern bool IsIconic(nint window);
    [DllImport("user32")]static extern bool GetWindowRect(nint window,out Rect4 r);
    [DllImport("user32")]static extern nint MonitorFromWindow(nint window,uint otherwise);
    [DllImport("user32")]static extern nint MonitorFromRect(ref Rect4 r,uint otherwise);
    [DllImport("user32",CharSet=CharSet.Unicode)]static extern int GetClassName(nint window,System.Text.StringBuilder text,int size);
    [DllImport("user32",CharSet=CharSet.Unicode)]static extern int GetWindowText(nint window,System.Text.StringBuilder text,int size);
}
