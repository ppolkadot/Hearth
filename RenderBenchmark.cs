using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Threading;

namespace Hearth;

internal static class RenderBenchmark
{
    sealed record Sample(string state,int targetFps,double durationSeconds,long renderedFrames,double renderedFps,
        double processCpuPercentOfMachine,double processCpuMilliseconds,double elapsedMilliseconds,
        double? gpuUtilizationPercent,double? gpuFrameMilliseconds,string gpuLimit);
    sealed record Report(string schema,string measurementScope,string os,int logicalProcessors,
        DateTimeOffset createdUtc,IReadOnlyList<Sample> samples);

    public static void Run(string[] args){
        double duration=ReadDuration(args);
        string output=ReadOption(args,"--output")??"hearth-benchmark.json";
        var samples=new List<Sample>();
        foreach(var state in new[]{"visible","covered","minimized"})
        foreach(int fps in new[]{30,60,120})samples.Add(Measure(state,fps,duration));
        var report=new Report("hearth-render-benchmark-v1","headless CPU scene loop; synthetic visibility gate",
            Environment.OSVersion.VersionString,Environment.ProcessorCount,
            DateTimeOffset.UtcNow,samples);
        File.WriteAllText(output,JsonSerializer.Serialize(report,new JsonSerializerOptions{WriteIndented=true}));
    }

    static Sample Measure(string state,int fps,double duration){
        var renderGate=state switch{
            "visible"=>(available:true,minimized:false,covered:false),
            "covered"=>(available:true,minimized:false,covered:true),
            _=>(available:false,minimized:true,covered:false)};
        var scene=new Torii();
        using var process=Process.GetCurrentProcess();
        var wall=Stopwatch.StartNew();
        TimeSpan cpuStart=process.TotalProcessorTime;
        long frames=0;
        double next=0,interval=1.0/fps;
        while(wall.Elapsed.TotalSeconds<duration){
            double now=wall.Elapsed.TotalSeconds;
            if(RenderGate.ShouldRender(renderGate.available,renderGate.minimized,renderGate.covered,fps)&&now>=next){
                scene.Frame(now);
                frames++;
                next+=interval;
                if(next<now-interval)next=now+interval;
            }else{
                int wait=RenderGate.ShouldRender(renderGate.available,renderGate.minimized,renderGate.covered,fps)
                    ?Math.Clamp((int)Math.Ceiling((next-now)*1000),1,10):30;
                Thread.Sleep(wait);
            }
        }
        wall.Stop();
        TimeSpan cpu=process.TotalProcessorTime-cpuStart;
        double elapsed=wall.Elapsed.TotalSeconds;
        return new(state,fps,duration,frames,frames/elapsed,
            cpu.TotalSeconds/elapsed/Environment.ProcessorCount*100,cpu.TotalMilliseconds,wall.Elapsed.TotalMilliseconds,
            null,null,"GPU utilization and compositor work unavailable: headless run creates no visible D3D composition surface.");
    }

    static double ReadDuration(string[] args){
        string? value=ReadOption(args,"--duration-seconds");
        if(value is null)return 1;
        if(!double.TryParse(value,System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,out double seconds)
            ||!double.IsFinite(seconds)||seconds<.25||seconds>60)throw new ArgumentException("--duration-seconds must be between 0.25 and 60.");
        return seconds;
    }

    static string? ReadOption(string[] args,string name){
        int i=Array.IndexOf(args,name);
        if(i<0)return null;
        if(i+1>=args.Length||args[i+1].StartsWith("--",StringComparison.Ordinal))throw new ArgumentException(name+" needs a value.");
        return args[i+1];
    }
}
