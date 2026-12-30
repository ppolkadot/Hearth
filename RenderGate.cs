namespace Hearth;

internal readonly record struct ScreenRect(int Left,int Top,int Right,int Bottom);

internal static class RenderGate
{
    public static bool ShouldRender(bool targetAvailable,bool minimized,bool fullyCovered,int targetFps)
        =>ShouldRenderFrame(false,!minimized,targetAvailable,fullyCovered,targetFps);

    public static bool ShouldRenderFrame(bool previewVisible,bool overlayVisible,bool targetAvailable,bool fullyCovered,int targetFps)
        =>targetFps>0&&(previewVisible||(overlayVisible&&targetAvailable&&!fullyCovered));

    /// <summary>How often to look at the Codex window: smooth while it can move on screen, slow while nothing can show.</summary>
    public static int PollMilliseconds(bool known,bool available,bool fullyCovered)
        =>available&&!fullyCovered?30:known&&!available?100:250;

    public static ScreenRect ClientRectToScreen(int screenLeft,int screenTop,int clientWidth,int clientHeight)
        =>new(screenLeft,screenTop,screenLeft+clientWidth,screenTop+clientHeight);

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
        Check(ShouldRenderFrame(true,false,false,false,120),"preview renders without overlay");
        Check(ShouldRenderFrame(true,true,false,true,120),"preview survives covered overlay");
        Check(ShouldRenderFrame(false,true,true,false,120),"visible unfocused overlay renders");
        Check(!ShouldRenderFrame(false,false,true,false,120),"no preview or overlay pauses");
        Check(!ShouldRenderFrame(false,true,true,true,120),"covered overlay pauses");
        Check(PollMilliseconds(true,true,false)==30,"visible target is followed closely");
        Check(PollMilliseconds(true,false,false)==100,"minimized target returns quickly");
        Check(PollMilliseconds(true,true,true)==250,"covered target polls slowly");
        Check(PollMilliseconds(false,false,false)==250,"missing target polls slowly");
        Check(ClientRectToScreen(1920,250,300,300)==new ScreenRect(1920,250,2220,550),"nonzero client origin becomes absolute edges");
        Check(ClientRectToScreen(-1600,-900,700,600)==new ScreenRect(-1600,-900,-900,-300),"negative client origin becomes absolute edges");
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

/// <summary>Lets at most this many requests per second through, as evenly as the frame clock allows.</summary>
internal sealed class RateLimit(double perSecond)
{
    double due;
    public bool Allows(double now){
        if(now<due)return false;
        // Counting from the due time keeps the average right. A late request is let through at once and moves the count,
        // and the one after it is not dropped for coming on time again.
        due=Math.Max(due+1/perSecond,now);
        return true;
    }
    public void Reset()=>due=0;
}
