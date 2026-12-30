using System.Globalization;
using System.IO;
using System.Text;

namespace Hearth;

/// <summary>
/// Shows where the time of each frame went. Only "--measure" creates it. frames.csv gets one line per frame, fps.log the last average.
/// All times are milliseconds, except "at", which is seconds since the start.
/// </summary>
sealed class FrameLog
{
    readonly string folder,file;
    readonly StringBuilder rows=new();
    double woke,late,track,previous;
    public FrameLog(string folder){
        this.folder=folder;file=Path.Combine(folder,"frames.csv");
        Directory.CreateDirectory(folder);
        // late: the timer woke up after its due time. queue: from there to the window thread. track: following the Codex window.
        // draw: the whole frame, with present as a part of it. gap: since the frame before.
        // shown and refresh: the newest frame on the display and the refresh that showed it. Zero when Windows does not report them.
        try{File.WriteAllText(file,"at,late,queue,track,draw,present,gap,scene,native,shown,refresh\n");}
        catch(IOException){}catch(UnauthorizedAccessException){}
    }
    public void Start(){woke=late=track=previous=0;}
    public void Woke(double due,double now){woke=now;late=Math.Max(late,now-due);}
    public void Tracked(double seconds)=>track+=seconds;
    public void Frame(double began,double ended,int scene,NativeBackend native){
        var (present,shown,refresh)=native.Times();
        rows.Append(CultureInfo.InvariantCulture,$"{began:F4},{late*1000:F2},{(woke>0?began-woke:0)*1000:F2},{track*1000:F2},{(ended-began)*1000:F2},{present:F2},{(previous>0?began-previous:0)*1000:F2},{scene},{(native.IsOpen?1:0)},{shown},{refresh}\n");
        previous=began;late=track=0;
    }
    /// <summary>Writes the collected lines. The disk must not hold up the window thread, except at the very end.</summary>
    public void Save(string? stats=null){
        var text=rows.ToString();
        rows.Clear();
        void Write(){
            lock(file){
                // One of the two can be open in another program.
                try{if(stats!=null)File.WriteAllText(Path.Combine(folder,"fps.log"),stats+Environment.NewLine);}
                catch(IOException){}catch(UnauthorizedAccessException){}
                try{File.AppendAllText(file,text);}
                catch(IOException){}catch(UnauthorizedAccessException){}
            }
        }
        if(stats==null)Write();else Task.Run(Write);
    }
}
