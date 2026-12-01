using System.Diagnostics;
using System.Runtime.InteropServices;

namespace LustreKolektor;

/// <summary>
/// Pozadinski rezim Windows-a: najnizi prioritet za procesor, disk i memoriju, bez privremenog
/// podizanja prioriteta posle cekanja na mrezu ili disk. Radio (normalan prioritet) uvek ima prednost;
/// kad je racunar zauzet, kolektor samo radi sporije.
/// </summary>
internal static partial class Background
{
    private const uint ProcessModeBackgroundBegin = 0x00100000;

    public static void Enter()
    {
        try
        {
            using var self = Process.GetCurrentProcess();
            self.PriorityBoostEnabled = false;
            if (!SetPriorityClass(self.Handle, ProcessModeBackgroundBegin))
            {
                self.PriorityClass = ProcessPriorityClass.Idle;
            }
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or NotSupportedException)
        {
            // ako Windows ne dozvoli, kolektor radi kao i ranije
        }
    }

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetPriorityClass(IntPtr process, uint priorityClass);
}
