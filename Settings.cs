using System.IO;

namespace Hearth;

/// <summary>Saved slider values. settings.txt keeps the three lines Hearth 0.2.0 reads. Newer options are lines in options.txt.</summary>
sealed record Settings(int Scene,int Opacity,int Fps,bool AlwaysMove,bool Adjusted)
{
    public const int DefaultOpacity=16,DefaultFps=60;
    const string Always="motion always",Chosen="values adjusted";
    /// <summary>
    /// The user never chose these values. Versions up to 0.2.0 did not record that, so a file without the mark counts as untouched
    /// when it holds the scene's own values, those of an earlier version, or the start values of 0.2.0.
    /// </summary>
    public bool Untouched=>!Adjusted&&Known&&((Opacity,Fps)==MainWindow.SceneDefaults[Scene]||(Opacity,Fps)==Earlier[Scene]||(Opacity,Fps)==(16,15));
    // Before every scene started with 60 FPS.
    static readonly (int opacity,int fps)[] Earlier=[(16,30),(16,30),(27,120),(23,60),(24,30),(22,30)];
    /// <summary>False for a scene from another build of Hearth. Its number stays saved until the user picks a scene here.</summary>
    public bool Known=>Scene<MainWindow.SceneDefaults.Length;
    /// <summary>Returns null when nothing usable was saved.</summary>
    public static Settings? Load(string folder){
        try{
            var lines=File.ReadAllLines(Path.Combine(folder,"settings.txt"));
            if(lines.Length!=3)return null;
            int scene=int.TryParse(lines[0],out int s)&&s is >0 and <100?s:0;
            int opacity=int.TryParse(lines[1],out int o)?Math.Clamp(o,2,40):DefaultOpacity;
            int fps=int.TryParse(lines[2],out int f)?Math.Clamp(f,0,120):DefaultFps;
            var options=Options(folder);
            return new(scene,opacity,fps,options.Contains(Always),options.Contains(Chosen));
        }catch(IOException){return null;}catch(UnauthorizedAccessException){return null;}
    }
    static string[] Options(string folder){
        try{return File.ReadAllLines(Path.Combine(folder,"options.txt"));}
        catch(IOException){return [];}catch(UnauthorizedAccessException){return [];}
    }
    public static bool LoadAlwaysMove(string folder)=>Options(folder).Contains(Always);
    public void Save(string folder){
        try{
            Directory.CreateDirectory(folder);
            Replace(Path.Combine(folder,"settings.txt"),$"{Scene}{Environment.NewLine}{Opacity}{Environment.NewLine}{Fps}{Environment.NewLine}");
            var options=new[]{AlwaysMove?Always:null,Adjusted?Chosen:null}.Where(line=>line!=null);
            Replace(Path.Combine(folder,"options.txt"),string.Concat(options.Select(line=>line+Environment.NewLine)));
        }catch(IOException){}catch(UnauthorizedAccessException){}
    }
    static void Replace(string file,string text){
        File.WriteAllText(file+".tmp",text);
        File.Move(file+".tmp",file,true);
    }
}
