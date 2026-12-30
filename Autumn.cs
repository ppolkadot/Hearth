using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using static System.Math;

namespace Hearth;

sealed class Autumn:Artwork
{
    /// <summary>A picture that only this PC has. It is not part of any package.</summary>
    internal static readonly string Source=Path.Combine(Host.Data,"Autumn","courtyard.jpg");
    readonly Geometry maple=Geometry.Parse("M0 7 L-8 8 -6 5 -14 2 -11 1 -14 -6 -7 -3 -6 -7 -3 -3 -4 -11 -2 -10 0 -17 3 -9 5 -11 3 -3 7 -7 7 -3 14 -6 11 1 14 2 6 5 8 8 Z");
    readonly Pen stem=new(new SolidColorBrush(Color.FromArgb(185,102,44,12)),.95);
    readonly Pen vein=new(new SolidColorBrush(Color.FromArgb(155,255,185,71)),.64);
    // Four leaves below each other: plain color, and the alpha in the highest byte.
    const int Size=72;
    readonly int[] sprites=new int[4*Size*Size];
    internal override int[] Table=>sprites;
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
    // The list: the opacity, the number of bird pixels, the two suns, four numbers per bird pixel, then 16 per leaf.
    const int Suns=4,Birds=8,Leaves=Birds+4*MostBirds;
    /// <summary>Seven birds with two wings of up to 8 pixels. They are 96 pixels wide at most. Autumn.hlsl and Surface.cpp have the same number.</summary>
    internal const int MostBirds=96;
    internal const int LeafCount=64;
    public Autumn():base(Leaves+16*LeafCount){
        Brush[] colors=[Leaf("#FFB735","#AD360F"),Leaf("#F9641B","#8B1509"),Leaf("#F5B94C","#BD5414"),Leaf("#F84A13","#710F07")];
        for(int i=0;i<4;i++)Draw(Size,Size,dc=>{
            dc.PushTransform(new MatrixTransform(2,0,0,2,36,36));
            dc.DrawLine(stem,new Point(0,6),new Point(-1,14));
            dc.DrawGeometry(colors[i],null,maple);
            dc.DrawLine(vein,new Point(0,6),new Point(0,-13));
            dc.DrawLine(vein,new Point(0,6),new Point(-11,-4));
            dc.DrawLine(vein,new Point(0,6),new Point(11,-4));
            dc.Pop();
        }).CopyPixels(new(0,0,Size,Size),sprites,Size*4,i*Size*Size);
        for(int i=0;i<sprites.Length;i++){
            int c=sprites[i],alpha=(int)((uint)c>>24);
            if(alpha>0)sprites[i]=alpha<<24|((c>>16)&255)*255/alpha<<16|((c>>8)&255)*255/alpha<<8|(c&255)*255/alpha;
        }
        var rng=new Random(442);
        for(int i=0;i<LeafCount;i++){
            double z=rng.NextDouble();
            leaves.Add((rng.NextDouble(),rng.NextDouble(),.13+z*z*.93,rng.NextDouble()*Tau,z>.78?2:1));
        }
    }
    protected override int[] Open(){
        using var f=File.OpenRead(Source);
        var photo=new BitmapImage();
        photo.BeginInit();photo.CacheOption=BitmapCacheOption.OnLoad;photo.DecodePixelWidth=W;
        photo.StreamSource=f;photo.EndInit();photo.Freeze();
        double h=photo.PixelHeight*W/(double)photo.PixelWidth;
        var still=new int[W*H];
        Draw(W,H,dc=>dc.DrawImage(photo,new Rect(0,(H-h)*.35,W,h))).CopyPixels(still,W*4,0);
        return still;
    }
    double light;
    // A leaf is looked up at 44 bits behind the point, so that C# and the GPU find the same pixel of it.
    const long One=1L<<44;
    /// <summary>Splits a number for the GPU, which multiplies with 32 bits: 20 bits behind the point here, the other 24 further back.</summary>
    void Split(int at,int behind,double value){
        long whole=(long)Round(value*One);
        (Placed[at],Placed[at+behind])=((int)(whole>>24),(int)(whole&0xffffff));
    }
    long Join(int at,int behind)=>((long)Placed[at]<<24)+Placed[at+behind];
    internal override int Arrange(double seconds){
        double cycle=seconds/12%1,t=cycle*Tau;
        light=.59+.28*Cos(t);
        (Placed[Suns],Placed[Suns+1])=((int)(260+160*Sin(t)),(int)(750+130*Sin(t+.6)));
        (Placed[Suns+2],Placed[Suns+3])=(BitConverter.SingleToInt32Bits((float)(65*light)),BitConverter.SingleToInt32Bits((float)(115*light)));
        int birds=0;
        for(int i=0;i<7;i++){
            double x=-190+cycle*1420-i*24,y=81+18*Sin(t+i*.14)+Abs(i-3)*9;
            if(x<0||x>816)continue;
            double wing=4.8*Sin(t*34+i*2.17),span=6+i%3;
            for(int side=-1;side<=1;side+=2)for(int j=0;j<span;j++){
                double u=j/span;
                int xx=(int)x+side*j;
                if((uint)xx>=W)continue;
                double yy=y+u*wing-1.6*Sin(PI*u);
                int alpha=(int)(165*Min(1,(816-x)/90)),frac=(int)((yy-(int)yy)*alpha),at=Birds+4*birds++;
                // One pixel wide and two high.
                (Placed[at],Placed[at+1],Placed[at+2],Placed[at+3])=(xx,(int)yy,alpha-frac,frac);
            }
        }
        Placed[1]=birds;
        for(int n=0;n<LeafCount;n++){
            var l=leaves[n];
            double q=(l.y+cycle*l.speed)%1, p=l.phase;
            double sway=Sin(3*t+p)+.36*Sin(7*t+p);
            double x=((l.x+1-.34*q+.047*sway)%1)*1450-85;
            double y=-55+830*q+14*Cos(4*t+p);
            double roll=t*(3+n%3)+p,fold=.16+.84*Abs(Cos(roll));
            double angle=p+1.55*Sin(2*t+p)+.38*Sin(5*t+p);
            double a=Cos(angle)*l.size,b=Sin(angle)*l.size;
            double k=2/(l.size*l.size),fx=x-(int)x,fy=y-(int)y;
            // How much of the leaf's own alpha counts, with 48 bits behind the point.
            long cover=(long)Round((.67+.32*fold)*(1L<<48));
            int at=Leaves+16*n;
            (Placed[at],Placed[at+1])=((int)x,(int)y);
            // Radius, number of the picture, then the lower half of the cover.
            Placed[at+2]=(int)Ceiling(18*l.size)|n%4<<5|(int)(cover&0xffffff)<<7;
            Placed[at+3]=(int)(cover>>24);
            // One pixel to the right and one down, each as x and y in the picture of the leaf. Then the start.
            Split(at+4,4,a*k/fold);Split(at+5,4,-b*k);
            Split(at+6,4,b*k/fold);Split(at+7,4,a*k);
            Split(at+12,2,36-(fx*a+fy*b)*k/fold);Split(at+13,2,36-(fy*a-fx*b)*k);
        }
        return birds+LeafCount;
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
    protected override void Paint(int count){
        Sun(Placed[Suns],120,580,540,0xffc46b,65*light);
        Sun(Placed[Suns+1],515,290,88,0xffe9a3,115*light);
        for(int at=Birds;at<Birds+4*Placed[1];at+=4){
            int i=Placed[at+1]*W+Placed[at];
            Tint(i,0x303633,Placed[at+2]);Tint(i+W,0x303633,Placed[at+3]);
        }
        for(int at=Leaves;at<Leaves+16*LeafCount;at+=16){
            int x=Placed[at],y=Placed[at+1],form=Placed[at+2],radius=form&31,sprite=(form>>5&3)*Size*Size;
            long cover=((long)Placed[at+3]<<24)+(form>>7);
            long rightX=Join(at+4,4),rightY=Join(at+5,4),downX=Join(at+6,4),downY=Join(at+7,4),startX=Join(at+12,2),startY=Join(at+13,2);
            for(int j=Max(0,y-radius);j<=Min(H-1,y+radius);j++){
                for(int i=Max(0,x-radius);i<=Min(W-1,x+radius);i++){
                    int sx=(int)((startX+(i-x)*rightX+(j-y)*downX)/One);
                    int sy=(int)((startY+(i-x)*rightY+(j-y)*downY)/One);
                    if((uint)sx>=Size||(uint)sy>=Size)continue;
                    int c=sprites[sprite+sy*Size+sx],alpha=(int)((uint)c>>24);
                    if(alpha>0)Tint(j*W+i,c,(int)(alpha*cover>>48));
                }
            }
        }
    }
    public void Export(){
        using var output=Console.OpenStandardOutput();
        for(int i=0;i<360;i++)output.Write(MemoryMarshal.AsBytes(Frame(i/30d,false).AsSpan()));
    }
}
