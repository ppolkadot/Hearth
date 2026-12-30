using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Threading;

namespace Hearth;

/// <summary>
/// Console test runner. Drawing goes to a fake surface, so the native library is not needed.
/// "Hearth.Tests.exe pixels" compares the real surface with the reference instead, see PixelTests.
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
                using var target=new Target();
                await WindowTests.Run(root,target,args.ElementAtOrDefault(0));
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
        child=Process.Start(new ProcessStartInfo(Environment.ProcessPath!,"target"){
            RedirectStandardInput=true,RedirectStandardOutput=true,UseShellExecute=false,CreateNoWindow=true})!;
        child.StandardOutput.ReadLine();
        Select(true);
    }
    public void Select(bool on)=>Environment.SetEnvironmentVariable("HEARTH_TEST_TARGET",on?child.Id.ToString():"0");
    public void Do(string command)=>Ask(command);
    string Ask(string command){child.StandardInput.WriteLine(command);return child.StandardOutput.ReadLine()!;}
    /// <summary>Opens one of the other windows that Codex has, see Side, or returns the handle of the main one.</summary>
    public nint Open(string kind)=>nint.Parse(Ask("open "+kind));
    public void Dispose(){child.StandardInput.Close();if(!child.WaitForExit(3000))child.Kill();child.Dispose();}

    [System.Runtime.InteropServices.DllImport("user32")]static extern nint SetWindowLongPtr(nint window,int index,nint value);
    public static void Run(){
        // Test runs at the same time must not cover each other, so each process gets its own place.
        int slot=Environment.ProcessId/4%64;
        // Like the window of Codex: no title bar of its own, but it can be minimized.
        Window Make()=>new(){WindowStyle=WindowStyle.None,ResizeMode=ResizeMode.CanMinimize,ShowActivated=false,
            Title="Hearth test target",WindowStartupLocation=WindowStartupLocation.Manual,
            Left=-20000-slot%8*1400,Top=-20000-slot/8*1400,Width=1280,Height=720};
        var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
        Window codex=Make(),cover=Make();
        Window? side=null;
        cover.ShowInTaskbar=false;
        codex.Show();
        static string Handle(Window window)=>new System.Windows.Interop.WindowInteropHelper(window).Handle.ToString();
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
                case "chat":side.ResizeMode=ResizeMode.CanResize;break;
                case "pinned chat":side.ResizeMode=ResizeMode.CanResize;side.Topmost=true;(side.Width,side.Height)=(1200,700);break;
                case "second main":side.ResizeMode=ResizeMode.CanResize;(side.Width,side.Height)=(1240,700);break;
            }
            side.Show();
            // WPF gives a window without a taskbar button a hidden owner. Those of Codex have none.
            if(side.Owner==null)SetWindowLongPtr(new System.Windows.Interop.WindowInteropHelper(side).Handle,-8,0);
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
                        case "shift":(codex.Left,codex.Top)=(codex.Left+40,codex.Top+30);break;
                        case "home":(codex.Left,codex.Top)=(cover.Left,cover.Top);break;
                        // As fast as a gaming mouse.
                        case "drag":for(int i=1;i<=300;i++){codex.Left=cover.Left+i%100;codex.Top=cover.Top+i%70;Thread.Sleep(1);}break;
                        case "close side":side?.Close();side=null;break;
                        case "close":codex.Close();codex=Make();break;
                        case "reopen":codex.Show();break;
                    }
                });
                Console.WriteLine(reply);
            }
            app.Dispatcher.Invoke(app.Shutdown);
        });
        app.Run();
    }
}
