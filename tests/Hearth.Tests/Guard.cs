using System.Diagnostics;
using System.IO;

namespace Hearth;

/// <summary>
/// The tests run in a process of their own. This starts it, and for a run that opens windows it also makes sure that the run ends.
/// Whoever sees a problem creates the stop file. Each process of the run looks for it ten times a second and ends by itself.
/// The first process looks as well, and ends the others when they do not react or take too long.
/// </summary>
static class Guard
{
    public const int Refused=2,Stopped=3;
    // What a finished run returns to the first process. Every other number, also 0 and 1, means that the run was ended or crashed.
    const int Good=10,Bad=11;
    static readonly TimeSpan Limit=TimeSpan.FromMinutes(10);
    public static int Finished(int failed)=>failed==0?Good:Bad;

    /// <summary>Called by each process that opens windows, before it does.</summary>
    public static void Obey(string stop)=>new Thread(()=>{
        while(!File.Exists(stop))Thread.Sleep(100);
        Environment.Exit(Stopped);
    }){IsBackground=true}.Start();

    public static int Run(string[] args,string? stop){
        void Say(string text)=>Console.WriteLine($"      {DateTime.Now:HH:mm:ss.fff} {text}");
        if(stop!=null&&File.Exists(stop)){Console.WriteLine($"Nothing was started, because the stop file exists: {stop}");return Stopped;}
        Say($"process {Environment.ProcessId} starts the tests: {string.Join(" ",args)}");
        using var run=Process.Start(new ProcessStartInfo(Environment.ProcessPath!,[..args,Fence.Helper]){UseShellExecute=false})!;
        Say($"process {run.Id} runs them");
        if(stop==null)run.WaitForExit();
        else{
            var clock=Stopwatch.StartNew();
            while(!run.WaitForExit(100)&&!File.Exists(stop)&&clock.Elapsed<Limit){}
            if(!run.HasExited&&!(File.Exists(stop)&&run.WaitForExit(2000)))run.Kill(true);
            run.WaitForExit();
        }
        int code=run.ExitCode;
        Say($"process {run.Id} ended with {code}");
        if(code is Good or Bad)return code-Good;
        if(code==Refused)return Refused;
        if(stop!=null&&File.Exists(stop)){Console.WriteLine("The stop file ended the tests.");return Stopped;}
        // Nothing may start the same thing again before someone has looked at it.
        if(stop!=null)File.WriteAllText(stop,$"The tests did not finish. Process {run.Id} ended with {code} at {DateTime.Now:yyyy-MM-dd HH:mm:ss}.\n");
        Console.WriteLine("The tests did not finish. Find out why before you run them again.");
        return Stopped;
    }
}
