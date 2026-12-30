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
    /// <summary>
    /// Copies the last portrait frame, before mask and opacity, for the controller preview. 1: done. 0: not ready, ask again with the next frame.
    /// -1: this surface cannot do it. With wait, the answer is never 0.
    /// </summary>
    int Preview(nint target,int stride,bool wait)=>-1;
    /// <summary>False after the device was lost. A still scene has to ask, because it does not draw.</summary>
    bool Alive()=>true;
    /// <summary>Milliseconds inside the last Present, then the newest frame that reached the display and the refresh that showed it.</summary>
    (double present,uint shown,uint refresh) Times()=>default;
}

sealed class DirectCompositionSurface:IFrameSurface
{
    [DllImport("HearthSurface")]static extern nint OpenSurface(nint hwnd);
    [DllImport("HearthSurface")]static extern int DrawSurface(nint surface,[In]int[] pixels,int w,int h,int alpha);
    [DllImport("HearthSurface",EntryPoint="LoadPortrait")]static extern int LoadScene(nint surface,[In]int[] cutout,[In]int[] back,[In]float[] waves);
    [DllImport("HearthSurface")]static extern int DrawPortrait(nint surface,[In]float[] frame,int w,int h,int alpha);
    [DllImport("HearthSurface",EntryPoint="LoadSnow")]static extern int LoadSnowScene(nint surface,[In]int[] back,[In]int[] glyphs,int count);
    [DllImport("HearthSurface")]static extern int DrawSnow(nint surface,[In]int[] cells,int count,int w,int h,int alpha);
    [DllImport("HearthSurface")]static extern int CopyPreview(nint surface,nint target,int stride,int wait);
    [DllImport("HearthSurface")]static extern int SurfaceAlive(nint surface);
    [DllImport("HearthSurface")]static extern double SurfaceTimes(nint surface,out uint shown,out uint refresh);
    [DllImport("HearthSurface")]static extern void CloseSurface(nint surface);
    nint handle;
    DirectCompositionSurface(nint value)=>handle=value;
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
    public int Preview(nint target,int stride,bool wait){
        try{return CopyPreview(handle,target,stride,wait?1:0);}
        catch(EntryPointNotFoundException){return -1;}
    }
    public bool Alive(){
        try{return SurfaceAlive(handle)!=0;}
        catch(EntryPointNotFoundException){return true;}
    }
    public (double present,uint shown,uint refresh) Times(){
        try{return (SurfaceTimes(handle,out uint shown,out uint refresh),shown,refresh);}
        catch(EntryPointNotFoundException){return default;}
    }
    public void Dispose(){if(handle!=0){CloseSurface(handle);handle=0;}}
}

/// <summary>Owns the native surface and decides when a failed one may be tried again.</summary>
sealed class NativeBackend(Func<nint,IFrameSurface?> open)
{
    public const double RetrySeconds=30;
    public const int Tries=3;
    /// <summary>Failures of a GPU scene that are further apart than this have nothing to do with each other.</summary>
    public const double SceneSeconds=600;
    IFrameSurface? surface;
    int failures,sceneFailures;
    double retryAt,sceneFailedAt;
    bool missing;
    // Whether the surface took the current scene. Each scene opens its own surface.
    bool? loaded;
    public bool IsOpen=>surface!=null;
    public bool TryOpen(nint hwnd,double now){
        if(surface!=null)return true;
        if(missing||failures>=Tries||now<retryAt)return false;
        try{surface=open(hwnd);}
        catch(Exception e)when(e is DllNotFoundException or BadImageFormatException or EntryPointNotFoundException){missing=true;return false;}
        if(surface==null)Failed(now);
        return surface!=null;
    }
    public bool Present(int[] pixels,int width,int height,int alpha,double now)=>
        surface!=null&&Shown(surface.Present(pixels,width,height,alpha),now);
    /// <summary>
    /// Asks each surface once. False means that Present has to deliver finished pixels.
    /// That is also the way on for a driver that fails again and again on this scene.
    /// </summary>
    public bool DrawsPortrait(Yamada scene)=>
        surface!=null&&sceneFailures<Tries&&(loaded??=surface.LoadPortrait(scene.Cutout,scene.Back,Yamada.Waves()));
    public bool DrawsSnow(Torii scene)=>
        surface!=null&&sceneFailures<Tries&&(loaded??=surface.LoadSnow(scene.Still,scene.Glyphs(),scene.GlyphCount));
    public bool PresentPortrait(float[] frame,int width,int height,int alpha,double now)=>
        surface!=null&&SceneShown(surface.PresentPortrait(frame,width,height,alpha),now);
    public bool PresentSnow(int[] cells,int count,int width,int height,int alpha,double now)=>
        surface!=null&&SceneShown(surface.PresentSnow(cells,count,width,height,alpha),now);
    bool SceneShown(bool ok,double now){
        if(!ok){
            sceneFailures=now-sceneFailedAt>SceneSeconds?1:sceneFailures+1;
            sceneFailedAt=now;
        }
        return Shown(ok,now);
    }
    public int Preview(nint target,int stride,bool wait)=>surface?.Preview(target,stride,wait)??-1;
    /// <summary>Closes a surface whose device is gone. It counts as a failed frame, so the same retry rules apply.</summary>
    /// <returns>True when the surface was just closed.</returns>
    public bool Lost(double now)=>surface?.Alive()==false&&!Shown(false,now);
    public (double present,uint shown,uint refresh) Times()=>surface?.Times()??default;
    bool Shown(bool ok,double now){
        if(ok)failures=0;
        else{Close();Failed(now);}
        return ok;
    }
    void Failed(double now){failures++;retryAt=now+RetrySeconds;}
    /// <summary>A new request from the user earns a fresh attempt.</summary>
    public void Reset(){
        failures=sceneFailures=0;retryAt=0;
        if(loaded==false)loaded=null;
    }
    public void Close(){surface?.Dispose();surface=null;loaded=null;}
}
