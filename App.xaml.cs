using System.Threading;
using System.Windows;

namespace Hearth;

/// <summary>
/// Interaction logic for App.xaml
/// </summary>
public partial class App : Application
{
    EventWaitHandle? signal;
    RegisteredWaitHandle? listener;
    readonly List<EventWaitHandle> commands=new();
    readonly List<RegisteredWaitHandle> handlers=new();
    void Listen(string name,bool enabled,bool portrait=false){
        var ev=new EventWaitHandle(false,EventResetMode.AutoReset,name);
        commands.Add(ev);
        handlers.Add(ThreadPool.RegisterWaitForSingleObject(ev,(_,_)=>Dispatcher.InvokeAsync(()=>{
            if(MainWindow is Hearth.MainWindow w)w.Live(enabled,portrait);
        }),null,Timeout.Infinite,false));
    }
    protected override void OnStartup(StartupEventArgs e)
    {
        if(e.Args.Contains("--verify-render-gate")){
            try{RenderGate.Verify();}
            catch(Exception ex){Console.Error.WriteLine(ex.Message);Shutdown(1);return;}
            Shutdown();return;
        }
        if(e.Args.Contains("--benchmark")){
            try{RenderBenchmark.Run(e.Args);}
            catch(Exception ex){Console.Error.WriteLine(ex.Message);Shutdown(1);return;}
            Shutdown();return;
        }
        if(e.Args is ["--preview",var scene]){
            try{Hearth.MainWindow.PreviewScene(scene);Shutdown();}
            catch(Exception ex){Console.Error.WriteLine(ex.Message);Shutdown(1);}
            return;
        }
        if(e.Args.Contains("--export-autumn")){new Autumn().Export();Shutdown();return;}
        if(e.Args.Contains("--export-noel")){new Noel().Export();Shutdown();return;}
        if(e.Args.Contains("--render-yamada")){
            new Yamada().Export();Shutdown();return;
        }
        if(e.Args.Contains("--render")){
            new Torii().Export();Shutdown();return;
        }
        if(!e.Args.Contains("--verify")){
            string on=Host.Event("Torii"),off=Host.Event("Off"),portrait=Host.Event("Yamada");
            bool yamada=e.Args.Contains("--yamada");
            bool stop=e.Args.Contains("--off");
            if(stop||yamada||e.Args.Contains("--torii")){
                if(EventWaitHandle.TryOpenExisting(stop?off:yamada?portrait:on,out var handle)){
                    using(handle)handle.Set();
                    Shutdown();return;
                }
                if(stop){Shutdown();return;}
            }
            signal=new EventWaitHandle(false,EventResetMode.AutoReset,Host.Event("Show"),out bool first);
            if(!first){if(!e.Args.Contains("--background"))signal.Set();Shutdown();return;}
            Listen(portrait,true,true);Listen(on,true);Listen(off,false);
            listener=ThreadPool.RegisterWaitForSingleObject(signal,(_,_)=>Dispatcher.InvokeAsync(()=>{
                if(MainWindow is not null){
                    MainWindow.Show();
                    MainWindow.WindowState=WindowState.Normal;
                    MainWindow.Activate();
                }
            }),null,Timeout.Infinite,false);
        }
        if(Host.Software)System.Windows.Media.RenderOptions.ProcessRenderMode=System.Windows.Interop.RenderMode.SoftwareOnly;
        base.OnStartup(e);
        var controller=new Hearth.MainWindow();
        MainWindow=controller;
        if(!e.Args.Contains("--background"))controller.Show();
    }
    protected override void OnExit(ExitEventArgs e)
    {
        foreach(var h in handlers)h.Unregister(null);
        foreach(var ev in commands)ev.Dispose();
        listener?.Unregister(null);
        signal?.Dispose();
        base.OnExit(e);
    }
}
