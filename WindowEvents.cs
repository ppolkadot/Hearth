using System.Runtime.InteropServices;

namespace Hearth;

/// <summary>
/// Tells at once when the Codex window moves, appears or goes away, and when another window becomes active.
/// Windows puts these events into the message queue of the thread that asked for them. Nothing runs inside Codex or any other app.
/// </summary>
/// <param name="moved">The window has another place or size. Reads the current one itself: several moves can be waiting.</param>
/// <param name="changed">Everything else.</param>
sealed class WindowEvents(Action moved,Action changed):IDisposable
{
    delegate void Handler(nint hook,uint id,nint window,int part,int child,uint thread,uint time);
    const uint Activated=3,Destroyed=0x8001,Hidden=0x8003,Moved=0x800B;
    // Windows knows only the address of the handler. This field keeps the garbage collector away from it.
    Handler? handler;
    nint window;
    readonly nint[] hooks=new nint[3];
    /// <summary>False when Windows gave no events, so that somebody has to look often.</summary>
    public bool Working=>hooks[0]!=0&&(window==0||hooks[1]!=0);
    /// <param name="target">0 for none. Then only another active window is reported.</param>
    public void Follow(nint target){
        handler??=Receive;
        // Hearth's own windows never matter. Without a process and a thread, an event of every mouse move would arrive.
        if(hooks[0]==0)hooks[0]=SetWinEventHook(Activated,Activated,0,handler,0,0,2);
        if(target==window)return;
        Drop(1);Drop(2);
        window=target;
        uint thread=target==0?0:GetWindowThreadProcessId(target,out _);
        if(thread==0)return;
        GetWindowThreadProcessId(target,out uint process);
        hooks[1]=SetWinEventHook(Moved,Moved,0,handler,process,thread,2);
        hooks[2]=SetWinEventHook(Destroyed,Hidden,0,handler,process,thread,2);
    }
    void Receive(nint hook,uint id,nint source,int part,int child,uint thread,uint time){
        // An event can still be waiting after its hook is gone.
        if(Array.IndexOf(hooks,hook)<0)return;
        if(id==Activated)changed();
        // Text cursors, menus and other windows of that thread move as well.
        else if(source==window&&part==0&&child==0){if(id==Moved)moved();else changed();}
    }
    void Drop(int index){
        if(hooks[index]!=0)UnhookWinEvent(hooks[index]);
        hooks[index]=0;
    }
    public void Dispose(){for(int i=0;i<hooks.Length;i++)Drop(i);window=0;}
    [DllImport("user32")]static extern nint SetWinEventHook(uint first,uint last,nint module,Handler handler,uint process,uint thread,uint flags);
    [DllImport("user32")]static extern bool UnhookWinEvent(nint hook);
    [DllImport("user32")]static extern uint GetWindowThreadProcessId(nint window,out uint process);
}
