namespace Hearth;

internal readonly record struct ScreenRect(int Left,int Top,int Right,int Bottom);

internal static class RenderGate
{
    public static bool ShouldRender(bool targetAvailable,bool minimized,bool fullyCovered,int targetFps)
        =>targetAvailable&&!minimized&&!fullyCovered&&targetFps>0;

    public static bool IsFullyCovered(ScreenRect target,IReadOnlyList<ScreenRect> covers){
        if(target.Right<=target.Left||target.Bottom<=target.Top)return false;
        var clipped=new List<ScreenRect>();
        var xs=new SortedSet<int>{target.Left,target.Right};
        foreach(var cover in covers){
            int left=Math.Max(target.Left,cover.Left),right=Math.Min(target.Right,cover.Right);
            int top=Math.Max(target.Top,cover.Top),bottom=Math.Min(target.Bottom,cover.Bottom);
            if(right<=left||bottom<=top)continue;
            clipped.Add(new(left,top,right,bottom));
            xs.Add(left);xs.Add(right);
        }
        var edges=xs.ToArray();
        for(int i=0;i<edges.Length-1;i++){
            int left=edges[i],right=edges[i+1],coveredTo=target.Top;
            foreach(var cover in clipped.Where(v=>v.Left<=left&&v.Right>=right).OrderBy(v=>v.Top)){
                if(cover.Top>coveredTo)break;
                if(cover.Bottom>coveredTo)coveredTo=cover.Bottom;
                if(coveredTo>=target.Bottom)break;
            }
            if(coveredTo<target.Bottom)return false;
        }
        return edges.Length>1;
    }

    public static void Verify(){
        static void Check(bool value,string label){if(!value)throw new InvalidOperationException("Render gate failed: "+label);}
        Check(ShouldRender(true,false,false,120),"visible unfocused target renders");
        Check(!ShouldRender(true,false,true,120),"covered target pauses");
        Check(!ShouldRender(false,true,false,120),"minimized target pauses");
        Check(!ShouldRender(false,false,false,120),"missing target pauses");
        Check(!ShouldRender(true,false,false,0),"zero FPS pauses");
        Check(IsFullyCovered(new(-1600,-900,-900,-300),[new(-1600,-900,-900,-300)]),"negative display origin");
        Check(!IsFullyCovered(new(1920,250,2220,550),[new(1920,250,2219,550)]),"offset display partially visible");
        var target=new ScreenRect(0,0,100,100);
        Check(IsFullyCovered(target,[new(0,0,100,100)]),"single full cover");
        Check(IsFullyCovered(target,[new(0,0,50,100),new(50,0,100,100)]),"adjacent covers");
        Check(IsFullyCovered(target,[new(0,0,100,45),new(0,45,100,100)]),"stacked covers");
        Check(!IsFullyCovered(target,[new(0,0,49,100),new(50,0,100,100)]),"one pixel gap");
        Check(IsFullyCovered(target,[new(-20,-20,120,120)]),"clipped full cover is full");
        Check(!IsFullyCovered(target,[new(100,0,200,100)]),"edge-only overlap");
    }
}
