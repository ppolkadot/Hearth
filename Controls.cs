using System.IO;
using System.IO.Pipes;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Hearth;

sealed record Request(string? scene=null,int? fps=null,int? opacity=null,string? action=null,string? motion=null);

/// <summary>One JSON line in, one JSON line out, one client at a time, current user only.</summary>
sealed class ControlServer(string name,Dispatcher dispatcher,Func<Request,(string reply,bool ok)> handle,Action quit,int limit=5000)
{
    public static string Error(string message)=>JsonSerializer.Serialize(new{error=message});

    public async Task Run(CancellationToken stop){
        while(!stop.IsCancellationRequested){
            try{
                using var pipe=new NamedPipeServerStream(name,PipeDirection.InOut,1,
                    PipeTransmissionMode.Byte,PipeOptions.Asynchronous|PipeOptions.CurrentUserOnly);
                await pipe.WaitForConnectionAsync(stop);
                if(await Exchange(pipe,stop)){await dispatcher.InvokeAsync(quit);return;}
            }catch(OperationCanceledException)when(stop.IsCancellationRequested){return;}
            catch(OperationCanceledException){}
            // Whatever went wrong with one client, the next one needs a server.
            catch(Exception){await Task.Delay(100);}
        }
    }

    /// <returns>True when a valid quit request was accepted.</returns>
    async Task<bool> Exchange(NamedPipeServerStream pipe,CancellationToken stop){
        using var expiry=CancellationTokenSource.CreateLinkedTokenSource(stop);
        expiry.CancelAfter(limit);
        byte[] buffer=new byte[1024];
        int length=0;
        while(length<buffer.Length){
            int count=await pipe.ReadAsync(buffer.AsMemory(length),expiry.Token);
            if(count==0)return false;
            length+=count;
            if(buffer[length-1]==10)break;
        }
        if(buffer[length-1]!=10)return false;
        Request? request=null;
        try{request=JsonSerializer.Deserialize<Request>(buffer.AsSpan(0,length));}catch(JsonException){}
        // The client closes after it reads the reply. An earlier close means it gave up.
        using var leaving=CancellationTokenSource.CreateLinkedTokenSource(stop);
        var gone=Gone(pipe,leaving.Token);
        var result=request==null?(reply:Error("Invalid request"),ok:false):await Execute(request,gone,expiry);
        leaving.CancelAfter(1000);
        try{
            await pipe.WriteAsync(Encoding.UTF8.GetBytes(result.reply+"\n"),leaving.Token);
            await gone;
        }catch(Exception e)when(e is IOException or OperationCanceledException&&!stop.IsCancellationRequested){}
        return result.ok&&request?.action=="quit";
    }

    async Task<(string reply,bool ok)> Execute(Request request,Task gone,CancellationTokenSource expiry){
        // The token removes a request that still waits for the UI thread. One that already started completes.
        var work=dispatcher.InvokeAsync(()=>handle(request),DispatcherPriority.Normal,expiry.Token);
        if(await Task.WhenAny(work.Task,gone)==gone)expiry.Cancel();
        try{return await work.Task;}
        catch(OperationCanceledException){return (Error("Hearth is busy. The request was dropped."),false);}
        catch(Exception e){return (Error("Hearth could not finish the request: "+e.GetType().Name),false);}
    }

    static async Task Gone(NamedPipeServerStream pipe,CancellationToken stop){
        byte[] rest=new byte[1];
        try{while(await pipe.ReadAsync(rest,stop)>0){}}
        catch(Exception e)when(e is IOException or OperationCanceledException or ObjectDisposedException){}
    }
}

public partial class MainWindow
{
    internal static readonly string[] SceneIds = ["christmas-hearth","alpine-dusk","yukimi","yamada","noel","autumn"];
    /// <summary>Opacity and FPS for a scene. Each of the two counts until someone chooses that value.</summary>
    internal static readonly (int opacity,int fps)[] SceneDefaults = [(16,120),(16,120),(27,120),(23,120),(24,120),(22,120)];
    readonly CancellationTokenSource stopping = new();

