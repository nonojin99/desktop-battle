using System.Runtime.InteropServices;

namespace DesktopCompanion.Win32;

/// <summary>
/// .NET 8 late-bound COM activation helpers (Marshal.GetActiveObject was removed in .NET Core/.NET 8).
/// </summary>
internal static class ComNative
{
    public const int S_OK = 0;
    public const int RPC_E_CALL_REJECTED = unchecked((int)0x80010001);
    public const int RPC_E_SERVERCALL_RETRYLATER = unchecked((int)0x8001010A);
    public const int MK_E_UNAVAILABLE = unchecked((int)0x800401E3);

    // Office COM constants (avoiding Office PIA dependency)
    public const int MsoTrue = -1;
    public const int MsoPlaceholder = 14;
    public const int PpPlaceholderTitle = 1;
    public const int PpPlaceholderBody = 2;
    public const int PpPlaceholderCenterTitle = 3;

    // SAPI5 SpeechVoiceSpeakFlags
    public const int SvsfAsync = 1;
    public const int SvsfPurgeBeforeSpeak = 2;

    [DllImport("ole32.dll", CharSet = CharSet.Unicode, PreserveSig = true)]
    public static extern int CLSIDFromProgID(string lpszProgID, out Guid pclsid);

    [DllImport("oleaut32.dll", PreserveSig = true)]
    public static extern int GetActiveObject(
        ref Guid rclsid,
        nint pvReserved,
        [MarshalAs(UnmanagedType.IUnknown)] out object? ppunk);
}
