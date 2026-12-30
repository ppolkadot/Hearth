using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Windows.Threading;
using static Hearth.Tests;

namespace Hearth;

static class ServerTests
{
    static readonly string pipe=Host.Pipe+".server";
    static async Task<NamedPipeClientStream> Connect(){
        var client=new NamedPipeClientStream(".",pipe,PipeDirection.InOut,PipeOptions.Asynchronous);
        await client.ConnectAsync(3000);
        return client;
    }
    static async Task<string?> Send(string line){
        using var client=await Connect();
        await client.WriteAsync(Encoding.UTF8.GetBytes(line+"\n"));
        using var reader=new StreamReader(client);
        return await reader.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(5));
    }

    public static async Task Run(){
        var handled=new List<int?>();
        bool quit=false,stuck=true;
        // A separate dispatcher thread plays the UI, so a test can block it.
        var ready=new TaskCompletionSource<Dispatcher>();
        var thread=new Thread(()=>{ready.SetResult(Dispatcher.CurrentDispatcher);Dispatcher.Run();}){IsBackground=true};
        thread.Start();
        var ui=await ready.Task;
        using var stop=new CancellationTokenSource();
        var server=new ControlServer(pipe,ui,r=>{
            if(r.fps==99)throw new InvalidOperationException();
            if(r.fps==98)throw new OutOfMemoryException();
            handled.Add(r.opacity);
            return r.opacity==99?(ControlServer.Error("Invalid scene settings."),false):("{\"ok\":true}",true);
        },()=>{
            if(stuck){stuck=false;throw new FormatException();}
            quit=true;
        },700);
        var running=Task.Run(()=>server.Run(stop.Token));

        Check(await Send("{\"opacity\":20}")=="{\"ok\":true}"&&handled is [20],"valid request gets a reply");
        Check((await Send("not json"))?.Contains("Invalid request")==true,"invalid JSON gets an error");
        Check((await Send("{\"fps\":99}"))?.Contains("could not finish")==true,"a failing handler gets an error");

        Check((await Send("{\"fps\":98}"))?.Contains("OutOfMemory")==true&&await Send("{\"opacity\":20}")=="{\"ok\":true}","chat control survives a request that ran out of memory");

        // A client that sends one byte at a time must not hold the only pipe past the limit.
        using(var slow=await Connect()){
            var clock=Stopwatch.StartNew();
            try{
                while(clock.ElapsedMilliseconds<3000){await slow.WriteAsync(new byte[]{32});await Task.Delay(100);}
            }catch(IOException){}
            Check(clock.ElapsedMilliseconds<1500,"slow request ends at the deadline",clock.ElapsedMilliseconds);
        }
        Check(await Send("{\"opacity\":21}")!=null,"next client is served after a slow one");

        handled.Clear();
        using var release=new ManualResetEventSlim();
        _=ui.InvokeAsync(release.Wait,DispatcherPriority.Send);
        using(var client=await Connect()){
            await client.WriteAsync(Encoding.UTF8.GetBytes("{\"opacity\":33}\n"));
            await Task.Delay(100);
        }
        await Task.Delay(200);
        release.Set();
        await Send("{\"opacity\":22}");
        Check(!handled.Contains(33),"a request whose client left never runs",string.Join(" ",handled));

        release.Reset();
        _=ui.InvokeAsync(release.Wait,DispatcherPriority.Send);
        var late=await Send("{\"opacity\":34}");
        release.Set();
        await Send("{\"opacity\":23}");
        Check(late?.Contains("busy")==true&&!handled.Contains(34),"an expired request reports busy and never runs",late);

        await Send("{\"action\":\"quit\",\"opacity\":99}");
        await Task.Delay(100);
        Check(!quit&&!running.IsCompleted,"a rejected quit keeps Hearth running");
        await Send("{\"action\":\"quit\"}");
        Check(!quit&&await Send("{\"opacity\":24}")=="{\"ok\":true}","chat control survives a failed quit");
        await Send("{\"action\":\"quit\"}");
        await Task.WhenAny(running,Task.Delay(2000));
        Check(quit&&running.IsCompleted,"an accepted quit closes Hearth");
        stop.Cancel();
        ui.InvokeShutdown();
    }
}
