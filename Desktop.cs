using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using System.Collections.Specialized;

namespace EchoTap {
    sealed class Buttons : IDisposable {
        delegate IntPtr MouseProc(int code,IntPtr msg,IntPtr info);
        [DllImport("user32")] static extern IntPtr SetWindowsHookExW(int kind,MouseProc callback,IntPtr module,uint thread);
        [DllImport("kernel32")] static extern IntPtr GetModuleHandleW(IntPtr name);
        [DllImport("user32")] static extern bool UnhookWindowsHookEx(IntPtr h);
        [DllImport("user32")] static extern IntPtr CallNextHookEx(IntPtr h,int code,IntPtr msg,IntPtr info);
        [DllImport("user32")] static extern bool RegisterHotKey(IntPtr window,int id,int mods,int key);
        [DllImport("user32")] static extern bool UnregisterHotKey(IntPtr window,int id);
        [DllImport("user32")] internal static extern short GetAsyncKeyState(int key);
        readonly HwndSource source;
        readonly Action toggle;
        readonly MouseProc handler;
        readonly Stopwatch gap=Stopwatch.StartNew();
        IntPtr hook;
        int mode, held;
        bool active;
        public Buttons(Window window,Action trigger) {
            source=HwndSource.FromHwnd(new WindowInteropHelper(window).Handle);
            source.AddHook(Message);
            handler=Mouse;
            toggle=trigger;
        }
        // Choices 1/2 are mouse buttons. Higher values are function-key virtual codes.
        public bool Choose(int value) {
            if(value==mode) return true;
            if(value>2) {
                if(!RegisterHotKey(source.Handle,value,0x4000,value)) return false;
            } else if(hook==IntPtr.Zero) {
                hook=SetWindowsHookExW(14,handler,GetModuleHandleW(IntPtr.Zero),0);
                if(hook==IntPtr.Zero) return false;
            }
            if(mode>2) UnregisterHotKey(source.Handle,mode);
            mode=value;
            return true;
        }
        IntPtr Message(IntPtr hwnd,int msg,IntPtr id,IntPtr arg,ref bool handled) {
            if(msg==0x312 && id.ToInt32()==mode) { handled=true; source.Dispatcher.BeginInvoke(toggle); }
            return IntPtr.Zero;
        }
        internal static bool Take(int choice,int button,bool shift) {
            return !shift && choice==button && (button==1 || button==2);
        }
        IntPtr Mouse(int code,IntPtr msg,IntPtr info) {
            int m=msg.ToInt32();
            if(code>=0 && (m==0x20B || m==0x20C)) {
                int button=(int)(ushort)Marshal.ReadInt16(info,10);
                if(held!=0 && held==button) {
                    if(m==0x20C) held=0;
                    return new IntPtr(1);
                }
                if(m==0x20B && Take(mode,button,GetAsyncKeyState(16)<0)) {
                    held=button;
                    if(!active || gap.ElapsedMilliseconds>=300) {
                        gap.Restart(); active=true; source.Dispatcher.BeginInvoke(toggle);
                    }
                    return new IntPtr(1);
                }
            }
            return CallNextHookEx(IntPtr.Zero,code,msg,info);
        }
        public void Dispose() {
            if(mode>2) UnregisterHotKey(source.Handle,mode);
            if(hook!=IntPtr.Zero) UnhookWindowsHookEx(hook);
            source.RemoveHook(Message);
        }
    }

    sealed class Destination {
        [StructLayout(LayoutKind.Sequential)]
        struct Focus {
            public int length,flags;
            public IntPtr active,control,capture,menu,move,caret;
            public int a,b,c,d;
        }
        [StructLayout(LayoutKind.Explicit,Size=40)]
        struct Stroke {
            [FieldOffset(0)] public int type;
            [FieldOffset(8)] public ushort key;
            [FieldOffset(12)] public int flags;
        }
        [DllImport("user32")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32")] static extern uint GetWindowThreadProcessId(IntPtr h,out int pid);
        [DllImport("user32")] static extern bool GetGUIThreadInfo(uint id,ref Focus target);
        [DllImport("user32")] public static extern uint GetClipboardSequenceNumber();
        [DllImport("user32")] static extern uint SendInput(uint count,Stroke[] list,int size);
        readonly IntPtr window,control;
        readonly int process;
        public readonly uint Sequence;
        public bool Valid {get;private set;}
        public Destination() {
            Sequence=GetClipboardSequenceNumber();
            window=GetForegroundWindow();
            if(window==IntPtr.Zero) return;
            var thread=GetWindowThreadProcessId(window,out process);
            var state=new Focus {length=Marshal.SizeOf(typeof(Focus))};
            if(thread==0 || !GetGUIThreadInfo(thread,ref state) || state.control==IntPtr.Zero) return;
            control=state.control;
            try {
                using(var p=Process.GetProcessById(process)) Valid=Allowed(p.ProcessName);
            } catch(Exception) { Valid=false; }
        }
        internal static bool Allowed(string name) {
            return String.Equals(name,"ChatGPT",StringComparison.OrdinalIgnoreCase) ||
                   String.Equals(name,"Codex",StringComparison.OrdinalIgnoreCase);
        }
        public void Check() {
            if(!Valid) return;
            var state=new Focus {length=Marshal.SizeOf(typeof(Focus))};
            int pid;
            var tid=GetWindowThreadProcessId(window,out pid);
            Valid=GetForegroundWindow()==window && tid!=0 && pid==process &&
                GetGUIThreadInfo(tid,ref state) && state.control==control;
        }
        public static void Copy(string file) {
            Clipboard.SetFileDropList(new StringCollection {file});
        }
        public bool TryPaste(string file,uint expected) {
            try {
                if(!Valid || expected==0 || expected!=GetClipboardSequenceNumber()) return false;
                var list=Clipboard.GetFileDropList();
                if(list.Count!=1 || !String.Equals(file,list[0],StringComparison.OrdinalIgnoreCase)) return false;
                foreach(int key in new[]{1,16,17,18,86,91,92}) if(Buttons.GetAsyncKeyState(key)<0) return false;
                Check();
                if(!Valid || expected!=GetClipboardSequenceNumber()) return false;
                Stroke[] keys={new Stroke{type=1,key=17},new Stroke{type=1,key=86},
                    new Stroke{type=1,key=86,flags=2},new Stroke{type=1,key=17,flags=2}};
                return SendInput(4,keys,Marshal.SizeOf(typeof(Stroke)))==4;
            } catch(Exception) {return false;}
        }
    }
}
