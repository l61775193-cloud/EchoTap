using System;
using System.Runtime.InteropServices;

namespace EchoTap {
    public enum PlaybackMode { Reduce, Mute, Keep }

    // Hold the original render endpoint until stop, even if the default changes.
    sealed class Playback : IDisposable {
        [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
        class Enumerator {}
        [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface Devices {
            void EnumAudioEndpoints();
            void GetDefaultAudioEndpoint(int flow,int role,out Device endpoint);
        }
        [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface Device {
            void Activate(ref Guid iid,int context,IntPtr parameters,[MarshalAs(UnmanagedType.IUnknown)] out object result);
        }
        [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface Volume {
            void RegisterControlChangeNotify();
            void UnregisterControlChangeNotify();
            void GetChannelCount();
            void SetMasterVolumeLevel();
            void SetMasterVolumeLevelScalar(float value,IntPtr context);
            void GetMasterVolumeLevel();
            void GetMasterVolumeLevelScalar(out float value);
        }
        Volume endpoint;
        float original,applied;
        bool changed;
        internal static float Target(float initial,PlaybackMode mode) {
            return mode==PlaybackMode.Reduce ? initial*.2f : mode==PlaybackMode.Mute ? 0f : initial;
        }
        internal static bool Unchanged(float current,float requested) {
            return Math.Abs(current-requested)<.0001f;
        }
        internal float Read() {
            float value;
            endpoint.GetMasterVolumeLevelScalar(out value);
            return value;
        }
        internal void Begin(PlaybackMode mode) {
            if(mode==PlaybackMode.Keep) return;
            Device device=null;
            Devices devices=null;
            try {
                devices=(Devices)new Enumerator();
                devices.GetDefaultAudioEndpoint(0,1,out device); // eRender, eMultimedia
                Guid iid=typeof(Volume).GUID;
                object result;
                device.Activate(ref iid,23,IntPtr.Zero,out result);
                endpoint=(Volume)result;
                original=Read();
                applied=Target(original,mode);
                if(original==applied) return;
                endpoint.SetMasterVolumeLevelScalar(applied,IntPtr.Zero);
                changed=true;
                applied=Read(); // Allow hardware to round to a supported step.
            } finally {
                if(device!=null) Marshal.ReleaseComObject(device);
                if(devices!=null) Marshal.ReleaseComObject(devices);
            }
        }
        public void Dispose() {
            if(endpoint==null) return;
            try {
                // Respect manual volume changes made during the recording.
                if(changed && Unchanged(Read(),applied))
                    endpoint.SetMasterVolumeLevelScalar(original,IntPtr.Zero);
            } catch(COMException) { /* Original device disconnected. */ }
            finally {
                changed=false;
                Marshal.ReleaseComObject(endpoint);
                endpoint=null;
            }
        }
    }
}
