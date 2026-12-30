using System.Runtime.InteropServices;

namespace Hearth;

interface IFrameSurface:IDisposable
{
    bool Present(int[] pixels,int width,int height,int alpha);
    /// <summary>Uploads the pictures of Yamada once. False means that this surface cannot draw it by itself; Present still works.</summary>
    bool LoadPortrait(int[] cutout,int[] back,float[] waves);
    /// <summary>Draws Yamada on the GPU from Yamada.FrameData. False means that the device failed, as with Present.</summary>
    bool PresentPortrait(float[] frame,int width,int height,int alpha);
    /// <summary>The same two steps for Yukimi: still picture and glyphs once, then the list from Torii.Arrange.</summary>
    bool LoadSnow(int[] back,int[] glyphs,int count)=>false;
    bool PresentSnow(int[] cells,int count,int width,int height,int alpha)=>false;
    /// <summary>The same for Noel and Autumn: still picture and table once, then the list from Artwork.Arrange. Alpha brings the layout along, see MainWindow.Packed.</summary>
    bool LoadArt(int scene,int[] back,int[] table)=>false;
    bool PresentArt(int[] placed,int count,int width,int height,int alpha)=>false;
    /// <summary>
    /// Copies the last frame that the GPU drew of Yamada, Noel or Autumn, before mask and opacity, for the controller preview. 1: done. 0: not ready, ask again with the next frame.
    /// -1: this surface cannot do it. With wait, the answer is never 0.
    /// </summary>
    int Preview(nint target,int stride,bool wait)=>-1;
    /// <summary>False after the device was lost. A still scene has to ask, because it does not draw.</summary>
    bool Alive()=>true;
    /// <summary>Stretches the last frame to a new window size, without a new frame.</summary>
    void Place(int width,int height,int alpha){}
    /// <summary>False when finished pictures of Noel and Autumn would get the edges and the place of Yukimi.</summary>
    bool Layouts=>true;
    /// <summary>Milliseconds inside the last Present, then the newest frame that reached the display and the refresh that showed it.</summary>
    (double present,uint shown,uint refresh) Times()=>default;
    /// <summary>Error codes of Windows: of the last call that failed, and of the graphics device.</summary>
    (int call,int device) Error()=>default;
}

