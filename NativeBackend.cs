using System.Runtime.InteropServices;

namespace Hearth;

interface IFrameSurface:IDisposable
{
    bool Present(int[] pixels,int width,int height,int alpha);
}

sealed class DirectCompositionSurface:IFrameSurface
{
    [DllImport("HearthSurface")]static extern nint OpenSurface(nint hwnd);
    [DllImport("HearthSurface")]static extern int DrawSurface(nint surface,[In]int[] pixels,int w,int h,int alpha);
    [DllImport("HearthSurface")]static extern void CloseSurface(nint surface);
    nint handle;
    DirectCompositionSurface(nint value)=>handle=value;
    public static IFrameSurface? Open(nint hwnd){
        nint value=OpenSurface(hwnd);
        return value==0?null:new DirectCompositionSurface(value);
    }
    public bool Present(int[] pixels,int width,int height,int alpha)=>DrawSurface(handle,pixels,width,height,alpha)!=0;
    public void Dispose(){if(handle!=0){CloseSurface(handle);handle=0;}}
}

/// <summary>Owns the native surface and decides when a failed one may be tried again.</summary>
sealed class NativeBackend(Func<nint,IFrameSurface?> open)
{
    public const double RetrySeconds=30;
    public const int Tries=3;
    IFrameSurface? surface;
    int failures;
    double retryAt;
    bool missing;
    public bool IsOpen=>surface!=null;
    public bool TryOpen(nint hwnd,double now){
        if(surface!=null)return true;
        if(missing||failures>=Tries||now<retryAt)return false;
        try{surface=open(hwnd);}
        catch(Exception e)when(e is DllNotFoundException or BadImageFormatException or EntryPointNotFoundException){missing=true;return false;}
        if(surface==null)Failed(now);
        return surface!=null;
    }
    public bool Present(int[] pixels,int width,int height,int alpha,double now){
        if(surface==null)return false;
        if(surface.Present(pixels,width,height,alpha)){failures=0;return true;}
        Close();Failed(now);
        return false;
    }
    void Failed(double now){failures++;retryAt=now+RetrySeconds;}
    /// <summary>A new request from the user earns a fresh attempt.</summary>
    public void Reset(){failures=0;retryAt=0;}
    public void Close(){surface?.Dispose();surface=null;}
}
