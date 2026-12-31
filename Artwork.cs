using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Hearth;

/// <summary>What Noel and Autumn have in common: a picture that only this PC has, and a list of what moves over it. C# and the GPU draw from the same list.</summary>
abstract class Artwork
{
    protected const int W=1280,H=720;
    WriteableBitmap? image;
    public WriteableBitmap Image=>image??=new(W,H,96,96,PixelFormats.Pbgra32,null);
    internal void DropImage()=>image=null;
    int[]? still;
    // Made on first use: while the GPU draws, nobody needs it.
    protected int[] pixels=[];
    protected Artwork(int numbers){Placed=new int[numbers];still=Open();}
    protected abstract int[] Open();
    /// <summary>What Open can throw when the file is missing, damaged or another picture.</summary>
    internal static bool Unreadable(Exception e)=>e is IOException or UnauthorizedAccessException or InvalidDataException or NotSupportedException
        or FormatException or ArgumentException or OverflowException or COMException;
    /// <summary>The picture without its lights. After Rest it is read from the file again.</summary>
    internal int[] Still{
        get{
            if(still!=null)return still;
            try{return still=Open();}
            catch(Exception e)when(Unreadable(e)){
                // Someone removed or replaced the file while Hearth ran. The lights go on over black.
                still=new int[W*H];
                Array.Fill(still,unchecked((int)0xff000000));
                return still;
            }
        }
    }
    /// <summary>While the GPU does everything, nobody needs the picture and the finished frame here. They take 7 MB, and both can be made again.</summary>
    /// <returns>True when there was something to give up.</returns>
    internal bool Rest(){bool had=!Rests;still=null;pixels=[];return had;}
    internal bool Rests=>still==null&&pixels.Length==0;
    /// <summary>Shapes that stay the same: the light stamps of Noel, the leaves of Autumn.</summary>
    internal abstract int[] Table{get;}
    /// <summary>The numbers of one moment, in the order of the constant buffer in Noel.hlsl or Autumn.hlsl. The first one is free for the opacity.</summary>
    internal readonly int[] Placed;
    /// <summary>Fills Placed for this moment and returns how many small parts it has.</summary>
    internal abstract int Arrange(double time);
    /// <summary>Draws the list into pixels. The GPU version has to do the same steps.</summary>
    protected abstract void Paint(int count);
    public int[] Frame(double time,bool preview=true){
        if(pixels.Length==0)pixels=new int[W*H];
        Still.CopyTo(pixels,0);
        Paint(Arrange(time));
        if(preview)Image.WritePixels(new(0,0,W,H),pixels,W*4,0);
        return pixels;
    }
}
