using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

namespace EchoTap {
    // Poll a ring of WinMM buffers on the UI timer. No calls into managed code
    // from multimedia callbacks, no per-sample allocations.
    sealed class Capture : IDisposable {
        [StructLayout(LayoutKind.Sequential, Pack=2)]
        struct Format {
            public ushort codec, channels;
            public uint rate, bytesPerSecond;
            public ushort align, bits, extra;
        }
        [StructLayout(LayoutKind.Sequential)]
        struct Header {
            public IntPtr data;
            public int length, written;
            public IntPtr tag;
            public int flags, loops;
            public IntPtr next, reserved;
        }
        [DllImport("winmm")] static extern int waveInOpen(out IntPtr dev, uint id, ref Format fmt, IntPtr callback, IntPtr arg, uint options);
        [DllImport("winmm")] static extern int waveInPrepareHeader(IntPtr dev, IntPtr h, int size);
        [DllImport("winmm")] static extern int waveInUnprepareHeader(IntPtr dev, IntPtr h, int size);
        [DllImport("winmm")] static extern int waveInAddBuffer(IntPtr dev, IntPtr h, int size);
        [DllImport("winmm")] static extern int waveInStart(IntPtr dev);
        [DllImport("winmm")] static extern int waveInReset(IntPtr dev);
        [DllImport("winmm")] static extern int waveInClose(IntPtr dev);
        [DllImport("winmm")] public static extern uint waveInGetNumDevs();
        [DllImport("winmm", CharSet=CharSet.Unicode)] static extern int waveInGetDevCapsW(UIntPtr id, IntPtr caps, int count);
        public static string DeviceName(int id) {
            IntPtr p=Marshal.AllocHGlobal(80);
            try { return waveInGetDevCapsW((UIntPtr)(uint)id,p,80)==0 ? Marshal.PtrToStringUni(IntPtr.Add(p,8)) : "麦克风 "+id; }
            finally { Marshal.FreeHGlobal(p); }
        }
        const int block=4410;
        static readonly int size=Marshal.SizeOf(typeof(Header));
        readonly List<IntPtr> ring=new List<IntPtr>();
        readonly byte[] chunk=new byte[block];
        readonly MemoryStream pcm=new MemoryStream();
        IntPtr device;
        int head;
        public int Peak {get;private set;}
        public double Seconds { get { return pcm.Length/88200.0; } }
        static void Require(int result) {
            if(result!=0) throw new IOException("麦克风不可用，请检查设备和权限 ("+result+")");
        }
        public Capture(int id) {
            var fmt=new Format {codec=1,channels=1,rate=44100,bytesPerSecond=88200,align=2,bits=16};
            Require(waveInOpen(out device,unchecked((uint)id),ref fmt,IntPtr.Zero,IntPtr.Zero,0));
            try {
                for(int i=0;i<32;i++){
                    var h=Marshal.AllocHGlobal(size+block);
                    ring.Add(h);
                    Marshal.StructureToPtr(new Header {data=IntPtr.Add(h,size),length=block},h,false);
                    Require(waveInPrepareHeader(device,h,size));
                    Require(waveInAddBuffer(device,h,size));
                }
                Require(waveInStart(device));
            } catch { Dispose(); throw; }
        }
        public void Read(bool finishing=false) {
            if(finishing) Require(waveInReset(device));
            Peak=0;
            for(int n=0;n<ring.Count;n++){
                var ptr=ring[head];
                var h=(Header)Marshal.PtrToStructure(ptr,typeof(Header));
                if((h.flags & 1)==0) break;
                Marshal.Copy(h.data,chunk,0,h.written);
                pcm.Write(chunk,0,h.written);
                for(int i=0;i+1<h.written;i+=2) Peak=Math.Max(Peak,Math.Abs((int)BitConverter.ToInt16(chunk,i)));
                if(!finishing) Require(waveInAddBuffer(device,ptr,size));
                head=(head+1)%ring.Count;
            }
        }
        public byte[] Finish() { Read(true); return pcm.ToArray(); }
        public void Dispose() {
            if(device==IntPtr.Zero) return;
            waveInReset(device);
            foreach(var p in ring) {
                if(waveInUnprepareHeader(device,p,size)!=33) Marshal.FreeHGlobal(p);
            }
            waveInClose(device);
            device=IntPtr.Zero;
            pcm.Dispose();
        }
    }

    static class Library {
        public static string Folder=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"recordings");
        public static IEnumerable<string> Files() {
            if(!Directory.Exists(Folder)) return Enumerable.Empty<string>();
            return Directory.EnumerateFiles(Folder).Where(p=>p.EndsWith(".mp3") || p.EndsWith(".wav"))
                .OrderByDescending(p=>File.GetLastWriteTimeUtc(p)).ToArray();
        }
        public static string Encoder() {
            foreach(string dir in (Environment.GetEnvironmentVariable("PATH")??"").Split(';')) {
                var folder=dir.Trim().Trim('"');
                if(folder.Length<3 || folder[1]!=':' || folder[2]!='\\') continue;
                var path=Path.Combine(folder,"ffmpeg.exe");
                if(File.Exists(path)) return path;
            }
            return null;
        }
        public static string Save(byte[] bytes,bool mp3,bool limit) {
            Directory.CreateDirectory(Folder);
            string stem=Path.Combine(Folder,"EchoTap_"+DateTime.Now.ToString("yyyyMMdd_HHmmss_fff"));
            string wav=stem+".wav", result=wav;
            using(var writer=new BinaryWriter(File.Open(wav,FileMode.CreateNew,FileAccess.Write))) {
                writer.Write(Encoding.ASCII.GetBytes("RIFF"));
                writer.Write(bytes.Length+36);
                writer.Write(Encoding.ASCII.GetBytes("WAVEfmt "));
                writer.Write(16); writer.Write((short)1); writer.Write((short)1);
                writer.Write(44100); writer.Write(88200); writer.Write((short)2); writer.Write((short)16);
                writer.Write(Encoding.ASCII.GetBytes("data"));
                writer.Write(bytes.Length); writer.Write(bytes);
            }
            if(mp3) {
                string encoded=stem+".mp3";
                try {
                    string exe=Encoder();
                    if(exe!=null) {
                        var start=new ProcessStartInfo(exe,"-nostdin -v error -n -i \""+wav+"\" -codec:a libmp3lame -b:a 64k \""+encoded+"\""){
                            CreateNoWindow=true,UseShellExecute=false
                        };
                        using(var job=Process.Start(start)){
                            if(!job.WaitForExit(60000)) {job.Kill(); job.WaitForExit();}
                            else if(job.ExitCode==0 && new FileInfo(encoded).Length>0) result=encoded;
                        }
                        File.Delete(result==wav ? encoded : wav);
                    }
                } catch(Exception) { /* Keep the uncompressed file if encoding is unavailable. */ }
            }
            if(limit) {
                try {
                    foreach(var old in Files().Where(f=>System.Text.RegularExpressions.Regex.IsMatch(
                        Path.GetFileName(f),@"^EchoTap_\d{8}_\d{6}_\d{3}\.(mp3|wav)$")).Skip(20))
                        if((File.GetAttributes(old)&FileAttributes.ReparsePoint)==0) File.Delete(old);
                } catch(IOException) {} catch(UnauthorizedAccessException) {}
            }
            return result;
        }
    }
}