sealed class DirectCompositionSurface:IFrameSurface
{
    [DllImport("HearthSurface")]static extern nint OpenSurface(nint hwnd);
    [DllImport("HearthSurface")]static extern int DrawSurface(nint surface,[In]int[] pixels,int w,int h,int alpha);
    [DllImport("HearthSurface",EntryPoint="LoadPortrait")]static extern int LoadScene(nint surface,[In]int[] cutout,[In]int[] back,[In]float[] waves);
    [DllImport("HearthSurface")]static extern int DrawPortrait(nint surface,[In]float[] frame,int w,int h,int alpha);
    [DllImport("HearthSurface",EntryPoint="LoadSnow")]static extern int LoadSnowScene(nint surface,[In]int[] back,[In]int[] glyphs,int count);
    [DllImport("HearthSurface")]static extern int DrawSnow(nint surface,[In]int[] cells,int count,int w,int h,int alpha);
    [DllImport("HearthSurface",EntryPoint="LoadArt")]static extern int LoadArtScene(nint surface,int scene,[In]int[] back,[In]int[] table);
    [DllImport("HearthSurface")]static extern int DrawArt(nint surface,[In]int[] placed,int count,int w,int h,int alpha);
    [DllImport("HearthSurface")]static extern int CopyPreview(nint surface,nint target,int stride,int wait);
    [DllImport("HearthSurface")]static extern int PlaceSurface(nint surface,int w,int h,int alpha);
    [DllImport("HearthSurface")]static extern int SurfaceAlive(nint surface);
    [DllImport("HearthSurface")]static extern double SurfaceTimes(nint surface,out uint shown,out uint refresh);
    [DllImport("HearthSurface")]static extern int SurfaceError(nint surface,out int device);
    [DllImport("HearthSurface")]static extern void CloseSurface(nint surface);
    nint handle;
    DirectCompositionSurface(nint value)=>handle=value;
    [DllImport("HearthSurface")]static extern void SurfacePlacement(int w,int h,int alpha,out System.Numerics.Matrix3x2 result);
    public bool Layouts{
        get{
            // Libraries from before Noel and Autumn do not have it.
            try{SurfacePlacement(1,1,0,out _);return true;}
            catch(EntryPointNotFoundException){return false;}
        }
    }
    public static IFrameSurface? Open(nint hwnd){
        nint value=OpenSurface(hwnd);
        return value==0?null:new DirectCompositionSurface(value);
    }
    public bool Present(int[] pixels,int width,int height,int alpha)=>DrawSurface(handle,pixels,width,height,alpha)!=0;
    public bool LoadPortrait(int[] cutout,int[] back,float[] waves){
        try{return LoadScene(handle,cutout,back,waves)!=0;}
        catch(EntryPointNotFoundException){return false;}
    }
    public bool PresentPortrait(float[] frame,int width,int height,int alpha)=>DrawPortrait(handle,frame,width,height,alpha)!=0;
    public bool LoadSnow(int[] back,int[] glyphs,int count){
        try{return LoadSnowScene(handle,back,glyphs,count)!=0;}
        catch(EntryPointNotFoundException){return false;}
    }
    public bool PresentSnow(int[] cells,int count,int width,int height,int alpha)=>DrawSnow(handle,cells,count,width,height,alpha)!=0;
    public bool LoadArt(int scene,int[] back,int[] table){
        try{return LoadArtScene(handle,scene,back,table)!=0;}
        catch(EntryPointNotFoundException){return false;}
    }
    public bool PresentArt(int[] placed,int count,int width,int height,int alpha)=>DrawArt(handle,placed,count,width,height,alpha)!=0;
    public int Preview(nint target,int stride,bool wait){
        try{return CopyPreview(handle,target,stride,wait?1:0);}
        catch(EntryPointNotFoundException){return -1;}
    }
    public void Place(int width,int height,int alpha){
        // An older library fits the picture with the next frame.
        try{PlaceSurface(handle,width,height,alpha);}
        catch(EntryPointNotFoundException){}
    }
    public bool Alive(){
        try{return SurfaceAlive(handle)!=0;}
        catch(EntryPointNotFoundException){return true;}
    }
    public (double present,uint shown,uint refresh) Times(){
        try{return (SurfaceTimes(handle,out uint shown,out uint refresh),shown,refresh);}
        catch(EntryPointNotFoundException){return default;}
    }
    public (int call,int device) Error()=>Error(handle);
    /// <param name="surface">0 asks why the last one did not open.</param>
    public static (int call,int device) Error(nint surface){
        try{return (SurfaceError(surface,out int device),device);}
        catch(Exception e)when(e is DllNotFoundException or EntryPointNotFoundException){return default;}
    }
    public void Dispose(){if(handle!=0){CloseSurface(handle);handle=0;}}
}

