using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using PandaPad.Core.Model;

namespace PandaPad.Services
{
    /// <summary>
    /// Keeps the Start menu shortcuts behind "Open app" assignments in step with the route on
    /// the keyboard. Each shortcut carries the Windows hotkey its input sends (Ctrl + Alt + F13…F21),
    /// so Explorer opens the target without PandaPad running. The folder
    /// <c>Start Menu\Programs\PandaPad Apps</c> belongs to PandaPad: every .lnk in it is rewritten.
    /// </summary>
    public static class AppShortcuts
    {
        public static string Folder => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.Programs), "PandaPad Apps");

        /// <summary>
        /// Make the shortcuts match <paramref name="onKeyboard"/>: remove all old ones, create one per
        /// "Open app" input. Returns the number of shortcuts created. Throws on I/O or COM failure.
        /// </summary>
        public static int Sync(Profile onKeyboard, Func<InputId, string> inputTitle)
        {
            var apps = Inputs.All
                .Select(i => (Input: i, App: onKeyboard[i].Action as LaunchAppAction))
                .Where(x => x.App != null && !string.IsNullOrWhiteSpace(x.App.Path))
                .ToList();

            string folder = Folder;
            if (Directory.Exists(folder))
                foreach (var old in Directory.GetFiles(folder, "*.lnk"))
                    File.Delete(old);

            if (apps.Count == 0)
            {
                if (Directory.Exists(folder) && !Directory.EnumerateFileSystemEntries(folder).Any())
                    Directory.Delete(folder);
                return 0;
            }

            Directory.CreateDirectory(folder);
            foreach (var (input, app) in apps)
            {
                string name = SafeFileName($"{inputTitle(input)} – {app!.DisplayName}");
                Create(Path.Combine(folder, name + ".lnk"), app.Path, AppHotkeys.VirtualKey(input));
            }
            return apps.Count;
        }

        private static string SafeFileName(string s)
        {
            var invalid = Path.GetInvalidFileNameChars();
            var sb = new StringBuilder(s.Length);
            foreach (char c in s) sb.Append(invalid.Contains(c) ? '_' : c);
            return sb.ToString().Trim();
        }

        private const byte HotkeyCtrl = 0x02, HotkeyAlt = 0x04;

        private static void Create(string lnkPath, string target, byte virtualKey)
        {
            var link = (IShellLinkW)new ShellLink();
            try
            {
                link.SetPath(target);
                string? dir = Directory.Exists(target) ? target : Path.GetDirectoryName(target);
                if (!string.IsNullOrEmpty(dir)) link.SetWorkingDirectory(dir!);
                link.SetDescription("PandaPad");
                link.SetHotkey((ushort)(((HotkeyCtrl | HotkeyAlt) << 8) | virtualKey));
                ((IPersistFile)link).Save(lnkPath, true);
            }
            finally
            {
                Marshal.FinalReleaseComObject(link);
            }
        }

        [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
        private class ShellLink { }

        [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("000214F9-0000-0000-C000-000000000046")]
        private interface IShellLinkW
        {
            void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszFile, int cch, IntPtr pfd, uint fFlags);
            void GetIDList(out IntPtr ppidl);
            void SetIDList(IntPtr pidl);
            void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszName, int cch);
            void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string pszName);
            void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszDir, int cch);
            void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string pszDir);
            void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszArgs, int cch);
            void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string pszArgs);
            void GetHotkey(out ushort pwHotkey);
            void SetHotkey(ushort wHotkey);
            void GetShowCmd(out int piShowCmd);
            void SetShowCmd(int iShowCmd);
            void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszIconPath, int cch, out int piIcon);
            void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string pszIconPath, int iIcon);
            void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string pszPathRel, uint dwReserved);
            void Resolve(IntPtr hwnd, uint fFlags);
            void SetPath([MarshalAs(UnmanagedType.LPWStr)] string pszFile);
        }
    }
}
