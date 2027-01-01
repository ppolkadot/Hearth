using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Threading;

namespace Hearth;

/// <summary>
/// Console test runner for everything that needs WPF. Checks that do without it are in Hearth.Checks. This one does nothing unless told what to run, see Usage.
/// It uses a private pipe, private events and a temporary data folder, and its only target is an off-screen window of its own child process.
/// </summary>
static class Tests
{
    const string Usage="""
        Say what to run. Hearth.Checks has the checks that need no window.
          drawing                              pictures, the pipe and the layout of the controller. Uses WPF, but shows no window.
          windows --stop <file> [part ...]     the overlay and the controller, as real windows outside of every display. The native surface is a fake.
          library <library> --stop <file>      an overlay with a real HearthSurface.dll, for example one of an earlier version. Needs a graphics device, or the library of "build-native.cmd warp".
          pixels [folder] [library]            compares the real HearthSurface.dll with the C# versions. Needs a graphics device, shows no window.
        A run that opens windows ends as soon as the stop file exists. It does not start when the file is already there.
        """;
    static int passed,failed;
    public static void Check(bool ok,string name,object? detail=null){
        Console.WriteLine($"{(ok?"pass":"FAIL")}  {name}{(ok||detail==null?"":"  ("+detail+")")}");
        if(ok)passed++;else failed++;
    }

    [STAThread]
    static int Main(string[] args){
        bool outer=!args.Contains(Fence.Helper);
        var all=args;
        args=[..args.Where(arg=>arg!=Fence.Helper)];
        string? stop=null;
        int at=Array.IndexOf(args,"--stop");
        if(at>=0&&at+1<args.Length){
            stop=Path.GetFullPath(args[at+1]);
            args=[..args[..at],..args[(at+2)..]];
        }
        bool shows=args is ["windows",..] or ["library",_] or ["target"];
        if(shows&&stop==null||!shows&&args is not (["drawing"] or ["pixels"] or ["pixels",_] or ["pixels",_,_])){
            Console.WriteLine(Usage);
            return Guard.Refused;
        }
        return outer?Guard.Run(all,stop):Inside(args,stop);
    }
    static int Inside(string[] args,string? stop){
        if(stop!=null)Guard.Obey(stop);
        // The tests check places, order and numbers, so they leave the graphics card alone.
        System.Windows.Media.RenderOptions.ProcessRenderMode=System.Windows.Interop.RenderMode.SoftwareOnly;
        if(args is ["target"]){Target.Run();return 0;}
        if(args is ["windows",..]&&args[1..].Except(WindowTests.Parts.Select(part=>part.Method.Name)).FirstOrDefault() is { } unknown){
            Console.WriteLine($"There is no part {unknown}. There are: {string.Join(" ",WindowTests.Parts.Select(part=>part.Method.Name))}");
            return Guard.Refused;
        }
        var root=Path.Combine(Path.GetTempPath(),"hearth-tests-"+Guid.NewGuid().ToString("N")[..8]);
        // Host reads this once, before anything else touches a pipe or a folder.
        Environment.SetEnvironmentVariable("HEARTH_TEST_ROOT",root);
        Directory.CreateDirectory(root);
        var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
        app.Dispatcher.InvokeAsync(async()=>{
            try{
                Check(Host.Isolated&&Host.Data==root,"test run is isolated");
                if(args is ["pixels",..]){
                    PixelTests.Run(args.ElementAtOrDefault(1),args.ElementAtOrDefault(2));
                    app.Shutdown();
                    return;
                }
                Fence.Watch(Environment.ProcessId);
                if(args is ["drawing"]){
                    UnitTests.Run(root);
                    await ServerTests.Run();
                    WindowTests.Layout(root);
                    await Task.Delay(50);
                    Check(Fence.Shown.Count==0,"this run showed no window at all",string.Join(", ",Fence.Shown));
                    app.Shutdown();
                    return;
                }
                using var target=new Target(stop!);
                if(args is ["library",var file]){
                    await WindowTests.Library(root,target,file);
                }else await WindowTests.Run(root,target,args[1..]);
                await Task.Delay(50);
                Check(Fence.Seen.Count==0,"no window of the tests came to a display",string.Join(", ",Fence.Seen));
                if(Fence.Stopped.Count>0)Console.WriteLine($"      kept off the displays: {string.Join(", ",Fence.Stopped.Distinct())}");
            }catch(Exception e){Check(false,"unexpected exception",e);}
            app.Shutdown();
        });
        app.Run();
        try{Directory.Delete(root,true);}catch(IOException){}
        Console.WriteLine($"{passed} passed, {failed} failed.");
        return Guard.Finished(failed);
    }
}

