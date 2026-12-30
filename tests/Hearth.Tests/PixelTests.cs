using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using static Hearth.Tests;

namespace Hearth;

/// <summary>
/// Compares Yamada on the GPU with Yamada.Frame, the reference. Run: Hearth.Tests.exe pixels [output folder].
/// It needs HearthSurface.dll and a graphics device. It draws into the back buffer only, so nothing appears on the screen.
/// </summary>
static class PixelTests
{
    const int W=1280,H=720,N=736,Times=20;
    const double Share=.999;
    const int Near=2,Most=16;
    [DllImport("HearthSurface")]static extern nint OpenSurface(nint hwnd);
    [DllImport("HearthSurface")]static extern int LoadPortrait(nint surface,int[] cutout,int[] back,float[] waves);
    [DllImport("HearthSurface")]static extern int CaptureSurface(nint surface,int[]? pixels,float[]? frame,int alpha,int[] result);
    [DllImport("HearthSurface")]static extern void CloseSurface(nint surface);

    /// <summary>
    /// A made-up figure on white paper. It has a ragged outline, soft color, single dark lines, and a patch of noise,
    /// which is the hardest case for sampling. Half covers about half of the picture, full nearly all of it.
    /// </summary>
    public static void WritePortrait(string file,bool full){
        var random=new Random(7);
        var pixels=new int[N*N];
        for(int y=0;y<N;y++)for(int x=0;x<N;x++){
            double ragged=9*Math.Sin(x*.21)+7*Math.Sin(y*.17)+4*Math.Sin(y*.9);
            double rx=full?500:250,ry=full?560:360;
            double r=Math.Pow((x-400+ragged)/rx,2)+Math.Pow((y-430+ragged)/ry,2);
            if(r>1){pixels[y*N+x]=-1;continue;}
            int red=(int)(150+80*Math.Sin(x*.013)),green=(int)(100+70*Math.Cos(y*.017)),blue=(int)(90+60*Math.Sin((x+y)*.011));
            if((x+y/3)%23==0)red=green=blue=25;
            if(x is >300 and <420&&y is >330 and <430)(red,green,blue)=(random.Next(230),random.Next(230),random.Next(230));
            pixels[y*N+x]=unchecked((int)0xff000000)|red<<16|green<<8|blue;
        }
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        Save(file,pixels,N,N,PixelFormats.Bgr32);
    }
    static void Save(string file,int[] pixels,int w,int h,PixelFormat format){
        // PNG data under the fixed file name. Hearth looks at the content, not at the extension.
        var png=new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(BitmapSource.Create(w,h,96,96,format,null,pixels,w*4)));
        using var stream=File.Create(file);
        png.Save(stream);
    }

    readonly record struct Difference(double Near,int Most,double Mean,long Exact){
        public bool Good=>Near>=Share&&Most<=PixelTests.Most;
        public override string ToString()=>$"{Near:P4} within {PixelTests.Near}, max {Most}, mean {Mean:+0.0000;-0.0000}, exact {Exact/(double)(W*H*4):P2}";
    }
    static Difference Compare(int[] expected,int[] actual){
        long near=0,exact=0,sum=0;int most=0;
        for(int i=0;i<expected.Length;i++)for(int shift=0;shift<32;shift+=8){
            int d=(actual[i]>>shift&255)-(expected[i]>>shift&255);
            sum+=d;d=Math.Abs(d);
            if(d==0)exact++;
            if(d<=PixelTests.Near)near++;
            most=Math.Max(most,d);
        }
        long all=expected.Length*4L;
        return new(near/(double)all,most,sum/(double)all,exact);
    }

    public static void Run(string? output){
        if(output!=null)Directory.CreateDirectory(output);
        var log=new List<string>();
        using var window=new HwndSource(new HwndSourceParameters("Hearth pixel test"){WindowStyle=0,Width=W,Height=H,PositionX=-20000,PositionY=-20000});
        nint surface=OpenSurface(window.Handle);
        Check(surface!=0,"a graphics device is available");
        if(surface==0)return;
        try{
            foreach(bool full in new[]{false,true}){
                WritePortrait(Yamada.Source,full);
                var scene=new Yamada();
                string fixture=full?"full":"half";
                Check(LoadPortrait(surface,scene.Cutout,scene.Back,Yamada.Waves())!=0,$"{fixture}: the device accepts the scene",Marshal.GetLastPInvokeErrorMessage());
                // Common, wide and narrow windows.
                foreach(var (w,h) in new[]{(1280,720),(2560,1080),(900,1000)}){
                    Difference scenes=new(1,0,0,0),shown=scenes;
                    double sceneMean=0,shownMean=0;
                    int worst=0;
                    for(int i=0;i<Times;i++){
                        double time=i*10.0/Times+.037,aspect=w/(double)h;
                        var expected=(int[])scene.Frame(time,false,aspect).Clone();
                        var data=scene.FrameData(time,aspect);
                        var actual=new int[W*H];
                        // Before edge mask and opacity.
                        bool ok=CaptureSurface(surface,null,data,0,actual)!=0;
                        var plain=Compare(expected,actual);
                        if(plain.Most>scenes.Most&&output!=null){
                            worst=i;
                            Save(Path.Combine(output,$"{fixture}-{w}x{h}-cpu.png"),expected,W,H,PixelFormats.Bgr32);
                            Save(Path.Combine(output,$"{fixture}-{w}x{h}-gpu.png"),actual,W,H,PixelFormats.Bgr32);
                        }
                        // As the overlay shows it, at the opacity of 23% that Hearth starts with, then at 100%.
                        var composed=plain;
                        foreach(int alpha in new[]{-58,-256}){
                            var copied=new int[W*H];
                            ok&=CaptureSurface(surface,expected,null,alpha,copied)!=0&&CaptureSurface(surface,null,data,alpha,actual)!=0;
                            var d=Compare(copied,actual);
                            composed=alpha==-58?d:Worse(composed,d);
                        }
                        log.Add($"{fixture} {w}x{h} t={time:F3}  scene: {plain}  shown: {composed}");
                        if(!ok)plain=composed=new(0,255,0,0);
                        scenes=i==0?plain:Worse(scenes,plain);
                        shown=i==0?composed:Worse(shown,composed);
                        sceneMean+=plain.Mean/Times;shownMean+=composed.Mean/Times;
                    }
                    Check(scenes.Good,$"{fixture} {w}x{h}: scene",scenes);
                    Check(shown.Good,$"{fixture} {w}x{h}: with mask and opacity",shown);
                    Console.WriteLine($"      scene {scenes with{Mean=sceneMean}}\n      shown {shown with{Mean=shownMean}}");
                    log.Add($"{fixture} {w}x{h} worst  scene: {scenes with{Mean=sceneMean}}  shown: {shown with{Mean=shownMean}}  worst moment {worst}");
                }
                // The comparison has to notice a frame that is only one sixtieth of a second late.
                var late=new int[W*H];
                CaptureSurface(surface,null,scene.FrameData(3+1/60.0,W/(double)H),0,late);
                var off=Compare(scene.Frame(3,false,W/(double)H),late);
                Check(!off.Good,$"{fixture}: a late frame is noticed",off);
                log.Add($"{fixture} control, 1/60 s late: {off}");
            }
        }finally{
            CloseSurface(surface);
            if(output!=null)File.WriteAllLines(Path.Combine(output,"pixels.txt"),log);
        }
    }
    static Difference Worse(Difference a,Difference b)=>new(Math.Min(a.Near,b.Near),Math.Max(a.Most,b.Most),b.Mean,Math.Min(a.Exact,b.Exact));
}
