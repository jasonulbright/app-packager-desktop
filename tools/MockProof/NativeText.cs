using System.Runtime.InteropServices;

namespace MockProof;

/// <summary>Reads the text smoothing settings of the session for the log. The tool changes none of them.</summary>
internal static class NativeText
{
    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SystemParametersInfo(uint action, uint parameter, ref uint value, uint flags);

    public static string Describe()
    {
        uint on = 0, type = 0, orientation = 0;
        SystemParametersInfo(0x004A, 0, ref on, 0);
        SystemParametersInfo(0x200A, 0, ref type, 0);
        SystemParametersInfo(0x2012, 0, ref orientation, 0);
        return $"{on}, type {type}, orientation {orientation}";
    }
}
