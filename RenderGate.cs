namespace Hearth;

internal readonly record struct ScreenRect(int Left,int Top,int Right,int Bottom);

/// <summary>What decides which window of Codex gets the overlay.</summary>
internal readonly record struct CodexWindow(nint Handle,bool Topmost,long Area);

internal static class RenderGate
{
    public static bool ShouldRender(bool targetAvailable,bool minimized,bool fullyCovered,int targetFps)
        =>ShouldRenderFrame(false,!minimized,targetAvailable,fullyCovered,targetFps);

    public static bool ShouldRenderFrame(bool previewVisible,bool overlayVisible,bool targetAvailable,bool fullyCovered,int targetFps)
        =>targetFps>0&&(previewVisible||(overlayVisible&&targetAvailable&&!fullyCovered));

    /// <summary>How often to look at the Codex window: often while something happens, slow while nothing can show.</summary>
    /// <param name="settled">Nothing happened lately.</param>
    /// <param name="events">Windows reports when that ends, see WindowEvents.</param>
    public static int PollMilliseconds(bool visible,bool settled,bool events)
        =>!settled||visible&&!events?30:visible||!events?100:250;

    /// <summary>
    /// Codex can open a chat in a window of its own. Windows cannot tell it from the main one, except that it is smaller or pinned on top.
    /// Two windows of about the same size are both main windows.
    /// </summary>
    public static bool IsSide(CodexWindow window,CodexWindow main)
        =>window.Area*4<main.Area*3||window.Topmost&&!main.Topmost&&window.Area*3<=main.Area*4;

    /// <param name="windows">From front to back.</param>
    /// <returns>The front main window, 0 without any.</returns>
    public static nint MainWindow(IReadOnlyList<CodexWindow> windows)
        =>windows.FirstOrDefault(w=>!windows.Any(other=>IsSide(w,other))).Handle;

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
        Check(PollMilliseconds(true,false,true)==30&&PollMilliseconds(false,false,true)==30,"a change is followed closely");
        Check(PollMilliseconds(true,true,true)==100,"visible target at rest needs few looks");
        Check(PollMilliseconds(false,true,true)==250,"covered, minimized or missing target polls slowly");
        Check(PollMilliseconds(true,true,false)==30&&PollMilliseconds(false,true,false)==100,"without events, Hearth has to look by itself");
        CodexWindow main=new(1,false,1280*820),chat=new(2,false,960*720),pinned=new(3,true,1280*820),second=new(4,false,1100*800),large=new(5,true,1920*1080);
        Check(MainWindow([])==0,"no window");
        Check(MainWindow([chat])==2,"a chat window alone");
        Check(MainWindow([chat,main])==1&&MainWindow([main,chat])==1,"main window next to a chat window");
        Check(MainWindow([pinned,main])==1&&MainWindow([pinned])==3,"pinned window next to a main window");
        Check(MainWindow([second,main])==4&&MainWindow([main,second])==1,"front one of two main windows");
        Check(MainWindow([chat,large])==5&&MainWindow([large,chat])==5,"a pinned main window next to a chat window");
        Check(MainWindow([pinned,chat,second,main,large])!=0,"there is always one");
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
