using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Threading;

namespace Hearth;

/// <summary>
/// Console test runner. Drawing goes to a fake surface, so the native library is not needed.
/// "Hearth.Tests.exe pixels" compares the real surface with the reference instead, see PixelTests.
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
                UnitTests.Run(root);
                await ServerTests.Run();
                using var target=new Target();
                await WindowTests.Run(root,target);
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
    public void Do(string command){child.StandardInput.WriteLine(command);child.StandardOutput.ReadLine();}
    public void Dispose(){child.StandardInput.Close();if(!child.WaitForExit(3000))child.Kill();child.Dispose();}

    public static void Run(){
        // Test runs at the same time must not cover each other, so each process gets its own place.
        int slot=Environment.ProcessId/4%64;
        Window Make()=>new(){WindowStyle=WindowStyle.None,ResizeMode=ResizeMode.NoResize,ShowActivated=false,
            Title="Hearth test target",WindowStartupLocation=WindowStartupLocation.Manual,
            Left=-20000-slot%8*1400,Top=-20000-slot/8*1400,Width=1280,Height=720};
        var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
        Window codex=Make(),cover=Make();
        cover.ShowInTaskbar=false;
        codex.Show();
        Task.Run(()=>{
            Console.WriteLine("ready");
            while(Console.ReadLine() is { } command){
                app.Dispatcher.Invoke(()=>{
                    switch(command){
                        case "small":codex.Width=900;codex.Height=1000;break;
                        case "large":codex.Width=1280;codex.Height=720;break;
                        case "cover":(cover.Width,cover.Height)=(codex.Width,codex.Height);cover.Show();break;
                        case "uncover":cover.Hide();break;
                        case "minimize":codex.WindowState=WindowState.Minimized;break;
                        case "restore":codex.WindowState=WindowState.Normal;break;
                    }
                });
                Console.WriteLine("done");
            }
            app.Dispatcher.Invoke(app.Shutdown);
        });
        app.Run();
    }
}