/// <summary>Stands in for Codex: a window in another process, placed far outside every display.</summary>
sealed class Target:IDisposable
{
    readonly Process child;
    volatile bool finished;
    static void Gone()=>Guard.Halt("The target process ended too early.");
    public Target(string stop){
        var start=Guard.Starts("target","--stop",stop);
        start.RedirectStandardInput=start.RedirectStandardOutput=start.CreateNoWindow=true;
        child=Process.Start(start)!;
        child.Exited+=(_,_)=>{if(!finished)Gone();};
        child.EnableRaisingEvents=true;
        Console.WriteLine($"      {DateTime.Now:HH:mm:ss.fff} process {child.Id} is the target");
        Fence.Watch(child.Id);
        child.StandardOutput.ReadLine();
        Select(true);
    }
    public void Select(bool on)=>Environment.SetEnvironmentVariable("HEARTH_TEST_TARGET",on?child.Id.ToString():"0");
    public void Do(string command){var reply=Ask(command);if(reply!="done")throw new InvalidOperationException(command+": "+reply);}
    string Ask(string command){
        try{
            child.StandardInput.WriteLine(command);
            if(child.StandardOutput.ReadLine() is { } reply)return reply;
        }catch(IOException){}
        Gone();
        return "";
    }
    /// <summary>Opens one of the other windows that Codex has, see Side, or returns the handle of the main one.</summary>
    public nint Open(string kind)=>nint.Parse(Ask("open "+kind));
    public void Dispose(){finished=true;child.StandardInput.Close();if(!child.WaitForExit(3000))child.Kill();child.Dispose();}

