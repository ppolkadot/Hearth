using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using static System.Math;

namespace Hearth;

sealed class Autumn
{
    const int W=1280,H=720;
    /// <summary>A picture that only this PC has. It is not part of any package.</summary>
    internal static readonly string Source=Path.Combine(Host.Data,"Autumn","courtyard.jpg");
    WriteableBitmap? image;
    public WriteableBitmap Image=>image??=new(W,H,96,96,PixelFormats.Pbgra32,null);
    readonly int[] pixels=new int[W*H];
    readonly Geometry maple=Geometry.Parse("M0 7 L-8 8 -6 5 -14 2 -11 1 -14 -6 -7 -3 -6 -7 -3 -3 -4 -11 -2 -10 0 -17 3 -9 5 -11 3 -3 7 -7 7 -3 14 -6 11 1 14 2 6 5 8 8 Z");
    readonly Pen stem=new(new SolidColorBrush(Color.FromArgb(185,102,44,12)),.95);
    readonly Pen vein=new(new SolidColorBrush(Color.FromArgb(155,255,185,71)),.64);
    readonly int[][] sprites=new int[4][];
    readonly int[] background=new int[W*H];
    static BitmapSource Draw(int w,int h,Action<DrawingContext> draw){
        var v=new DrawingVisual();
        using(var dc=v.RenderOpen())draw(dc);
        var bitmap=new RenderTargetBitmap(w,h,96,96,PixelFormats.Pbgra32);
        bitmap.Render(v);
        var cached=new WriteableBitmap(bitmap);
        cached.Freeze();
        return cached;
    }
    readonly List<(double x,double y,double size,double phase,int speed)> leaves=new();
    static Brush Leaf(string a,string b){
        var brush=new LinearGradientBrush((Color)ColorConverter.ConvertFromString(a),(Color)ColorConverter.ConvertFromString(b),64);
        brush.Freeze();return brush;
    }
    public Autumn(){
        using var f=File.OpenRead(Source);
        var photo=new BitmapImage();
        photo.BeginInit();photo.CacheOption=BitmapCacheOption.OnLoad;photo.DecodePixelWidth=W;
        photo.StreamSource=f;photo.EndInit();photo.Freeze();
        Brush[] colors=[Leaf("#FFB735","#AD360F"),Leaf("#F9641B","#8B1509"),Leaf("#F5B94C","#BD5414"),Leaf("#F84A13","#710F07")];
        double h=photo.PixelHeight*W/(double)photo.PixelWidth;
        Draw(W,H,dc=>dc.DrawImage(photo,new Rect(0,(H-h)*.35,W,h))).CopyPixels(background,W*4,0);
        for(int i=0;i<4;i++){
            sprites[i]=new int[72*72];
            Draw(72,72,dc=>{
                dc.PushTransform(new MatrixTransform(2,0,0,2,36,36));
                dc.DrawLine(stem,new Point(0,6),new Point(-1,14));
                dc.DrawGeometry(colors[i],null,maple);
                dc.DrawLine(vein,new Point(0,6),new Point(0,-13));
                dc.DrawLine(vein,new Point(0,6),new Point(-11,-4));
                dc.DrawLine(vein,new Point(0,6),new Point(11,-4));
                dc.Pop();
            }).CopyPixels(sprites[i],72*4,0);
        }
        var rng=new Random(442);
        for(int i=0;i<64;i++){
            double z=rng.NextDouble();
            leaves.Add((rng.NextDouble(),rng.NextDouble(),.13+z*z*.93,rng.NextDouble()*Tau,z>.78?2:1));
        }
    }
    void Tint(int idx,int c,int alpha){
        int a=256-alpha,v=pixels[idx];
        pixels[idx]=unchecked((int)0xff000000)|((((v&0xff00ff)*a+(c&0xff00ff)*alpha)>>8)&0xff00ff)
            |((((v&0xff00)*a+(c&0xff00)*alpha)>>8)&0xff00);
    }
    void Sun(int x,int y,int rx,int ry,int color,double light){
        for(int j=Max(0,y-ry);j<Min(H,y+ry);j++){
            double dy=(j-y)/(double)ry;
            for(int i=Max(0,x-rx);i<Min(W,x+rx);i++){
                double dx=(i-x)/(double)rx;
                double d=1-dx*dx-dy*dy;
                if(d>0)Tint(j*W+i,color,(int)(light*d*d));
            }
        }
    }
    public int[] Frame(double seconds,bool preview=true){
        double cycle=seconds/12%1,t=cycle*Tau;
        Array.Copy(background,pixels,pixels.Length);
        double light=.59+.28*Cos(t);
        Sun((int)(260+160*Sin(t)),120,580,540,0xffc46b,65*light);
        Sun((int)(750+130*Sin(t+.6)),515,290,88,0xffe9a3,115*light);
            for(int i=0;i<7;i++){
                double x=-190+cycle*1420-i*24,y=81+18*Sin(t+i*.14)+Abs(i-3)*9;
                if(x<0||x>816)continue;
                double wing=4.8*Sin(t*34+i*2.17),span=6+i%3;
                for(int side=-1;side<=1;side+=2)for(int j=0;j<span;j++){
                    double u=j/span;
                    int xx=(int)x+side*j;
                    if((uint)xx>=W)continue;
                    double yy=y+u*wing-1.6*Sin(PI*u);
                    int i0=(int)yy*W+xx,alpha=(int)(165*Min(1,(816-x)/90));
                    int frac=(int)((yy-(int)yy)*alpha);
                    Tint(i0,0x303633,alpha-frac);Tint(i0+W,0x303633,frac);
                }
            }
            int n=0;
            foreach(var l in leaves){
                double q=(l.y+cycle*l.speed)%1, p=l.phase;
                double sway=Sin(3*t+p)+.36*Sin(7*t+p);
                double x=((l.x+1-.34*q+.047*sway)%1)*1450-85;
                double y=-55+830*q+14*Cos(4*t+p);
                double roll=t*(3+n%3)+p,fold=.16+.84*Abs(Cos(roll));
                double angle=p+1.55*Sin(2*t+p)+.38*Sin(5*t+p);
                double a=Cos(angle)*l.size,b=Sin(angle)*l.size;
                int[] sprite=sprites[n++%4];
                int radius=(int)Ceiling(18*l.size);
                double k=2/(l.size*l.size);
                for(int j=Max(0,(int)y-radius);j<=Min(H-1,(int)y+radius);j++){
                    for(int i=Max(0,(int)x-radius);i<=Min(W-1,(int)x+radius);i++){
                        int sx=(int)(36+((i-x)*a+(j-y)*b)*k/fold);
                        int sy=(int)(36+((j-y)*a-(i-x)*b)*k);
                        if((uint)sx>=72||(uint)sy>=72)continue;
                        int c=sprite[sy*72+sx],alpha=(int)((uint)c>>24);
                        if(alpha==0)continue;
                        int color=(((c>>16)&255)*255/alpha<<16)|(((c>>8)&255)*255/alpha<<8)|((c&255)*255/alpha);
                        Tint(j*W+i,color,(int)(alpha*(.67+.32*fold)));
                    }
                }
            }
        if(preview)Image.WritePixels(new(0,0,W,H),pixels,W*4,0);
        return pixels;
    }
    public void Export(){
        using var output=Console.OpenStandardOutput();
        for(int i=0;i<360;i++)output.Write(System.Runtime.InteropServices.MemoryMarshal.AsBytes(Frame(i/30d,false).AsSpan()));
    }
}
