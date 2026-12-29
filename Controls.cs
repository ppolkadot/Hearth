using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Media.Imaging;

namespace Hearth;

public partial class MainWindow
{
    static readonly string[] SceneIds = ["christmas-hearth","alpine-dusk","yukimi","yamada"];
    readonly CancellationTokenSource stopping = new();
    record Request(string? scene=null,int? fps=null,int? opacity=null,string? action=null);

    internal static void PreviewScene(string scene){
        BitmapSource frame;
        switch(scene){
            case "christmas-hearth":case "alpine-dusk":
                var pixel=new Scene(scene=="alpine-dusk");pixel.Frame(2);frame=pixel.Image;break;
            case "yukimi":
                var torii=new Torii();torii.Frame(2);frame=torii.Image;break;
            case "yamada":
                var art=new Yamada();art.Frame(2);frame=art.Image;break;
            default:throw new ArgumentException("Unknown scene");
        }
        var png=new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(frame));
        var dir=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Hearth","Previews");
        Directory.CreateDirectory(dir);
        using var output=File.Create(Path.Combine(dir,scene+".png"));
        png.Save(output);
    }

    async Task Serve(CancellationToken stop)
    {
        while(!stop.IsCancellationRequested){
            try{
                using var pipe=new NamedPipeServerStream("Hearth.Codex.Controls.v1",PipeDirection.InOut,1,
                    PipeTransmissionMode.Byte,PipeOptions.Asynchronous|PipeOptions.CurrentUserOnly);
                await pipe.WaitForConnectionAsync(stop);
                using var timeout=CancellationTokenSource.CreateLinkedTokenSource(stop);
                timeout.CancelAfter(5000);
                byte[] buffer=new byte[1024];
                int length=0;
                while(length<buffer.Length){
                    int count=await pipe.ReadAsync(buffer.AsMemory(length),timeout.Token);
                    if(count==0)break;
                    length+=count;
                    if(buffer[length-1]==10)break;
                }
                if(length==0||buffer[length-1]!=10)continue;
                string reply;
                bool quit=false;
                try{
                    var req=JsonSerializer.Deserialize<Request>(buffer.AsSpan(0,length))??throw new JsonException();
                    reply=await Dispatcher.InvokeAsync(()=>ControlScene(req));
                    quit=req.action=="quit";
                }catch(JsonException){reply="""{"error":"Invalid request"}""";}
                await pipe.WriteAsync(Encoding.UTF8.GetBytes(reply+"\n"),timeout.Token);
                // The client closes after receiving the response.
                _ = await pipe.ReadAsync(buffer.AsMemory(0,1),timeout.Token);
                if(quit){await Dispatcher.InvokeAsync(Close);return;}
            }catch(OperationCanceledException)when(stop.IsCancellationRequested){return;}
            catch(OperationCanceledException){}
            catch(Exception e)when(e is IOException or UnauthorizedAccessException){await Task.Delay(100);}
        }
    }

    string ControlScene(Request r){
        string Error(string message)=>JsonSerializer.Serialize(new{error=message});
        if(r.opacity is <2 or >40||r.fps is <0 or >120||r.action is not (null or "on" or "off" or "copy" or "quit"))
            return Error("Invalid scene settings.");
        if(r.action=="copy"&&r.scene!=null){
            int index=Array.IndexOf(SceneIds,r.scene);
            if(index<0)return Error("Unknown scene.");
            try{Clipboard.SetText(Palette(index));return JsonSerializer.Serialize(new{copied=r.scene});}
            catch(System.Runtime.InteropServices.COMException){return Error("Clipboard busy.");}
        }
        if(r.scene!=null){
            int i=Array.IndexOf(SceneIds,r.scene);
            if(i<0||i==3&&!Portrait.IsEnabled)return Error("Scene unavailable.");
            if(i!=choice)SelectScene(i switch{0=>Fire,1=>Snow,2=>Gate,_=>Portrait},new());
            if(choice!=i)return Error(Status.Text);
        }
        if(r.opacity.HasValue)Strength.Value=r.opacity.Value;
        if(r.fps.HasValue)Speed.Value=r.fps.Value;
        if(r.action=="on"&&overlay==null)Apply(this,new());
        if(r.action=="on"&&overlay==null)return Error(Status.Text);
        if(r.action is "off" or "quit")Restore(this,new());
        if(r.action=="copy"){
            Copy(this,new());
            if(Status.Text.StartsWith("Clipboard busy"))return Error(Status.Text);
        }
        return JsonSerializer.Serialize(new{scene=SceneIds[choice],enabled=overlay!=null,
            visible=overlay?.IsVisible==true,controllerVisible=IsVisible,opacity=(int)Strength.Value,fps=(int)Speed.Value});
    }
}
