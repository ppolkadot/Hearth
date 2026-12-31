using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Threading;

namespace Hearth;

/// <summary>
/// Console test runner. Drawing goes to a fake surface, so the native library is not needed.
/// "Hearth.Tests.exe pixels" compares the real surface with the reference instead, see PixelTests.
/// "Hearth.Tests.exe library <file>" shows an overlay with that real library, for example one of an earlier version, see WindowTests.Library.
/// "Hearth.Tests.exe States" runs only that part of WindowTests, "Units" everything that needs no second window.
/// It uses a private pipe, private events and a temporary data folder, and its only target is an off-screen window of its own child process.
/// </summary>
static class Tests
{
    static int failed;
    public static void Check(bool ok,string name,object? detail=null){
        Console.WriteLine($"{(ok?"pass":"FAIL")}  {name}{(ok||detail==null?"":"  ("+detail+")")}");
        if(!ok)failed++;
    }

    [STAThread]
    static int Main(string[] args){
        // The tests check places, order and numbers, so they leave the graphics card alone.
        System.Windows.Media.RenderOptions.ProcessRenderMode=System.Windows.Interop.RenderMode.SoftwareOnly;
        if(!args.Contains(Fence.Helper)){
            using var run=Process.Start(new ProcessStartInfo(Environment.ProcessPath!,[..args,Fence.Helper]){UseShellExecute=false})!;
            run.WaitForExit();
            return run.ExitCode;
        }
        args=[..args.Where(arg=>arg!=Fence.Helper)];
        if(args is ["target"]){Target.Run();return 0;}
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
                if(args is [] or ["Units"]){
                    UnitTests.Run(root);
                    await ServerTests.Run();
                }
                Fence.Watch(Environment.ProcessId);
                using var target=new Target();
                if(args is ["library",var file]){
                    await WindowTests.Library(root,target,file);
                    app.Shutdown();
                    return;
                }
                await WindowTests.Run(root,target,args.ElementAtOrDefault(0));
                await Task.Delay(50);
                Check(Fence.Seen.Count==0,"no window of the tests came to a display",string.Join(", ",Fence.Seen));
                if(Fence.Stopped.Count>0)Console.WriteLine($"      kept off the displays: {string.Join(", ",Fence.Stopped.Distinct())}");
            }catch(Exception e){Check(false,"unexpected exception",e);}
            app.Shutdown();
        });
        app.Run();
        try{Directory.Delete(root,true);}catch(IOException){}
        Console.WriteLine(failed==0?"All C# tests passed.":$"{failed} C# tests failed.");
        return failed==0?0:1;
    }
}

/// <summary>Stands in for Codex: a window in another process, placed far outside every display.</summary>
sealed class Target:IDisposable
{
    readonly Process child;
    public Target(){
        child=Process.Start(new ProcessStartInfo(Environment.ProcessPath!,["target",Fence.Helper]){
            RedirectStandardInput=true,RedirectStandardOutput=true,UseShellExecute=false,CreateNoWindow=true})!;
        Fence.Watch(child.Id);
        child.StandardOutput.ReadLine();
        Select(true);
    }
    public void Select(bool on)=>Environment.SetEnvironmentVariable("HEARTH_TEST_TARGET",on?child.Id.ToString():"0");
    public void Do(string command){var reply=Ask(command);if(reply!="done")throw new InvalidOperationException(command+": "+reply);}
    string Ask(string command){child.StandardInput.WriteLine(command);return child.StandardOutput.ReadLine()!;}
    /// <summary>Opens one of the other windows that Codex has, see Side, or returns the handle of the main one.</summary>
    public nint Open(string kind)=>nint.Parse(Ask("open "+kind));
    public void Dispose(){child.StandardInput.Close();if(!child.WaitForExit(3000))child.Kill();child.Dispose();}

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