    [System.Runtime.InteropServices.DllImport("user32")]static extern nint SetWindowLongPtr(nint window,int index,nint value);
    [System.Runtime.InteropServices.DllImport("user32")]static extern nint GetWindowLongPtr(nint window,int index);
    [System.Runtime.InteropServices.DllImport("user32")]static extern bool GetWindowPlacement(nint window,int[] placement);
    [System.Runtime.InteropServices.DllImport("user32")]static extern bool SetWindowPos(nint window,nint after,int x,int y,int width,int height,uint flags);
    public static void Run(){
        // Test runs at the same time must not cover each other, so each process gets its own place.
        int slot=Environment.ProcessId/4%64;
        Mutex place;
        for(;;slot=(slot+1)%64){
            place=new(false,"HearthTestPlace"+slot,out bool free);
            if(free)break;
            place.Dispose();
        }
        // Like the window of Codex: no title bar of its own, but it can be minimized.
        Window Make()=>new(){WindowStyle=WindowStyle.None,ResizeMode=ResizeMode.CanMinimize,ShowActivated=false,
            Title="Hearth test target",WindowStartupLocation=WindowStartupLocation.Manual,
            Left=-20000-slot%8*1400,Top=-20000-slot/8*1400,Width=1280,Height=720};
        var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
        Window codex=Make(),cover=Make();
        Window? side=null;
        cover.ShowInTaskbar=false;
        codex.Show();
        static nint Id(Window window)=>new System.Windows.Interop.WindowInteropHelper(window).Handle;
        static string Handle(Window window)=>Id(window).ToString();
        // Really maximizing a window would bring it onto a display and make it active. For Windows, this one is maximized as well: it keeps its size from before.
        void Maximize(bool on){
            nint h=Id(codex),style=GetWindowLongPtr(h,-16);
            var placement=new int[11];placement[0]=44;
            SetWindowLongPtr(h,-16,on?style|0x1000000:style&~0x1000000);
            GetWindowPlacement(h,placement);
            SetWindowPos(h,0,0,0,on?1380:1280,on?1300:720,0x16);
        }
        // The other windows of the Codex app, with the styles that they have there. All belong to the same process.
        string Side(string kind){
            if(kind=="main")return Handle(codex);
            side?.Close();
            side=new(){ShowActivated=false,ShowInTaskbar=false,Title="Hearth test side window",WindowStartupLocation=WindowStartupLocation.Manual,
                Left=codex.Left+100,Top=codex.Top+60,Width=800,Height=600,ResizeMode=ResizeMode.NoResize};
            switch(kind){
                case "hud":side.Topmost=true;(side.Width,side.Height)=(420,560);break;
                // See-through in Codex, which its styles do not tell. It can be larger than the main window.
                case "veil":side.Topmost=true;side.WindowStyle=WindowStyle.None;
                    (side.Left,side.Top,side.Width,side.Height)=(codex.Left,codex.Top,codex.Width,codex.Height);break;
                case "dialog":side.Owner=codex;break;
                case "tool":side.WindowStyle=WindowStyle.ToolWindow;break;
                // Codex shows this one in its place for half a second while the main window is minimized or returns.
                case "stand-in":side.Topmost=true;side.WindowStyle=WindowStyle.None;side.AllowsTransparency=true;
                    (side.Left,side.Top,side.Width,side.Height)=(cover.Left-2,cover.Top,codex.Width+4,codex.Height+84);break;
                case "chat":side.ResizeMode=ResizeMode.CanResize;break;
                case "pinned chat":side.ResizeMode=ResizeMode.CanResize;side.Topmost=true;(side.Width,side.Height)=(1200,700);break;
                case "second main":side.ResizeMode=ResizeMode.CanResize;(side.Width,side.Height)=(1240,700);break;
            }
            side.Show();
            // WPF gives a window without a taskbar button a hidden owner. Those of Codex have none.
            if(side.Owner==null)SetWindowLongPtr(Id(side),-8,0);
            // Click-through, not in the taskbar, never active.
            if(kind=="stand-in")SetWindowLongPtr(Id(side),-20,GetWindowLongPtr(Id(side),-20)|0x080000a0);
            return Handle(side);
        }
        Task.Run(()=>{
            Console.WriteLine("ready");
            while(Console.ReadLine() is { } command){
                string reply="done";
                app.Dispatcher.Invoke(()=>{
                    if(command.StartsWith("open "))reply=Side(command[5..]);
                    else switch(command){
                        case "small":codex.Width=900;codex.Height=1000;break;
                        case "large":codex.Width=1280;codex.Height=720;break;
                        case "cover":(cover.Width,cover.Height)=(codex.Width,codex.Height);cover.Show();break;
                        case "uncover":cover.Hide();break;
                        case "minimize":codex.WindowState=WindowState.Minimized;break;
                        case "restore":codex.WindowState=WindowState.Normal;break;
                        // A minimized window has no place to start from and would come back on a display.
                        case "shift":if(codex.WindowState==WindowState.Normal)(codex.Left,codex.Top)=(codex.Left+40,codex.Top+30);else reply="minimized";break;
                        case "home":(codex.Left,codex.Top)=(cover.Left,cover.Top);break;
                        case "maximize":Maximize(true);break;
                        case "unmaximize":Maximize(false);break;
                        case "half":codex.Width=640;break;
                        case "large side":(side!.Width,side.Height)=(1100,720);break;
                        // As fast as a gaming mouse, 1000 moves a second. Thread.Sleep would wait much longer than a millisecond.
                        case "drag":{
                            var clock=Stopwatch.StartNew();
                            for(int i=1;i<=1000;i++){
                                SetWindowPos(Id(codex),0,(int)cover.Left+i%100,(int)cover.Top+i%70,0,0,0x15);
                                while(clock.Elapsed.TotalMilliseconds<i)Thread.SpinWait(50);
                            }
                            break;
                        }
                        case "close side":side?.Close();side=null;break;
                        case "close":codex.Close();codex=Make();break;
                        case "reopen":codex.Show();break;
                    }
                    if(codex.WindowState==WindowState.Normal&&codex.Left>-10000){codex.Hide();reply="came to a display";}
                });
                Console.WriteLine(reply);
            }
            app.Dispatcher.Invoke(app.Shutdown);
        });
        app.Run();
        place.Dispose();
    }
}
