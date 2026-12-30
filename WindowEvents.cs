using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Threading;

namespace Hearth;

/// <summary>
/// Tells at once when the Codex window moves, appears or goes away, and when another window becomes active.
/// Windows puts these events into the message queue of the thread that asked for them. Nothing runs inside Codex or any other app.
/// </summary>
/// <remarks>
/// That thread is not the one of the window. Windows hands out events before any other message, so a fast mouse would leave no time for frames.
/// It also does so in the middle of waiting for a message. If the handler looks at the message queue then, the thread can go on sleeping although work is waiting.
/// With WPF on that thread, this happened a few times in a thousand fast moves.
/// </remarks>
/// <param name="owner">Gets both reports. Several events that wait there are reported once.</param>
/// <param name="moved">The window has another place or size.</param>
/// <param name="changed">Everything else.</param>
/// <param name="hook">Asks Windows for events. Tests can refuse some.</param>
sealed class WindowEvents(Dispatcher owner,Action moved,Action changed,WindowEvents.Hook? hook=null):IDisposable
{
    internal delegate void Handler(nint hook,uint id,nint window,int part,int child,uint thread,uint time);
    internal delegate nint Hook(uint first,uint last,nint module,Handler handler,uint process,uint thread,uint flags);
    Listener? listener;
    /// <summary>False when Windows gave no events, or not yet, so that somebody has to look often.</summary>
    public bool Working=>listener?.Working==true;
    /// <param name="target">0 for none. Then only another active window is reported.</param>
    public void Follow(nint target)=>(listener??=new(this,hook??SetWinEventHook)).Follow(target);
    public void Dispose(){listener?.Stop();listener=null;}

    [DllImport("user32")]static extern nint SetWinEventHook(uint first,uint last,nint module,Handler handler,uint process,uint thread,uint flags);
    const int Move=1,Change=2;
    void Report(Listener from,int what){
        if(Interlocked.Or(ref from.Waiting,what)==0)owner.InvokeAsync(()=>{
            int all=Interlocked.Exchange(ref from.Waiting,0);
            // Hearth stopped listening while this one waited.
            if(from!=listener)return;
            if((all&Move)!=0)moved();
            if((all&Change)!=0)changed();
        });
    }

    sealed class Listener
    {
        const uint Activated=3,Destroyed=0x8001,Hidden=0x8003,Moved=0x800B,Quit=0x12,Another=0x8000;
        readonly WindowEvents reports;
        /// <summary>What the owner has not looked at yet.</summary>
        public int Waiting;
        readonly Hook ask;
        // Windows knows only the address of the handler. This field keeps the garbage collector away from it.
        readonly Handler handler;
        readonly nint[] hooks=new nint[3];
        readonly uint thread;
        volatile nint wanted;
        volatile bool working,stopped;
        bool failed;
        nint window;
        public bool Working=>working;
        public Listener(WindowEvents reports,Hook ask){
            this.reports=reports;this.ask=ask;
            handler=Receive;
            uint id=0;
            using var ready=new ManualResetEventSlim();
            new Thread(()=>{
                // Makes the message queue, so that nothing sent to this thread gets lost.
                PeekMessage(out _,0,0,0,0);
                id=GetCurrentThreadId();
                ready.Set();
                Listen();
            },256*1024){IsBackground=true,Name="Window events"}.Start();
            ready.Wait();
            thread=id;
        }
        public void Follow(nint target){
            if(target==wanted&&!failed)return;
            wanted=target;
            working=false;
            failed=!PostThreadMessage(thread,Another,0,0);
        }
        /// <summary>The message only wakes the thread up. When its queue is full and takes no more, the thread is awake and sees the mark.</summary>
        public void Stop(){working=false;stopped=true;PostThreadMessage(thread,Quit,0,0);}
        void Listen(){
            // Hearth's own windows never matter. Without a process and a thread, an event of every mouse move would arrive.
            hooks[0]=ask(Activated,Activated,0,handler,0,0,2);
            Attach();
            while(!stopped&&GetMessage(out var message,0,0,0)>0)if(message.Id==Another&&!stopped)Attach();
            for(int i=0;i<hooks.Length;i++)Drop(i);
        }
        void Attach(){
            Drop(1);Drop(2);
            nint target=window=wanted;
            uint owner=target==0?0:GetWindowThreadProcessId(target,out _);
            if(owner!=0){
                GetWindowThreadProcessId(target,out uint process);
                hooks[1]=ask(Moved,Moved,0,handler,process,owner,2);
                hooks[2]=ask(Destroyed,Hidden,0,handler,process,owner,2);
            }
            working=!stopped&&hooks[0]!=0&&(target==0||hooks[1]!=0&&hooks[2]!=0)&&target==wanted;
        }
        void Receive(nint hook,uint id,nint source,int part,int child,uint from,uint time){
            // An event can still be waiting after its hook is gone.
            if(stopped||Array.IndexOf(hooks,hook)<0)return;
            if(id==Activated)reports.Report(this,Change);
            // Text cursors, menus and other windows of that thread move as well.
            else if(source==window&&part==0&&child==0)reports.Report(this,id==Moved?Move:Change);
        }
        void Drop(int index){
            if(hooks[index]!=0)UnhookWinEvent(hooks[index]);
            hooks[index]=0;
        }
        struct Message{public nint Window;public uint Id;public nint W,L;public uint Time;public int X,Y;public uint Private;}
        [DllImport("user32")]static extern int GetMessage(out Message message,nint window,uint first,uint last);
        [DllImport("user32")]static extern bool PeekMessage(out Message message,nint window,uint first,uint last,uint remove);
        [DllImport("user32")]static extern bool PostThreadMessage(uint thread,uint id,nint w,nint l);
        [DllImport("kernel32")]static extern uint GetCurrentThreadId();
        [DllImport("user32")]static extern bool UnhookWinEvent(nint hook);
        [DllImport("user32")]static extern uint GetWindowThreadProcessId(nint window,out uint process);
    }
}
