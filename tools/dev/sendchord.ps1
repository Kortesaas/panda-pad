# Developer helper: send a synthetic key chord (scan codes) to the foreground window.
#   powershell -File tools/dev/sendchord.ps1 -Scans "1D,2A,21"      (Ctrl+Shift+F)
param([string]$Scans)
$codes = @($Scans -split "," | ForEach-Object { [Convert]::ToInt32($_.Trim(), 16) })
Add-Type @'
using System;
using System.Runtime.InteropServices;
public static class Inj {
  [StructLayout(LayoutKind.Sequential)] public struct KEYBDINPUT { public ushort wVk, wScan; public uint dwFlags, time; public IntPtr extra; }
  [StructLayout(LayoutKind.Explicit, Size = 40)] public struct INPUT { [FieldOffset(0)] public uint type; [FieldOffset(8)] public KEYBDINPUT ki; }
  [DllImport("user32.dll", SetLastError = true)] public static extern uint SendInput(uint n, INPUT[] inputs, int size);
  public static void Key(ushort scan, bool up) {
    var i = new INPUT { type = 1 };
    i.ki.wScan = scan; i.ki.dwFlags = 0x0008u | (up ? 0x0002u : 0u);
    uint n = SendInput(1, new[] { i }, Marshal.SizeOf(typeof(INPUT)));
    if (n != 1) Console.WriteLine("SendInput failed: " + Marshal.GetLastWin32Error());
  }
}
'@
foreach ($s in $codes) { [Inj]::Key([uint16]$s, $false); Start-Sleep -Milliseconds 40 }
[array]::Reverse($codes)
foreach ($s in $codes) { [Inj]::Key([uint16]$s, $true); Start-Sleep -Milliseconds 40 }
"sent"
