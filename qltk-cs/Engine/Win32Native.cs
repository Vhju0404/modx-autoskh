using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace ModX.AutoSkh.Engine
{
    public static class Win32Native
    {
        private const int SW_RESTORE = 9;
        private const uint SPI_GETWORKAREA = 0x0030;
        private const uint WM_CLOSE = 0x0010;
        private const uint PROCESS_SET_QUOTA = 0x0100;
        private const uint PROCESS_QUERY_INFO = 0x0400;
        private const uint JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE = 0x2000;

        [StructLayout(LayoutKind.Sequential)]
        public struct RECT { public int Left, Top, Right, Bottom; }

        [StructLayout(LayoutKind.Sequential)]
        private struct JOBOBJECT_BASIC_LIMIT_INFORMATION
        {
            public long PerProcessUserTimeLimit;
            public long PerJobUserTimeLimit;
            public uint LimitFlags;
            public UIntPtr MinimumWorkingSetSize;
            public UIntPtr MaximumWorkingSetSize;
            public uint ActiveProcessLimit;
            public UIntPtr Affinity;
            public uint PriorityClass;
            public uint SchedulingClass;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct IO_COUNTERS
        {
            public ulong ReadOperationCount, WriteOperationCount, OtherOperationCount;
            public ulong ReadTransferCount, WriteTransferCount, OtherTransferCount;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct JOBOBJECT_EXTENDED_LIMIT_INFORMATION
        {
            public JOBOBJECT_BASIC_LIMIT_INFORMATION BasicLimitInformation;
            public IO_COUNTERS IoInfo;
            public UIntPtr ProcessMemoryLimit;
            public UIntPtr JobMemoryLimit;
            public UIntPtr PeakProcessMemoryUsed;
            public UIntPtr PeakJobMemoryUsed;
        }

        private delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr lParam);

        [DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);
        [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hWnd);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr hWnd, StringBuilder sb, int maxCount);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool SetWindowText(IntPtr hWnd, string text);
        [DllImport("user32.dll")] private static extern bool MoveWindow(IntPtr hWnd, int X, int Y, int nWidth, int nHeight, bool bRepaint);
        [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hWnd);
        [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
        [DllImport("user32.dll")] private static extern bool SystemParametersInfo(uint uiAction, uint uiParam, out RECT pvParam, uint fWinIni);
        [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

        [DllImport("kernel32.dll")] private static extern IntPtr OpenProcess(uint dwDesiredAccess, bool bInheritHandle, int dwProcessId);
        [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr hObject);
        [DllImport("psapi.dll")] private static extern bool EmptyWorkingSet(IntPtr hProcess);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr CreateJobObject(IntPtr lpJobAttributes, string lpName);
        [DllImport("kernel32.dll")] private static extern bool SetInformationJobObject(IntPtr hJob, int infoClass, IntPtr lpInfo, uint cbInfoLength);
        [DllImport("kernel32.dll")] private static extern bool AssignProcessToJobObject(IntPtr hJob, IntPtr hProcess);

        private static readonly IntPtr _childJob = CreateKillOnCloseJob();

        private static IntPtr CreateKillOnCloseJob()
        {
            try
            {
                IntPtr hJob = CreateJobObject(IntPtr.Zero, null);
                if (hJob == IntPtr.Zero) return IntPtr.Zero;
                var info = new JOBOBJECT_EXTENDED_LIMIT_INFORMATION();
                info.BasicLimitInformation.LimitFlags = JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE;
                int sz = Marshal.SizeOf(typeof(JOBOBJECT_EXTENDED_LIMIT_INFORMATION));
                IntPtr ptr = Marshal.AllocHGlobal(sz);
                try
                {
                    Marshal.StructureToPtr(info, ptr, false);
                    SetInformationJobObject(hJob, 9, ptr, (uint)sz);
                }
                finally { Marshal.FreeHGlobal(ptr); }
                return hJob;
            }
            catch { return IntPtr.Zero; }
        }

        public static void AttachChildProcess(Process proc)
        {
            if (_childJob == IntPtr.Zero || proc == null) return;
            try { AssignProcessToJobObject(_childJob, proc.Handle); } catch { }
        }

        public static bool IsProcessAlive(int pid)
        {
            if (pid <= 0) return false;
            try
            {
                using (var p = Process.GetProcessById(pid)) return !p.HasExited;
            }
            catch { return false; }
        }

        public static int GetProcessMemoryMB(int pid)
        {
            if (pid <= 0) return 0;
            try
            {
                using (var p = Process.GetProcessById(pid))
                    return (int)(p.WorkingSet64 / (1024 * 1024));
            }
            catch { return 0; }
        }

        public static int GetProcessMemoryKB(int pid)
        {
            if (pid <= 0) return 0;
            try
            {
                using (var p = Process.GetProcessById(pid))
                    return (int)(p.WorkingSet64 / 1024);
            }
            catch { return 0; }
        }

        public static void TrimProcessMemory(int pid)
        {
            if (pid <= 0) return;
            IntPtr h = OpenProcess(PROCESS_SET_QUOTA | PROCESS_QUERY_INFO, false, pid);
            if (h != IntPtr.Zero)
            {
                try { EmptyWorkingSet(h); } finally { CloseHandle(h); }
            }
        }

        public static void KillProcess(int pid)
        {
            if (pid <= 0) return;
            try
            {
                using (var p = Process.GetProcessById(pid))
                {
                    if (!p.HasExited) p.Kill();
                }
            }
            catch { }
        }

        public static IntPtr FindMainWindowByPid(int pid)
        {
            if (pid <= 0) return IntPtr.Zero;
            IntPtr found = IntPtr.Zero;
            EnumWindows((h, _) =>
            {
                uint wp;
                GetWindowThreadProcessId(h, out wp);
                if ((int)wp == pid && IsWindowVisible(h))
                {
                    found = h;
                    return false;
                }
                return true;
            }, IntPtr.Zero);
            return found;
        }

        public static void SetTitle(IntPtr hwnd, string title)
        {
            if (hwnd != IntPtr.Zero && !string.IsNullOrEmpty(title)) SetWindowText(hwnd, title);
        }

        public static void FocusWindow(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero) return;
            ShowWindow(hwnd, SW_RESTORE);
            SetForegroundWindow(hwnd);
        }

        public static void ArrangeGrid(List<IntPtr> hwnds, int winW, int winH)
        {
            if (hwnds == null || hwnds.Count == 0) return;
            RECT area;
            if (!SystemParametersInfo(SPI_GETWORKAREA, 0, out area, 0))
            {
                area.Left = 0; area.Top = 0; area.Right = 1366; area.Bottom = 728;
            }
            int w = Math.Max(240, winW);
            int h = Math.Max(160, winH);
            int cols = Math.Max(1, (area.Right - area.Left) / w);
            for (int i = 0; i < hwnds.Count; i++)
            {
                IntPtr hw = hwnds[i];
                if (hw == IntPtr.Zero) continue;
                int x = area.Left + (i % cols) * w;
                int y = area.Top + (i / cols) * h;
                if (y + h > area.Bottom) y = area.Top + ((i * 28) % Math.Max(1, area.Bottom - area.Top - h));
                ShowWindow(hw, SW_RESTORE);
                MoveWindow(hw, x, y, w, h, true);
            }
        }

        public static void CloseCrashDialogs(HashSet<int> ownedPids)
        {
            if (ownedPids == null || ownedPids.Count == 0) return;
            EnumWindows((h, _) =>
            {
                if (!IsWindowVisible(h)) return true;
                uint wp;
                GetWindowThreadProcessId(h, out wp);
                if (!ownedPids.Contains((int)wp)) return true;
                var sb = new StringBuilder(128);
                GetWindowText(h, sb, sb.Capacity);
                string t = sb.ToString().ToLowerInvariant();
                if (t.Contains("crash") || t.Contains("stopped working") || t.Contains("has encountered"))
                    PostMessage(h, WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
                return true;
            }, IntPtr.Zero);
        }
    }
}
