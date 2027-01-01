using System.IO;

namespace Hearth;

/// <summary>What all scenes have in common, by their number.</summary>
static class Scenes
{
    public static readonly string[] Ids=["christmas-hearth","alpine-dusk","yukimi","yamada","noel","autumn"];
    /// <summary>Opacity and FPS for a scene. Each of the two counts until someone chooses that value.</summary>
    public static readonly (int opacity,int fps)[] Defaults=[(16,120),(16,120),(27,120),(23,120),(24,120),(22,120)];
}

/// <summary>Saved slider values and where they come from. settings.txt keeps the three lines Hearth 0.2.0 reads. Everything newer is a line in options.txt.</summary>
/// <param name="OpacityChosen">False while the opacity is the one that Hearth brought along with a scene.</param>
/// <param name="FpsChosen">The same for the frame rate. Each of the two has its own origin.</param>
sealed record Settings(int Scene,int Opacity,int Fps,bool AlwaysMove,bool OpacityChosen,bool FpsChosen)
{
    public const int DefaultOpacity=16,DefaultFps=120;
    // Builds between 0.2.0 and 0.2.1 only know Chosen, for both values together.
    // The automatic marks end with the value. If an older version changed settings.txt since, they no longer fit and do not count.
    const string Always="motion always",Chosen="values adjusted",AutomaticOpacity="automatic opacity ",AutomaticFps="automatic fps ";
    /// <summary>
    /// Start values of each scene in the versions that did not record where a value comes from. An opacity that belongs to one of these pairs follows the scene.
    /// The frame rate never does without a mark: nobody can tell whether 60 was chosen, and an update must not raise it.
    /// </summary>
    static readonly (int opacity,int[] fps)[] Earlier=[(16,[30,60]),(16,[30,60]),(27,[60,120]),(23,[60]),(24,[30,60]),(22,[30,60])];
    static bool Brought(int scene,int opacity,int fps)=>scene>=Earlier.Length||(opacity,fps)==(16,15)
        ||opacity==Earlier[scene].opacity&&Earlier[scene].fps.Contains(fps);
    /// <summary>False for a scene from another build of Hearth. Its number stays saved until the user picks a scene here.</summary>
    public bool Known=>Scene<Scenes.Defaults.Length;
    /// <summary>Returns null when nothing usable was saved.</summary>
    public static Settings? Load(string folder){
        try{
            var lines=File.ReadAllLines(Path.Combine(folder,"settings.txt"));
            if(lines.Length!=3)return null;
            int scene=int.TryParse(lines[0],out int s)&&s is >0 and <100?s:0;
            bool hasOpacity=int.TryParse(lines[1],out int o),hasFps=int.TryParse(lines[2],out int f);
            int opacity=hasOpacity?Math.Clamp(o,2,40):DefaultOpacity,fps=hasFps?Math.Clamp(f,0,120):DefaultFps;
            var options=Options(folder);
            return new(scene,opacity,fps,options.Contains(Always),
                hasOpacity&&!options.Contains(AutomaticOpacity+opacity)&&(options.Contains(Chosen)||!Brought(scene,opacity,fps)),
                hasFps&&!options.Contains(AutomaticFps+fps));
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
            var options=new[]{AlwaysMove?Always:null,OpacityChosen||FpsChosen?Chosen:null,
                OpacityChosen?null:AutomaticOpacity+Opacity,FpsChosen?null:AutomaticFps+Fps}.Where(line=>line!=null);
            Replace(Path.Combine(folder,"options.txt"),string.Concat(options.Select(line=>line+Environment.NewLine)));
        }catch(IOException){}catch(UnauthorizedAccessException){}
    }
    static void Replace(string file,string text){
        File.WriteAllText(file+".tmp",text);
        File.Move(file+".tmp",file,true);
    }
}
