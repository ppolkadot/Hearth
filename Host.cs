using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace Hearth;

/// <summary>
/// Kernel names and data folder shared with themes.py.
/// HEARTH_TEST_ROOT gives a test run private copies of all of them, so it cannot reach an installed Hearth or a real Codex window.
/// </summary>
static class Host
{
    static readonly string? root=Environment.GetEnvironmentVariable("HEARTH_TEST_ROOT");
    public static readonly bool Isolated=!string.IsNullOrEmpty(root);
    static readonly string suffix=Isolated?Suffix(root!):"";
    public static readonly string Data=Isolated?root!
        :Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Hearth");
    public static readonly string Pipe="Hearth.Codex.Controls.v1"+suffix;
    /// <summary>
    /// "--software" draws with the processor only: no native surface, and no device of WPF. WPF still loads the driver, but does not use it.
    /// It takes much more CPU time. It is there to find out whether a problem on a display has to do with the graphics driver.
    /// </summary>
    public static bool Software{get;internal set;}=Environment.GetCommandLineArgs().Contains("--software");
    public static string Event(string name)=>@"Local\Hearth.Codex."+name+suffix;
    /// <summary>The only process whose windows count as Codex in a test run.</summary>
    public static uint TestTarget=>uint.TryParse(Environment.GetEnvironmentVariable("HEARTH_TEST_TARGET"),out uint id)?id:0;
    internal static string Suffix(string path)
        =>"."+Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(path)))[..12].ToLowerInvariant();
}
