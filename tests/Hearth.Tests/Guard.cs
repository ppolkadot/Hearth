using System.Diagnostics;
using System.IO;

namespace Hearth;

/// <summary>
/// The tests run in a process of their own. This starts it, and for a run that opens windows it also makes sure that the run ends.
/// Whoever sees a problem creates the stop file. Each process of the run looks for it ten times a second and ends by itself. It also ends when the process
/// that started it is gone. The first process looks as well, and ends the others when they do not react or take too long.
/// A run that did not finish leaves the stop file, so nothing starts the same thing again before someone has looked at it.
/// </summary>
static class Guard
{
    public const int Refused=2,Stopped=3;
    // What a finished run returns to the first process. Every other number, also 0 and 1, means that the run was ended or crashed.
    const int Good=10,Bad=11;
    const string Starter="HEARTH_TEST_STARTER";
    static readonly TimeSpan Limit=TimeSpan.FromMinutes(10);
    static string? file;
    public static int Finished(int failed)=>failed==0?Good:Bad;

    /// <summary>Called by each process that opens windows, before it does.</summary>
    public static void Obey(string stop){
        file=stop;
        Process? starter=null;
        try{starter=Process.GetProcessById(int.Parse(Environment.GetEnvironmentVariable(Starter)??""));}
        catch(Exception e)when(e is FormatException or ArgumentException){Halt("The process that started this one is gone.");}
        new Thread(()=>{
            while(!File.Exists(stop)&&!starter!.WaitForExit(100)){}
            Halt($"Process {starter!.Id} ended before the tests did.");
        }){IsBackground=true}.Start();
    }
    /// <summary>Ends this process, and with it the run.</summary>
    public static void Halt(string why){Mark(why);Environment.Exit(Stopped);}
    static void Mark(string why){
        try{if(file!=null&&!File.Exists(file))File.WriteAllText(file,$"{DateTime.Now:yyyy-MM-dd HH:mm:ss} The tests did not finish. {why}\n");}
        // Another process of the run was faster.
        catch(IOException){}
    }
    public static ProcessStartInfo Starts(params string[] args){
        var start=new ProcessStartInfo(Environment.ProcessPath!,[..args,Fence.Helper]){UseShellExecute=false};
        start.Environment[Starter]=Environment.ProcessId.ToString();
        return start;
    }

    public static int Run(string[] args,string? stop){
        void Say(string text)=>Console.WriteLine($"      {DateTime.Now:HH:mm:ss.fff} {text}");
        file=stop;
        if(stop!=null){
            if(File.Exists(stop)){Console.WriteLine($"Nothing was started, because the stop file exists: {stop}");return Stopped;}
            try{Directory.CreateDirectory(Path.GetDirectoryName(stop)!);using(new FileStream(stop,FileMode.CreateNew,FileAccess.Write,FileShare.None,1,FileOptions.DeleteOnClose)){}}
            catch(Exception e)when(e is IOException or UnauthorizedAccessException){Console.WriteLine($"Nothing was started, because nobody can create the stop file {stop}: {e.Message}");return Refused;}
        }
        Say($"process {Environment.ProcessId} starts the tests: {string.Join(" ",args)}");
        using var run=Process.Start(Starts(args))!;
        Say($"process {run.Id} runs them");
        bool asked=false;
        if(stop!=null){
            var clock=Stopwatch.StartNew();
            while(!run.WaitForExit(100)&&!(asked=File.Exists(stop))&&clock.Elapsed<Limit){}
            if(!run.WaitForExit(asked?2000:0)){
                if(!asked)Mark($"They took longer than {Limit.TotalMinutes} minutes.");
                // It can end by itself at the same moment.
                try{run.Kill(true);}catch(Exception e)when(e is InvalidOperationException or System.ComponentModel.Win32Exception or AggregateException){}
            }
        }
        run.WaitForExit();
        int code=run.ExitCode;
        Say($"process {run.Id} ended with {code}");
        if(code is Good or Bad)return code-Good;
        if(code==Refused)return Refused;
        Mark($"Process {run.Id} ended with {code}.");
        Console.WriteLine(asked?"The stop file ended the tests.":"The tests did not finish. Find out why before you run them again.");
        return Stopped;
    }
}
