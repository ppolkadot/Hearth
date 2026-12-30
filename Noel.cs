using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using static System.Math;

namespace Hearth;

sealed class Noel:Artwork
{
    /// <summary>A picture that only this PC has. It is not part of any package.</summary>
    internal static readonly string Source=Path.Combine(Host.Data,"Noel","room.png");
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
    // Four sizes of light. The table has one quarter of each, below each other, because light is the same on all sides.
    const int Quarter=109;
    static readonly int[] radii=[3,10,33,108],first=[0,4,15,49];
    readonly int[] stamps=new int[Quarter*158];
    internal override int[] Table=>stamps;
    // The list: the opacity, the light of the television by row, the light of five rays by distance, then four numbers per light.
    const int Rows=4,Rays=48,Lights=68,TvTop=331,TvRows=167,RayLength=13;
    /// <summary>184 round lights and two directions for five rays at most. Noel.hlsl and Surface.cpp have the same number.</summary>
    internal const int MostLights=200;
    int count;
    public Noel():base(Lights+4*MostLights){
        for(int k=0;k<4;k++){
            int r=radii[k];
            for(int y=0;y<=r;y++)for(int x=0;x<=r;x++){
                double d=(x*x+y*y)/(double)(r*r);
                if(d<1)stamps[(first[k]+y)*Quarter+x]=(int)(255*Pow(1-d,3));
            }
        }
        for(int i=0;i<78;i++)motes.Add((rng.NextDouble(),rng.NextDouble(),rng.NextDouble()*Tau,1+rng.Next(2)));
    }
    protected override int[] Open(){
        using var f=File.OpenRead(Source);
        var src=BitmapFrame.Create(f,BitmapCreateOptions.PreservePixelFormat,BitmapCacheOption.OnLoad);
        if(src.PixelWidth!=1920||src.PixelHeight!=1080)throw new InvalidDataException("Noel requires the 1920x1080 room.");
        var scaled=new TransformedBitmap(src,new ScaleTransform(2d/3,2d/3));
        var still=new int[W*H];
        new FormatConvertedBitmap(scaled,PixelFormats.Pbgra32,null,0).CopyPixels(still,W*4,0);
        return still;
    }
    void Place(int x,int y,int kind,int value){
        int at=Lights+count++*4;
        (Placed[at],Placed[at+1],Placed[at+2],Placed[at+3])=(x,y,kind,value);
    }
    void Glow(double x,double y,int k,int rgb,double strength){
        int r=(int)((rgb>>16)*strength),g=(int)(((rgb>>8)&255)*strength),b=(int)((rgb&255)*strength);
        if((r|g|b)!=0)Place((int)Round(x/1.5),(int)Round(y/1.5),k,r<<16|g<<8|b);
    }
    internal override int Arrange(double time){
        double t=time*Tau/8;
        count=0;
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
        var bytes=MemoryMarshal.AsBytes(Placed.AsSpan());
        for(int j=0;j<5;j++){
            double a=j*Tau/5-PI/2;
            double shine=Pow(.5+.5*Cos(3*t-j*Tau/5),12);
            double x=1094+41*Cos(a),y=128+41*Sin(a);
            Glow(x,y,1,0xffefbf,shine);
            for(int d=0;d<RayLength;d++)bytes[(Rays+j*4)*4+d]=(byte)(int)(160*shine*Pow(1-d/13d,2));
            // Kind 4 lies, kind 5 stands. The brightest point is in the middle, so a dark one means that there is no ray.
            if(bytes[(Rays+j*4)*4]!=0)for(int kind=4;kind<6;kind++)Place((int)(x/1.5),(int)(y/1.5),kind,j);
        }
        Glow(351,302,3,0xffcf78,.085+.035*Sin(t));
        Glow(1479,508,3,0xffb060,.10+.055*Sin(t+.8));
        double tv=.5+.24*Sin(5*t)+.17*Sin(9*t)+.09*Sin(19*t);
        Glow(1695,635,3,0x549aff,.06+.18*tv);
        for(int row=0;row<TvRows;row++){
            double band=((TvTop+row)/181d+2-2*time/8%1)%1;
            bytes[Rows*4+row]=(byte)(int)(tv*24+14*Exp(-220*Pow(band-.5,2)));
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
        return count;
    }
    void Add(int i,int r,int g,int b){
        int v=pixels[i];
        r=Min(255,((v>>16)&255)+r);g=Min(255,((v>>8)&255)+g);b=Min(255,(v&255)+b);
        // Light also shows where the artwork is clear. Solid artwork stays solid.
        int a=Max(v>>24&255,Max(r,Max(g,b)));
        pixels[i]=a<<24|r<<16|g<<8|b;
    }
    protected override void Paint(int count){
        var bytes=MemoryMarshal.AsBytes(Placed.AsSpan());
        for(int x=1091;x<1236;x++){
            double u=(x-1091)/145d;
            for(int y=(int)(331+12*u);y<461+37*u;y++){
                int v=bytes[Rows*4+y-TvTop];
                Add(y*W+x,v/3,v/2,v);
            }
        }
        for(int at=Lights;at<Lights+4*count;at+=4){
            int x=Placed[at],y=Placed[at+1],kind=Placed[at+2],value=Placed[at+3];
            if(kind>3){
                for(int d=1-RayLength;d<RayLength;d++){
                    int w=bytes[(Rays+value*4)*4+Abs(d)];
                    Add(y*W+x+(kind==4?d:d*W),w,w,w/2);
                }
                continue;
            }
            int radius=radii[kind],r=value>>16,g=value>>8&255,b=value&255;
            for(int j=Max(-radius,26-y);j<=Min(radius,692-y);j++){
                int row=(first[kind]+Abs(j))*Quarter,middle=(y+j)*W+x;
                for(int i=-radius;i<=radius;i++){
                    int a=stamps[row+Abs(i)];
                    if(a>0)Add(middle+i,r*a>>8,g*a>>8,b*a>>8);
                }
            }
        }
    }
    public void Export(){
        using var output=Console.OpenStandardOutput();
        for(int i=0;i<240;i++)output.Write(MemoryMarshal.AsBytes(Frame(i/30d,false).AsSpan()));
    }
}
