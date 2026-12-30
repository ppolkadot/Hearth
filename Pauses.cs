using System.Runtime.InteropServices;
using System.Windows;
using Microsoft.Win32;

namespace Hearth;

/// <summary>Watches session, display and power state. Changed can arrive on any thread. Test runs do not watch the real PC.</summary>
sealed class Pauses(bool watch):IDisposable
{
    public bool Locked,DisplayOff,BatterySaver;
    /// <summary>True when Windows accepted to report all of them.</summary>
    public bool Watching{get;private set;}
    bool ReducedMotion=>watch&&!SystemParameters.ClientAreaAnimation;
    public event Action? Changed;
    PowerCallback? callback;
    readonly List<nint> registrations=new();

    /// <summary>Nothing is visible while locked or dark, so those always pause. The other two can be overridden.</summary>
    public static string? Reason(bool locked,bool displayOff,bool batterySaver,bool reducedMotion,bool alwaysMove)
        =>locked?"locked":displayOff?"display-off":alwaysMove?null:batterySaver?"battery-saver":reducedMotion?"reduced-motion":null;
    public string? Current(bool alwaysMove)=>Reason(Locked,DisplayOff,BatterySaver,ReducedMotion,alwaysMove);

    static Guid sessionDisplay=new("2B84C20E-AD23-4DDF-93DB-05FFBD7EFCA5"),powerSaving=new("E00958C0-C213-4ACE-AC77-FECCED2EEEA5");
    /// <returns>False when Windows refused a power notification. That reason then never pauses.</returns>
    public bool Start(){
        if(!watch)return true;
        callback=OnPower;
        foreach(var setting in new[]{sessionDisplay,powerSaving}){
            var id=setting;
            var target=new Subscription{callback=Marshal.GetFunctionPointerForDelegate(callback)};
            // Windows reports the current value at once, then every change.
            if(PowerSettingRegisterNotification(ref id,2,ref target,out nint handle)==0)registrations.Add(handle);
        }
        SystemEvents.SessionSwitch+=OnSession;
        SystemParameters.StaticPropertyChanged+=OnParameter;
        return Watching=registrations.Count==2;
    }
    uint OnPower(nint context,uint type,nint data){
        if(type==0x8013&&data!=0){
            var id=Marshal.PtrToStructure<Guid>(data);
            Apply(id,Marshal.ReadInt32(data,20));
        }
        return 0;
    }
    void Apply(Guid id,int value){
        if(id==sessionDisplay)Set(ref DisplayOff,value==0);
        else if(id==powerSaving)Set(ref BatterySaver,value!=0);
    }
    void OnSession(object sender,SessionSwitchEventArgs e)=>OnSession(e.Reason);
    internal void OnSession(SessionSwitchReason reason){
        if(reason is SessionSwitchReason.SessionLock or SessionSwitchReason.ConsoleDisconnect or SessionSwitchReason.RemoteDisconnect)Set(ref Locked,true);
        else if(reason is SessionSwitchReason.SessionUnlock or SessionSwitchReason.SessionLogon or SessionSwitchReason.ConsoleConnect or SessionSwitchReason.RemoteConnect)Set(ref Locked,false);
    }
    void OnParameter(object? sender,System.ComponentModel.PropertyChangedEventArgs e){
        if(e.PropertyName==nameof(SystemParameters.ClientAreaAnimation))Changed?.Invoke();
    }
    void Set(ref bool field,bool value){
        if(field==value)return;
        field=value;Changed?.Invoke();
    }
    public void Dispose(){
        SystemEvents.SessionSwitch-=OnSession;
        SystemParameters.StaticPropertyChanged-=OnParameter;
        foreach(nint handle in registrations)PowerSettingUnregisterNotification(handle);
        registrations.Clear();
        GC.KeepAlive(callback);
    }
    delegate uint PowerCallback(nint context,uint type,nint data);
    [StructLayout(LayoutKind.Sequential)]struct Subscription{public nint callback,context;}
    [DllImport("powrprof")]static extern uint PowerSettingRegisterNotification(ref Guid setting,uint flags,ref Subscription recipient,out nint handle);
    [DllImport("powrprof")]static extern uint PowerSettingUnregisterNotification(nint handle);
}