    internal static void PreviewScene(string scene){
        BitmapSource frame;
        switch(scene){
            case "christmas-hearth":case "alpine-dusk":
                var pixel=new Scene(scene=="alpine-dusk");pixel.Frame(2);frame=pixel.Image;break;
            case "yukimi":
                // The scene is transparent. Show it on the Yukimi surface color so snow stays visible in a light chat.
                var torii=new Torii();torii.Frame(2);frame=Flatten(torii.Image,0x101C2B);break;
            case "yamada":
                var art=new Yamada();art.Frame(2);frame=art.Image;break;
            case "noel":
                var room=new Noel();room.Frame(2);frame=room.Image;break;
            case "autumn":
                var courtyard=new Autumn();courtyard.Frame(2);frame=courtyard.Image;break;
            default:throw new ArgumentException("Unknown scene");
        }
        var png=new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(frame));
        var dir=Path.Combine(Host.Data,"Previews");
        Directory.CreateDirectory(dir);
        using var output=File.Create(Path.Combine(dir,scene+".png"));
        png.Save(output);
    }

    internal static BitmapSource Flatten(BitmapSource premultiplied,int background){
        int w=premultiplied.PixelWidth,h=premultiplied.PixelHeight;
        var pixels=new int[w*h];
        premultiplied.CopyPixels(pixels,w*4,0);
        for(int i=0;i<pixels.Length;i++){
            uint p=(uint)pixels[i],left=255-(p>>24),result=0;
            for(int shift=0;shift<24;shift+=8){
                uint value=((p>>shift)&255)+(((uint)background>>shift&255)*left+127)/255;
                result|=Math.Min(value,255)<<shift;
            }
            pixels[i]=(int)result;
        }
        return BitmapSource.Create(w,h,96,96,PixelFormats.Bgr32,null,pixels,w*4);
    }

    static readonly string version=typeof(MainWindow).Assembly
        .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0]??"unknown";

    static double? Rounded(double? value)=>value is { } v?Math.Round(v,1):null;
    /// <summary>
    /// Everything here is about the overlay, not about the preview. fps is what someone asked for, activeFps what the clock aims for now, renderedFps what was drawn,
    /// and submittedFps what the native surface took. None of them says what a display showed.
    /// </summary>
    object Report(){
        bool over=overlay?.IsVisible==true,moves=over&&rendering;
        var measured=clock.Measured(watch.Elapsed.TotalSeconds);
        return new{
            scene=SceneIds[choice],enabled=overlay!=null,visible=over,controllerVisible=IsVisible,
            opacity=(int)Strength.Value,fps=(int)Speed.Value,fpsSource=fpsFollows?"automatic":"chosen",
            protocol=2,version,state=State(),pause=Pause,
            backend=overlay==null?null:native.IsOpen?"native":"wpf",
            drawnBy=over?Drawer:null,fallback=over&&choice>1?native.Fallback:null,
            activeFps=moves?clock.Rate:0,
            renderedFps=moves?Rounded(measured?.drawn):0,submittedFps=moves?Rounded(measured?.submitted):0,
            displayHz=over?refresh(new System.Windows.Interop.WindowInteropHelper(overlay!).Handle):null,
            motion=alwaysMove?"always":"auto"};
    }
    /// <summary>An open native surface alone is no proof for the graphics card: it also shows finished pictures.</summary>
    string Drawer=>native.DrawsScene?"gpu":"cpu";

    internal (string reply,bool ok) ControlScene(Request r){
        (string,bool) Error(string message)=>(ControlServer.Error(message),false);
        if(r.opacity is <2 or >40||r.fps is <0 or >120||r.action is not (null or "on" or "off" or "copy" or "quit")
            ||r.motion is not (null or "auto" or "always"))
            return Error("Invalid scene settings.");
        int index=r.scene==null?choice:Array.IndexOf(SceneIds,r.scene);
        if(index<0)return Error("Unknown scene.");
        if(r.action=="copy"){
            try{Clipboard.SetText(Palette(index));return (JsonSerializer.Serialize(new{copied=SceneIds[index]}),true);}
            catch(System.Runtime.InteropServices.COMException){return Error("Clipboard busy.");}
        }
        if(index!=choice){
            if(!SceneButtons[index].IsEnabled)return Error("Scene unavailable.");
            if(!SelectScene(index))return Error(Status.Text);
        }else if(r.scene!=null)UseSceneDefaults();
        if(r.scene!=null)keptScene=null;
        // Asking for the value that is there already is a choice as well.
        if(r.opacity.HasValue)opacityFollows=false;
        if(r.fps.HasValue)fpsFollows=false;
        SetValues(r.opacity,r.fps);
        if(r.motion!=null)Motion.IsChecked=r.motion=="auto";
        if(r.action=="on"&&!Enable())return Error(Status.Text);
        if(r.action is "off" or "quit")Disable();
        // A request without any value only reads. Looking for the window again would change what someone is measuring.
        if(r.action==null&&r!=new Request())Refresh();
        if(r.scene!=null||r.opacity.HasValue||r.fps.HasValue||r.motion!=null)SaveSettings();
        return (JsonSerializer.Serialize(Report()),true);
    }
}
