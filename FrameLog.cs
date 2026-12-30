using System.Globalization;
using System.IO;
using System.Text;

namespace Hearth;

/// <summary>
/// Shows where the time of each frame went. Only "--measure" creates it. frames.csv gets one line per frame, fps.log the last average, surface.log see Note.
/// All times are milliseconds, except "at", which is seconds since the start.
/// </summary>
sealed class FrameLog
{
    readonly string folder,file;
    const string Header="at,late,queue,track,draw,present,gap,scene,native,shown,refresh,forced\n";
    readonly StringBuilder rows=new();
    double woke,late,track,tracking,drawn,previous;
    // Writes one part after the other. Only it uses the next fields.
    Task writer=Task.CompletedTask;
    readonly StringBuilder unsaved=new(Header);
    bool begun,averaged;
    // An average that found its file locked.
    string? waiting;
    public FrameLog(string folder){
        this.folder=folder;file=Path.Combine(folder,"frames.csv");
        Directory.CreateDirectory(folder);
        // late: the timer woke up after its due time. queue: from there to the window thread. track: following the Codex window.
        // draw: the whole frame, with present as a part of it. gap: since the frame before.
        // shown and refresh: the newest frame on the display and the refresh that showed it. Zero when Windows does not report them.
        // forced: drawn because something changed, not because the timer woke up. late and queue are zero then.
        Write("",null);
    }
    /// <summary>Nothing moved until now, so there is no frame before the next one to measure from.</summary>
    public void Start(){woke=late=track=previous=0;}
    /// <summary>Only the last one counts: the frame comes from it.</summary>
    public void Woke(double due,double now){woke=now;late=Math.Max(0,now-due);}
    /// <summary>Measures until Tracked. Frames that are drawn meanwhile have their own line and do not count.</summary>
    public void Tracking(double now){tracking=now;drawn=0;}
    public void Tracked(double now)=>track+=now-tracking-drawn;
    public void Frame(double began,double ended,int scene,NativeBackend native,bool forced=false){
        var (present,shown,refresh)=native.Times();
        rows.Append(CultureInfo.InvariantCulture,$"{began:F4},{(forced?0:late)*1000:F2},{(forced||woke==0?0:began-woke)*1000:F2},{track*1000:F2},{(ended-began)*1000:F2},{present:F2},{(previous>0?began-previous:0)*1000:F2},{scene},{(native.IsOpen?1:0)},{shown},{refresh},{(forced?1:0)}\n");
        previous=began;track=0;drawn+=ended-began;
        if(!forced)late=woke=0;
    }
    readonly StringBuilder notes=new();
    /// <summary>surface.log tells what happened to the native surface, with the clock of frames.csv. This is rare, so each time writes the whole file.</summary>
    public void Note(double at,string text)=>writer=writer.ContinueWith(_=>{
        notes.Append(CultureInfo.InvariantCulture,$"{at:F4} {text}\n");
        try{File.WriteAllText(Path.Combine(folder,"surface.log"),notes.ToString());}
        catch(IOException){}catch(UnauthorizedAccessException){}
    },TaskScheduler.Default);
    /// <summary>Writes the collected lines. The disk must not hold up the window thread, except at the very end.</summary>
    public void Save(string? stats=null){
        var text=rows.ToString();
        rows.Clear();
        writer=writer.ContinueWith(_=>Write(text,stats),TaskScheduler.Default);
        if(stats==null)writer.Wait(3000);
    }
    /// <summary>Either file can be open in another program. The next part then brings along what is missing. Nothing of an earlier session may stay.</summary>
    void Write(string text,string? stats){
        var average=Path.Combine(folder,"fps.log");
        try{
            waiting=stats??waiting;
            if(waiting!=null){File.WriteAllText(average,waiting+Environment.NewLine);averaged=true;waiting=null;}
            else if(!averaged)File.Delete(average);
        }catch(IOException){}catch(UnauthorizedAccessException){}
        unsaved.Append(text);
        try{
            if(begun)File.AppendAllText(file,unsaved.ToString());else File.WriteAllText(file,unsaved.ToString());
            begun=true;
            unsaved.Clear();
        }catch(IOException){}catch(UnauthorizedAccessException){}
    }
}
