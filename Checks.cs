using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Text;

namespace EchoTap {
    static class Checks {
        static void Check(bool ok,string label) {
            if(!ok) throw new Exception(label);
            Console.WriteLine("PASS  "+label);
        }
        static int Main() {
            string folder=Path.Combine(Path.GetTempPath(),"EchoTap-test-"+Guid.NewGuid().ToString("N"));
            try {
                var meter=new WaveLevels();
                meter.Push(0);
                double rest=meter.Height(2);
                meter.Push(30000);
                Check(meter.Height(2)>rest+10 && meter.Height(0)==rest,"voice attack and delayed outer bars");
                for(int i=0;i<8;i++) meter.Push(32768);
                Check(meter.Height(2)<=26 && meter.Height(4)>rest,"loud input stays in bounds");
                for(int i=0;i<26;i++) meter.Push(0);
                Check(meter.Height(2)<rest+.05 && meter.Height(0)<rest+.05,"silence settles");
                Check(Buttons.Take(2,2,false) && !Buttons.Take(2,1,false),"side button isolation");
                Check(!Buttons.Take(2,2,true),"shift bypass");
                Check(!Buttons.Take(120,2,false),"keyboard mode");
                Check(Destination.Allowed("ChatGPT") && Destination.Allowed("codex"),"chat applications");
                Check(!Destination.Allowed("ChatGPT-helper") && !Destination.Allowed("Explorer"),"other applications");
                Library.Folder=folder;
                var samples=new byte[88200];
                for(int i=0;i<samples.Length;i+=2) {
                    var v=(short)(Math.Sin(i*Math.PI*440/44100)*16384);
                    samples[i]=(byte)v; samples[i+1]=(byte)(v>>8);
                }
                var path=Library.Save(samples,false,false);
                var wav=File.ReadAllBytes(path);
                Check(wav.Length==88244 && Encoding.ASCII.GetString(wav,0,4)=="RIFF" &&
                      BitConverter.ToInt32(wav,24)==44100 && BitConverter.ToInt32(wav,40)==samples.Length,"WAV header");
                Check(wav.Skip(44).SequenceEqual(samples),"lossless samples");
                Thread.Sleep(20);
                string compressed=Library.Save(samples,true,true);
                Check(Library.Encoder()==null ? compressed.EndsWith(".wav") :
                      compressed.EndsWith(".mp3") && new FileInfo(compressed).Length>7000,"encoder selection");
                var extra=Path.Combine(folder,"external.wav");
                File.WriteAllBytes(extra,wav);
                for(int i=0;i<21;i++) { Thread.Sleep(15); Library.Save(samples,false,true); }
                Check(Library.Files().Count()==21 && File.Exists(extra),"retention protects unrelated files");
                return 0;
            } catch(Exception e) {Console.Error.WriteLine(e);return 1;}
            finally {
                if(Directory.Exists(folder)) {
                    foreach(var file in Directory.GetFiles(folder)) File.Delete(file);
                    Directory.Delete(folder);
                }
            }
        }
    }
}
