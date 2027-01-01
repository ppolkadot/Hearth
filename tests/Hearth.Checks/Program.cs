namespace Hearth;

/// <summary>
/// The checks that need no window. This project has no WPF and contains only the files of the app that do without it, so it cannot open a window,
/// an overlay or the native surface. Everything else is in Hearth.Tests, which says what it opens.
/// </summary>
static class Program
{
    static int passed,failed;
    public static void Check(bool ok,string name,object? detail=null){
        Console.WriteLine($"{(ok?"pass":"FAIL")}  {name}{(ok||detail==null?"":"  ("+detail+")")}");
        if(ok)passed++;else failed++;
    }

    static int Main(){
        var root=Path.Combine(Path.GetTempPath(),"hearth-checks-"+Guid.NewGuid().ToString("N")[..8]);
        // Host reads this once, before anything else touches a folder.
        Environment.SetEnvironmentVariable("HEARTH_TEST_ROOT",root);
        Directory.CreateDirectory(root);
        try{
            Check(Host.Isolated&&Host.Data==root,"test run is isolated");
            Check(Type.GetType("System.Windows.Window, PresentationFramework")==null,"there is no WPF in this program");
            Checks.Run(root);
        }catch(Exception e){Check(false,"unexpected exception",e);}
        finally{try{Directory.Delete(root,true);}catch(IOException){}}
        Console.WriteLine($"{passed} passed, {failed} failed.");
        return failed==0?0:1;
    }
}
