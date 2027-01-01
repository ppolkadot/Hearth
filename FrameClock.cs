namespace Hearth;

/// <summary>How fast the clock goes and for whom. Any change starts a new measurement.</summary>
/// <param name="Rate">Frames per second, 0 while nothing may move.</param>
/// <param name="Native">The native surface shows the frames.</param>
/// <param name="Gpu">The graphics card also draws them. Otherwise C# does.</param>
readonly record struct Pace(double Rate,bool Overlay,bool Native,bool Gpu)
{
    /// <summary>The preview is small and only shows how a scene looks.</summary>
    public const double Preview=30;
    /// <summary>C# needs most of a processor core for 120 frames of Yamada, Noel or Autumn.</summary>
    public const double Cpu=60;
    /// <param name="requested">What the slider says. Nothing here changes it.</param>
    /// <param name="chosen">Someone asked for exactly this rate. It then also counts when C# has to draw.</param>
    /// <param name="expensive">C# draws, and the scene is one of those that take it long.</param>
    public static double Limit(double requested,bool chosen,bool overlay,bool expensive)=>
        Math.Min(requested,!overlay?Preview:expensive&&!chosen?Cpu:double.PositiveInfinity);
}

/// <summary>
/// Says when the next frame is due and counts the frames that there really were. One interval serves for both the way ahead and the way back after a delay.
/// The caller brings the time.
/// </summary>
sealed class FrameClock
{
    const double SampleSeconds=3;
    Pace pace;
    // sampled: the first frame of a measurement only marks its start.
    bool running,sampled;
    double next,from,latest;
    int frames,submitted;
    (double drawn,double submitted)? last;

    /// <summary>What is in force now.</summary>
    public double Rate=>running?pace.Rate:0;
    public void Start(Pace now,double at){pace=now;running=true;next=at;Measure();}
    public void Stop(){running=false;Measure();}
    void Measure(){sampled=false;last=null;}
    /// <summary>A picture is missing now. The next frame does not wait.</summary>
    public void Soon()=>next=0;
    /// <returns>True when something changed. Whoever waits for the old time then has to look again.</returns>
    public bool Set(Pace now,double at){
        if(!running||now==pace)return false;
        pace=now;
        // A deadline of a slower rate is too far away. One of a faster rate is near, and the new interval begins after it. One that is long over counts from now.
        if(pace.Rate>0)next=Math.Clamp(next,at,at+1/pace.Rate);
        Measure();
        return true;
    }
    public bool Due(double at)=>running&&pace.Rate>0&&at>=next;
    /// <summary>Seconds until the next frame, within what a wait should take.</summary>
    public double Wait(double at)=>Math.Clamp(next-at,.0005,.032);
    /// <param name="native">The native surface took the frame.</param>
    /// <returns>True when a measurement is complete.</returns>
    public bool Drawn(double at,bool native){
        double interval=1/pace.Rate;
        next+=interval;
        // Too late for more than one frame: go on from here, do not make up for the lost ones.
        if(next<at-interval)next=at+interval;
        latest=at;
        if(!sampled){sampled=true;from=at;frames=submitted=0;return false;}
        frames++;
        if(native)submitted++;
        if(at-from<SampleSeconds)return false;
        last=(frames/(at-from),submitted/(at-from));
        from=at;frames=submitted=0;
        return true;
    }
    /// <summary>
    /// Frames per second that were drawn, and those that the native surface took: over the last three seconds, or so far. Null until half a second has been measured.
    /// Neither says what a display showed.
    /// </summary>
    public (double drawn,double submitted)? Measured(double at){
        if(last!=null||!sampled||!running)return last;
        // A frame that is not due yet is not missing.
        double seconds=Math.Max(latest-from,at-from-1/pace.Rate);
        return seconds<.5?null:(frames/seconds,submitted/seconds);
    }
}
