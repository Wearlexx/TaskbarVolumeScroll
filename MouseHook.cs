using System;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace TaskbarVolumeScroll
{
    public class MouseHook : IDisposable
    {
        private const int WH_MOUSE_LL = 14;
        private const int WM_MOUSEWHEEL = 0x020A;

        private delegate IntPtr LowLevelMouseProc(int nCode, IntPtr wParam, IntPtr lParam);

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT
        {
            public int x;
            public int y;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MSLLHOOKSTRUCT
        {
            public POINT pt;
            public uint mouseData;
            public uint flags;
            public uint time;
            public IntPtr dwExtraInfo;
        }

        [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelMouseProc lpfn, IntPtr hMod, uint dwThreadId);

        [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        private static extern bool UnhookWindowsHookEx(IntPtr hhk);

        [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

        [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        private static extern IntPtr GetModuleHandle(string lpModuleName);

        private readonly LowLevelMouseProc _proc;
        private IntPtr _hookId = IntPtr.Zero;
        private readonly Action<int, int, int, SurfaceKind> _onTaskbarWheel;
        private bool _disposed;

        public bool Enabled { get; set; }
        public IntPtr OsdHwnd { get; set; }

        public MouseHook(Action<int, int, int, SurfaceKind> onTaskbarWheel)
        {
            _onTaskbarWheel = onTaskbarWheel;
            _proc = HookCallback;
            Enabled = true;
            OsdHwnd = IntPtr.Zero;
        }

        public bool Install()
        {
            if (_hookId != IntPtr.Zero)
            {
                return true;
            }

            using (Process curProcess = Process.GetCurrentProcess())
            using (ProcessModule curModule = curProcess.MainModule)
            {
                IntPtr hMod = GetModuleHandle(curModule.ModuleName);
                _hookId = SetWindowsHookEx(WH_MOUSE_LL, _proc, hMod, 0);
            }

            return _hookId != IntPtr.Zero;
        }

        private IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
        {
            if (nCode >= 0 && Enabled && wParam == (IntPtr)WM_MOUSEWHEEL)
            {
                try
                {
                    MSLLHOOKSTRUCT hookStruct = (MSLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(MSLLHOOKSTRUCT));
                    IntPtr rootHwnd;
                    SurfaceKind kind = TaskbarInspector.ClassifyPoint(hookStruct.pt.x, hookStruct.pt.y, OsdHwnd, out rootHwnd);
                    if (kind != SurfaceKind.None)
                    {
                        short delta = (short)((hookStruct.mouseData >> 16) & 0xFFFF);
                        if (delta != 0 && _onTaskbarWheel != null)
                        {
                            _onTaskbarWheel(hookStruct.pt.x, hookStruct.pt.y, delta, kind);
                        }
                        return (IntPtr)1;
                    }
                }
                catch
                {
                }
            }

            return CallNextHookEx(_hookId, nCode, wParam, lParam);
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }
            _disposed = true;

            if (_hookId != IntPtr.Zero)
            {
                UnhookWindowsHookEx(_hookId);
                _hookId = IntPtr.Zero;
            }
        }
    }
}