/// <summary>Owns the native surface and decides when a failed one may be tried again.</summary>
/// <param name="open">Null: WPF draws everything.</param>
sealed class NativeBackend(Func<nint,IFrameSurface?>? open)
{
    /// <summary>For "--measure": hears when the surface opens and closes, and why.</summary>
    public Action<string>? Report;
    public const double RetrySeconds=30;
    public const int Tries=3;
    /// <summary>Failures of a GPU scene that are further apart than this have nothing to do with each other.</summary>
    public const double SceneSeconds=600;
    IFrameSurface? surface;
    int failures;
    double retryAt;
    // For each scene from Yukimi on: how often the GPU version failed, and when it last did.
    readonly (int count,double at)[] sceneFailures=new (int,double)[4];
    int scene;
    bool missing=open==null;
    // Whether the surface took the current scene. Each scene opens its own surface.
    bool? loaded;
    // The library is too old for Noel and Autumn. It stays the same while Hearth runs.
    bool old;
    public bool IsOpen=>surface!=null;
    /// <param name="layouts">For a scene whose finished pictures need their own edges and place, see MainWindow.Packed.</param>
    public bool TryOpen(nint hwnd,double now,bool layouts=false){
        if(surface!=null)return true;
        if(missing||old&&layouts||failures>=Tries||now<retryAt)return false;
        try{surface=open!(hwnd);}
        catch(Exception e)when(e is DllNotFoundException or BadImageFormatException or EntryPointNotFoundException){
            missing=true;Report?.Invoke("no usable library");
            return false;
        }
        Report?.Invoke(surface==null?"did not open, "+Codes(DirectCompositionSurface.Error(0)):"opened");
        if(surface==null)Failed(now);
        else if(layouts&&!surface.Layouts){old=true;Close();}
        return surface!=null;
    }
    static string Codes((int call,int device) error)=>$"error {error.call:X8}, device {error.device:X8}";
    public bool Present(int[] pixels,int width,int height,int alpha,double now)=>
        surface!=null&&Shown(surface.Present(pixels,width,height,alpha),now);
    /// <summary>
    /// Asks each surface once. False means that Present has to deliver finished pixels.
    /// That is also the way on for a driver that fails again and again on this scene.
    /// </summary>
    public bool DrawsPortrait(Yamada portrait)=>
        Allowed(1)&&(loaded??=surface!.LoadPortrait(portrait.Cutout,portrait.Back,Yamada.Waves()));
    public bool DrawsSnow(Torii gate)=>
        Allowed(0)&&(loaded??=surface!.LoadSnow(gate.Still,gate.Glyphs(),gate.GlyphCount));
    public bool DrawsArt(int number,Artwork art)=>
        Allowed(number-2)&&(loaded??=surface!.LoadArt(number,art.Still,art.Table));
    bool Allowed(int index){
        scene=index;
        return surface!=null&&sceneFailures[index].count<Tries;
    }
    public bool PresentPortrait(float[] frame,int width,int height,int alpha,double now)=>
        surface!=null&&SceneShown(surface.PresentPortrait(frame,width,height,alpha),now);
    public bool PresentSnow(int[] cells,int count,int width,int height,int alpha,double now)=>
        surface!=null&&SceneShown(surface.PresentSnow(cells,count,width,height,alpha),now);
    public bool PresentArt(int[] placed,int count,int width,int height,int alpha,double now)=>
        surface!=null&&SceneShown(surface.PresentArt(placed,count,width,height,alpha),now);
    bool SceneShown(bool ok,double now){
        if(!ok){
            var (count,at)=sceneFailures[scene];
            sceneFailures[scene]=(now-at>SceneSeconds?1:count+1,now);
        }
        return Shown(ok,now);
    }
    public int Preview(nint target,int stride,bool wait)=>surface?.Preview(target,stride,wait)??-1;
    /// <summary>
    /// Closes a surface whose device is gone. It counts as a failed frame of what it showed, so the same retry rules apply.
    /// Otherwise a GPU scene that breaks the driver right after each frame would do so again every 30 seconds.
    /// </summary>
    /// <returns>True when the surface was just closed.</returns>
    public bool Lost(double now)=>surface?.Alive()==false&&!(loaded==true?SceneShown(false,now):Shown(false,now));
    /// <summary>A failure shows with the next frame or the next question, see Lost.</summary>
    public void Place(int width,int height,int alpha)=>surface?.Place(width,height,alpha);
    public (double present,uint shown,uint refresh) Times()=>surface?.Times()??default;
    bool Shown(bool ok,double now){
        if(ok)failures=0;
        else{Report?.Invoke("failed, "+Codes(surface!.Error()));Close();Failed(now);}
        return ok;
    }
    void Failed(double now){failures++;retryAt=now+RetrySeconds;}
    /// <summary>A new request from the user earns a fresh attempt.</summary>
    public void Reset(){
        failures=0;retryAt=0;
        Array.Clear(sceneFailures);
        if(loaded==false)loaded=null;
    }
    public void Close(){if(surface!=null)Report?.Invoke("closed");surface?.Dispose();surface=null;loaded=null;}
}
