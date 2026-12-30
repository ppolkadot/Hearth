using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using static Hearth.Tests;

namespace Hearth;

sealed class FakeSurface:IFrameSurface
{
    public bool Fails;
    public int Frames,Width,Height,Alpha,Closed;
    public bool Present(int[] pixels,int width,int height,int alpha){
        if(Fails)return false;
        Frames++;Width=width;Height=height;Alpha=alpha;
        return true;
    }
    public void Dispose()=>Closed++;
}

static class UnitTests
{
    public static void Run(string root){
        // test_control.py checks the same value, so both sides agree on the private names.
        Check(Host.Suffix(@"C:\Hearth Test")==".ab4f9f29cdde",@"suffix for C:\Hearth Test",Host.Suffix(@"C:\Hearth Test"));
        RenderGate.Verify();
        SavedSettings(Path.Combine(root,"settings-test"));
        Backend();
        PauseReasons();
        Flattening();
    }

    static void SavedSettings(string folder){
        Check(Settings.Load(folder)==null,"no settings file means defaults");
        new Settings(2,33,90,true,true).Save(folder);
        Check(Settings.Load(folder)==new Settings(2,33,90,true,true),"settings survive a restart");
        Check(File.ReadAllLines(Path.Combine(folder,"settings.txt")) is ["2","33","90"],"settings.txt keeps the three lines of 0.2.0");
        Check(Directory.GetFiles(folder,"*.tmp").Length==0,"no temporary settings files remain");
        new Settings(2,33,90,false,true).Save(folder);
        Check(Settings.Load(folder) is {AlwaysMove:false,Adjusted:true},"motion override can be removed");
        Check(!new Settings(2,27,120,false,true).Untouched&&new Settings(2,27,120,false,false).Untouched,"chosen values count even when they equal the defaults");
        File.WriteAllText(Path.Combine(folder,"settings.txt"),"1\n99\n500\n");
        Check(Settings.Load(folder)==new Settings(1,40,120,false,true),"saved values are limited to the slider range");
        File.WriteAllText(Path.Combine(folder,"settings.txt"),"1\n");
        Check(Settings.Load(folder)==null,"damaged settings are ignored");
    }

    static void Backend(){
        var surface=new FakeSurface();
        int opened=0;
        var backend=new NativeBackend(_=>{opened++;return surface;});
        Check(backend.TryOpen(1,0)&&backend.Present([],1,1,1,0),"native surface opens and draws");
        surface.Fails=true;
        Check(!backend.Present([],1,1,1,10)&&!backend.IsOpen&&surface.Closed==1,"failed native frame closes the surface");
        Check(!backend.TryOpen(1,39)&&opened==1,"no retry before 30 seconds");
        Check(backend.TryOpen(1,40)&&opened==2,"one retry after 30 seconds");
        backend.Present([],1,1,1,40);backend.TryOpen(1,70);backend.Present([],1,1,1,70);
        Check(!backend.TryOpen(1,1000)&&opened==3,"retries end after three failures");
        backend.Reset();surface.Fails=false;
        Check(backend.TryOpen(1,1000)&&backend.Present([],1,1,1,1000),"a new request tries again");
        int missing=0;
        var none=new NativeBackend(_=>{missing++;throw new DllNotFoundException();});
        none.TryOpen(1,0);none.Reset();none.TryOpen(1,100);
        Check(missing==1&&!none.IsOpen,"a missing library is not searched again");
    }

    static void PauseReasons(){
        Check(Pauses.Reason(false,false,false,false,false)==null,"nothing pauses by default");
        Check(Pauses.Reason(false,false,true,false,false)=="battery-saver"&&Pauses.Reason(false,false,true,true,true)==null,"battery saver can be overridden");
        Check(Pauses.Reason(false,false,false,true,false)=="reduced-motion","reduced motion pauses");
        Check(Pauses.Reason(true,true,false,false,true)=="locked"&&Pauses.Reason(false,true,false,false,true)=="display-off","lock and dark display always pause");
        using(var real=new Pauses(true))Check(real.Start(),"Windows accepts both power notifications");
        using var pauses=new Pauses(false);
        int changes=0;
        pauses.Changed+=()=>changes++;
        pauses.OnSession(SessionSwitchReason.SessionLock);
        bool locked=pauses.Locked;
        pauses.OnSession(SessionSwitchReason.SessionUnlock);
        Check(locked&&!pauses.Locked&&changes==2,"session lock and unlock are reported",changes);
    }

    static void Flattening(){
        // Empty, half-transparent white, opaque red.
        var pixels=new[]{0,unchecked((int)0x80808080),unchecked((int)0xffff0000)};
        var flat=MainWindow.Flatten(BitmapSource.Create(3,1,96,96,PixelFormats.Pbgra32,null,pixels,12),0x101C2B);
        var result=new int[3];
        flat.CopyPixels(result,12,0);
        Check(flat.Format==PixelFormats.Bgr32&&(result[0]&0xffffff)==0x101C2B&&(result[1]&0xffffff)==0x888E95&&(result[2]&0xffffff)==0xff0000,
            "transparent preview is placed on the Yukimi color",string.Join(" ",result.Select(v=>v.ToString("X8"))));
    }
}
