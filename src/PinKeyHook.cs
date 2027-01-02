using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace DefuSnap
{
    internal sealed partial class PinShelf
    {
        [StructLayout(LayoutKind.Sequential)]
        struct KbdData { public uint vk, scan, flags, time; public IntPtr extra; }
        delegate IntPtr KbdProc(int code, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll")] static extern IntPtr SetWindowsHookEx(int id, KbdProc proc, IntPtr mod, uint tid);
        [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr hook);
        [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr wParam, IntPtr lParam);
        [DllImport("kernel32.dll")] static extern IntPtr GetModuleHandle(string name);
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern short GetAsyncKeyState(int vKey);

        KbdProc pinKbdProc;
        IntPtr pinKbdHook;

        void SyncPinKeyHook(bool enable)
        {
            if (PreviewOnly) enable = false;
            if (enable && pinKbdHook == IntPtr.Zero)
            {
                pinKbdProc = OnPinKeyHook;
                pinKbdHook = SetWindowsHookEx(13, pinKbdProc, GetModuleHandle(null), 0);
            }
            else if (!enable && pinKbdHook != IntPtr.Zero)
            {
                UnhookWindowsHookEx(pinKbdHook);
                pinKbdHook = IntPtr.Zero;
                pinKbdProc = null;
            }
        }

        PinWindow FindKeyTargetPin()
        {
            IntPtr fg = GetForegroundWindow();
            Point cursor = Cursor.Position;
            PinWindow hovered = null;
            for (int i = 0; i < Pages.Count; i++)
            {
                PinWindow win;
                if (!windows.TryGetValue(Pages[i].Id, out win) || win.IsDisposed || !win.Visible) continue;
                if (win.Handle == fg) return win;
                if (hovered == null && win.Bounds.Contains(cursor)) hovered = win;
            }
            return hovered;
        }

        IntPtr OnPinKeyHook(int code, IntPtr wParam, IntPtr lParam)
        {
            int msg = wParam.ToInt32();
            if (code == 0 && (msg == 0x0100 || msg == 0x0104) && Active && !capturing && windows.Count > 0)
            {
                try
                {
                    var data = (KbdData)Marshal.PtrToStructure(lParam, typeof(KbdData));
                    uint vk = data.vk;
                    if (vk == 0x1B || (vk >= 0x25 && vk <= 0x28))
                    {
                        var target = FindKeyTargetPin();
                        if (target != null && target.CanHandleGlobalPinKey(vk))
                        {
                            bool shift = (GetAsyncKeyState(0x10) & 0x8000) != 0;
                            target.BeginInvoke(new Action(delegate
                            {
                                if (!target.IsDisposed && target.Visible && Active && !capturing)
                                    target.ExecuteGlobalPinKey(vk, shift);
                            }));
                            return (IntPtr)1;
                        }
                    }
                }
                catch { }
            }
            return CallNextHookEx(pinKbdHook, code, wParam, lParam);
        }
    }

    internal sealed partial class PinWindow
    {
        internal bool CanHandleGlobalPinKey(uint vk)
        {
            if (mode == PinMode.Type) return false;
            if (vk == 0x1B) return true;
            return mode == PinMode.Move && !samplingColor && !picking;
        }

        internal void ExecuteGlobalPinKey(uint vk, bool shift)
        {
            if (vk == 0x1B)
            {
                if (samplingColor) { FinishSample(null); return; }
                if (mode != PinMode.Move || HasSelection || picking) { EndInline(); Capture = false; HideTools(); return; }
                Shelf.Remove(page);
                return;
            }
            if (vk >= 0x25 && vk <= 0x28)
            {
                Keys k = (Keys)vk | (shift ? Keys.Shift : Keys.None);
                HandlePinArrow(k);
            }
        }
    }
}
