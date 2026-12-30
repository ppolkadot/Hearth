using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using static System.Math;

namespace Hearth;

sealed class Noel
{
    const int W=1280,H=720;
    /// <summary>A picture that only this PC has. It is not part of any package.</summary>
    internal static readonly string Source=Path.Combine(Host.Data,"Noel","room.png");
    WriteableBitmap? image;
    public WriteableBitmap Image=>image??=new(W,H,96,96,PixelFormats.Pbgra32,null);
    readonly int[] still=new int[W*H],frame=new int[W*H];
    readonly List<(int index,int amount)>[] stamps=new List<(int,int)>[4];
    readonly Random rng=new(2011);
    readonly List<(double x,double y,double phase,int speed)> motes=new();
    static readonly (int x,int y,int rgb)[] bulbs=[
        (1042,228,0xff2213),(1123,202,0xff3816),(1092,246,0x36ff45),(1053,291,0x338cff),
        (984,346,0x52ff47),(1069,353,0xff3317),(1173,322,0x5bff33),(1140,359,0xff3621),
        (1196,366,0xffb74a),(1028,370,0x397bff),(991,398,0xffb743),(1114,428,0xffaa28),
        (1184,418,0x418aff),(1209,458,0x54ff39),(1069,461,0x376eff),(950,471,0x387aff),
        (1120,478,0x62ff36),(1188,499,0xff3815),(1257,492,0xffac30),(1278,530,0x54ff43),
        (996,535,0x54ff28),(972,568,0xffa939),(1193,560,0xffaa28),(1115,573,0xff3717),
        (1049,627,0x377eff),(983,646,0xff3412),(1134,652,0xffbb42),(1058,675,0x4dff21),
        (918,677,0x4582ff),(1038,725,0xff3313),(1176,710,0xffb33e),(1108,716,0x3573ff)];
    public Noel(){
        using var f=File.OpenRead(Source);
        var src=BitmapFrame.Create(f,BitmapCreateOptions.PreservePixelFormat,BitmapCacheOption.OnLoad);
        if(src.PixelWidth!=1920||src.PixelHeight!=1080)throw new InvalidDataException("Noel requires the 1920x1080 room.");
        var scaled=new TransformedBitmap(src,new ScaleTransform(2d/3,2d/3));
        new FormatConvertedBitmap(scaled,PixelFormats.Pbgra32,null,0).CopyPixels(still,W*4,0);
        int[] radii=[3,10,33,108];
        for(int k=0;k<4;k++){
            int r=radii[k];var stamp=stamps[k]=new();
            for(int y=-r;y<=r;y++)for(int x=-r;x<=r;x++){
                double d=(x*x+y*y)/(double)(r*r);
                if(d>=1)continue;
                int w=(int)(255*Pow(1-d,3));
                if(w>0)stamp.Add((y*W+x,w));
            }
        }
        for(int i=0;i<78;i++)motes.Add((rng.NextDouble(),rng.NextDouble(),rng.NextDouble()*Tau,1+rng.Next(2)));
    }
    void Add(int i,int r,int g,int b){
        int v=frame[i];
        r=Min(255,((v>>16)&255)+r);g=Min(255,((v>>8)&255)+g);b=Min(255,(v&255)+b);
        // Light also shows where the artwork is clear. Solid artwork stays solid.
        int a=Max(v>>24&255,Max(r,Max(g,b)));
        frame[i]=a<<24|r<<16|g<<8|b;
    }
    void Glow(double x,double y,int k,int rgb,double strength){
        int center=(int)Round(y/1.5)*W+(int)Round(x/1.5);
        int r=(int)((rgb>>16)*strength),g=(int)(((rgb>>8)&255)*strength),b=(int)((rgb&255)*strength);
        foreach(var (offset,a) in stamps[k]){
            int i=center+offset;
            if((uint)i>=frame.Length||i/W<26||i/W>692)continue;
            Add(i,r*a>>8,g*a>>8,b*a>>8);
        }
    }
    public int[] Frame(double time,bool preview=true){
        double t=time*Tau/8;
        Array.Copy(still,frame,still.Length);
        int n=0;
        foreach(var (x,y,c) in bulbs){
            double pulse=Pow(.5+.5*Cos(t*(2+n%3)+n*2.4),2);
            Glow(x,y,2,c,.04+.34*pulse);
            Glow(x,y,1,c,.08+.62*pulse);
            Glow(x,y,0,0xfff4c8,.16+.76*pulse);
            n++;
        }
        double star=.5+.5*Sin(2*t);
        Glow(1094,128,3,0xffac3a,.12+.18*star);
        Glow(1094,128,2,0xffe89a,.22+.38*star);
        for(int j=0;j<5;j++){
            double a=j*Tau/5-PI/2;
            double shine=Pow(.5+.5*Cos(3*t-j*Tau/5),12);
            double x=1094+41*Cos(a),y=128+41*Sin(a);
            Glow(x,y,1,0xffefbf,shine);
            for(int d=-12;d<=12;d++){
                int w=(int)(160*shine*Pow(1-Abs(d)/13d,2));
                int i=(int)(y/1.5)*W+(int)(x/1.5);
                Add(i+d,w,w,w/2);Add(i+d*W,w,w,w/2);
            }
        }
        Glow(351,302,3,0xffcf78,.085+.035*Sin(t));
        Glow(1479,508,3,0xffb060,.10+.055*Sin(t+.8));
        double tv=.5+.24*Sin(5*t)+.17*Sin(9*t)+.09*Sin(19*t);
        Glow(1695,635,3,0x549aff,.06+.18*tv);
        for(int x=1091;x<1236;x++){
            double u=(x-1091)/145d;
            for(int y=(int)(331+12*u);y<461+37*u;y++){
                double band=(y/181d+2-2*time/8%1)%1;
                int v=(int)(tv*24+14*Exp(-220*Pow(band-.5,2)));
                Add(y*W+x,v/3,v/2,v);
            }
        }
        int jx=0;
        foreach(var m in motes){
            double q=(m.y+time/8*m.speed)%1;
            if(jx++<42){
                double x=211+60*m.x+4*Sin(t+m.phase),y=336+130*q;
                if(x<213||x>270||Abs(x-241)<4||Abs(y-360)<4||Abs(y-383)<4||Abs(y-411)<5||Abs(y-441)<4)continue;
                Glow(x,y,0,0xbcdcff,.44*Sin(PI*q));
            }else{
                double x=(jx%2==0?350:1110)+335*(m.x-.5)+19*Sin(t+m.phase);
                Glow(x,740-530*q,0,0xffdf98,.37*Sin(PI*q)*(.6+.4*Sin(3*t+m.phase)));
            }
        }
        if(preview)Image.WritePixels(new(0,0,W,H),frame,W*4,0);
        return frame;
    }
    public void Export(){
        using var output=Console.OpenStandardOutput();
        for(int i=0;i<240;i++)output.Write(System.Runtime.InteropServices.MemoryMarshal.AsBytes(Frame(i/30d,false).AsSpan()));
    }
}
