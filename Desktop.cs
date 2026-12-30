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
        readonly DispatcherTimer health=new DispatcherTimer {Interval=TimeSpan.FromSeconds(1)};
        System.Drawing.Point previous;
        bool received;
        internal static bool NeedsRepair(bool moved,bool eventSeen) {
            return moved && !eventSeen;
        }
        void CheckMouse(object sender,EventArgs args) {
            var current=System.Windows.Forms.Cursor.Position;
            if(NeedsRepair(current!=previous,received)) {
                var fresh=SetWindowsHookExW(14,handler,GetModuleHandleW(IntPtr.Zero),0);
                if(fresh!=IntPtr.Zero) {
                    UnhookWindowsHookEx(hook);
                    hook=fresh;
                    held=0;
                }
            }
            previous=current;
            received=false;
        }
        public Buttons(Window window,Action trigger) {
            source=HwndSource.FromHwnd(new WindowInteropHelper(window).Handle);
            source.AddHook(Message);
            handler=Mouse; health.Tick+=CheckMouse;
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
            if(value>2) {
                health.Stop();
                if(hook!=IntPtr.Zero) { UnhookWindowsHookEx(hook); hook=IntPtr.Zero; }
            } else {
                previous=System.Windows.Forms.Cursor.Position;
                health.Start();
            }
            held=0;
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
            received=true; int m=msg.ToInt32();
            if(code>=0 && (m==0x20B || m==0x20C)) {
                int button=(int)(ushort)Marshal.ReadInt16(info,10);
                if(m==0x20C && held==button) {
                    held=0;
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
            health.Stop(); health.Tick-=CheckMouse; source.RemoveHook(Message);
        }
    }

    public enum PasteStyle { File, Path, Manual }
    public class PasteProfiles {
        public PasteStyle OpenAI, Claude, DSH, T3, Antigravity;
        internal static readonly string[] Titles={"ChatGPT / Codex","Claude","DeepSeek Harness (DSH)","T3 Code","Antigravity"};
        internal static int Identify(string name) {
            switch((name??"").ToLowerInvariant()) {
                case "chatgpt": case "codex":return 0;
                case "claude":return 1;
                case "deepseek harness":return 2;
                case "t3 code (beta)":case "t3 code":case "t3code":return 3;
                case "antigravity":return 4;
                default:return -1;
            }
        }
        internal PasteStyle For(int client) {
            switch(client) {
                case 0:return OpenAI;
                case 1:return Claude;
                case 2:return DSH;
                case 3:return T3;
                case 4:return Antigravity;
                default:return PasteStyle.Manual;
            }
        }
        internal void Set(int client,PasteStyle style) {
            switch(client) {
                case 0:OpenAI=style;break;
                case 1:Claude=style;break;
                case 2:DSH=style;break;
                case 3:T3=style;break;
                case 4:Antigravity=style;break;
            }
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
        public readonly int Client=-1;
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
                using(var p=Process.GetProcessById(process)) Client=PasteProfiles.Identify(p.ProcessName);
                Valid=Client>=0;
            } catch(Exception) { Valid=false; }
        }
        internal static bool Allowed(string name) {
            return PasteProfiles.Identify(name)>=0;
        }
        public void Check() {
            if(!Valid) return;
            var state=new Focus {length=Marshal.SizeOf(typeof(Focus))};
            int pid;
            var tid=GetWindowThreadProcessId(window,out pid);
            Valid=GetForegroundWindow()==window && tid!=0 && pid==process &&
                GetGUIThreadInfo(tid,ref state) && state.control==control;
        }
        public static void Copy(string file,PasteStyle mode=PasteStyle.File) {
            if(mode==PasteStyle.Path) Clipboard.SetText(file);
            else Clipboard.SetFileDropList(new StringCollection {file});
        }
        public bool TryPaste(string file,uint expected,PasteStyle mode) {
            try {
                if(!Valid || mode==PasteStyle.Manual || expected==0 || expected!=GetClipboardSequenceNumber()) return false;
                if(mode==PasteStyle.Path) {
                    if(Clipboard.GetText()!=file) return false;
                } else {
                    var list=Clipboard.GetFileDropList();
                    if(list.Count!=1 || !String.Equals(file,list[0],StringComparison.OrdinalIgnoreCase)) return false;
                }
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
