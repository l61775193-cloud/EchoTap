using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Forms = System.Windows.Forms;
using System.Windows.Shapes;
using System.Windows.Input;
using System.Windows.Threading;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Serialization;
using System.Reflection;

[assembly: AssemblyTitle("EchoTap")]
[assembly: AssemblyProduct("EchoTap")]
[assembly: AssemblyVersion("2.0.2.0")]
[assembly: AssemblyFileVersion("2.0.2.0")]

namespace EchoTap {
    // One level per 50 ms of microphone input. The middle bar leads,
    // followed by the outer pairs. No sound data is retained here.
    sealed class WaveLevels {
        readonly double[] history=new double[5];
        static readonly int[] delay={4,2,0,1,3};
        static readonly double[] span={9,16,21,14,8};
        public double Level { get { return history[0]; } }
        public double Height(int index) { return 4.2+span[index]*history[delay[index]]; }
        public void Push(int peak) {
            double amplitude=Math.Max(0,Math.Min(1,Math.Log10(Math.Max(1,peak)/110.0)/2.08));
            Array.Copy(history,0,history,1,4);
            history[0]+=(amplitude-history[0])*(amplitude > history[0] ? .67 : .28);
        }
    }

    sealed class WaveMeter : StackPanel {
        readonly WaveLevels levels=new WaveLevels();
        readonly Rectangle[] bars=new Rectangle[5];
        readonly TextBlock clock=new TextBlock {
            Text="0:00",FontSize=11,FontFamily=new FontFamily("Segoe UI"),
            FontWeight=FontWeights.SemiBold,Foreground=Brushes.White,
            HorizontalAlignment=HorizontalAlignment.Center
        };
        public WaveMeter() {
            VerticalAlignment=VerticalAlignment.Center;
            HorizontalAlignment=HorizontalAlignment.Center;
            var strip=new StackPanel {Orientation=Orientation.Horizontal,Height=26};
            for(int i=0;i<bars.Length;i++) {
                bars[i]=new Rectangle {Width=4.2,Height=4.2,RadiusX=2.1,RadiusY=2.1,
                    VerticalAlignment=VerticalAlignment.Center,Fill=Brushes.White,
                    Margin=new Thickness(1.35,0,1.35,0)};
                strip.Children.Add(bars[i]);
            }
            Children.Add(strip);
            Children.Add(clock);
        }
        public double Update(int peak,string stamp) {
            levels.Push(peak);
            for(int i=0;i<bars.Length;i++) bars[i].Height=levels.Height(i);
            if(clock.Text!=stamp) clock.Text=stamp;
            return levels.Level;
        }
    }

    public class Options {
        public double X=-1,Y=-1;
        public int Button=2,Device=-1;
        public bool Paste=true,Copy=true,Mp3=true,Limit=true;
        static readonly string path=System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"preferences.xml");
        public static Options Load() {
            try { using(var f=File.OpenRead(path)) return (Options)new XmlSerializer(typeof(Options)).Deserialize(f); }
            catch(Exception) {return new Options();}
        }
        public void Store() {
            try { using(var f=File.Create(path)) new XmlSerializer(typeof(Options)).Serialize(f,this); }
            catch(IOException) {} catch(UnauthorizedAccessException) {}
        }
    }

    sealed class Widget : Window {
        readonly Options prefs;
        readonly Border disc=new Border {CornerRadius=new CornerRadius(40),Width=56,Height=56};
        readonly Ellipse pulse=new Ellipse {Fill=Ink("#8973FF"),Opacity=.30,Visibility=Visibility.Hidden};
        WaveMeter meter;
        readonly DispatcherTimer timer=new DispatcherTimer {Interval=TimeSpan.FromMilliseconds(50)};
        readonly DispatcherTimer dismiss=new DispatcherTimer();
        readonly Forms.NotifyIcon tray=new Forms.NotifyIcon();
        readonly ScaleTransform zoom=new ScaleTransform();
        int transition;
        readonly MediaPlayer player=new MediaPlayer();
        readonly ContextMenu choices=new ContextMenu();
        readonly TextBlock status=new TextBlock {Foreground=Brushes.White,TextWrapping=TextWrapping.Wrap,MaxWidth=340};
        readonly StackPanel rows=new StackPanel();
        readonly Window panel;
        readonly Button action=new Button();
        readonly Button settings=new Button();
        Buttons buttons;
        Capture capture;
        Destination target;
        bool saving,dragged,quitting;
        Point origin;
        string last;
        static Brush Ink(string code) {return (Brush)new BrushConverter().ConvertFromString(code);}
        static Brush Fade(string top,string bottom) {
            return new LinearGradientBrush((Color)ColorConverter.ConvertFromString(top),(Color)ColorConverter.ConvertFromString(bottom),65);
        }
        static TextBlock Label(string text,int size,Brush ink) {
            return new TextBlock {Text=text,FontSize=size,Foreground=ink,VerticalAlignment=VerticalAlignment.Center,FontWeight=FontWeights.SemiBold};
        }
        static void SetButton(Button b,string title,Action click,bool main=false) {
            b.Content=title; b.Foreground=Brushes.White; b.Background=Ink(main?"#6653DA":"#333448");
            b.Padding=new Thickness(11,7,11,7); b.Margin=new Thickness(0,0,6,0);
            b.BorderThickness=new Thickness(0); b.Cursor=Cursors.Hand;
            b.Click+=delegate {click();};
        }
        static Button Cmd(string text,Action call) {var b=new Button();SetButton(b,text,call);return b;}
        public Widget(Options options) {
            prefs=options;
            WindowStyle=WindowStyle.None; AllowsTransparency=true; Background=Brushes.Transparent;
            Width=Height=76; Topmost=true; ShowInTaskbar=false; ShowActivated=false; Title="EchoTap";
            var area=SystemParameters.WorkArea;
            Left=prefs.X<0?area.Right-110:Math.Max(area.Left,Math.Min(prefs.X,area.Right-Width));
            Top=prefs.Y<0?area.Bottom-152:Math.Max(area.Top,Math.Min(prefs.Y,area.Bottom-Height));
            var layout=new Grid();
            layout.Children.Add(pulse);layout.Children.Add(disc);
            Content=layout; Cursor=Cursors.Hand;
            layout.RenderTransformOrigin=new Point(.5,.5);
            layout.RenderTransform=zoom;
            disc.Effect=new System.Windows.Media.Effects.DropShadowEffect {BlurRadius=9,ShadowDepth=2,Opacity=.23};
            disc.MouseLeftButtonDown+=(s,e)=>{origin=PointToScreen(e.GetPosition(this)); dragged=false; disc.CaptureMouse();};
            disc.MouseMove+=(s,e)=>{
                if(!disc.IsMouseCaptured || e.LeftButton!=MouseButtonState.Pressed) return;
                var delta=PointToScreen(e.GetPosition(this))-origin;
                if(!dragged && delta.Length<4) return;
                dragged=true;origin+=delta;
                delta=PresentationSource.FromVisual(this).CompositionTarget.TransformFromDevice.Transform(delta);
                Left+=delta.X; Top+=delta.Y;
            };
            disc.MouseLeftButtonUp+=delegate {
                if(!disc.IsMouseCaptured) return;
                disc.ReleaseMouseCapture();
                if(dragged) {prefs.X=Left;prefs.Y=Top;prefs.Store();}
                else if(panel.IsVisible) panel.Hide(); else OpenPanel();
            };
            disc.ContextMenu=choices;
            choices.Opened+=delegate {BuildMenu();};
            panel=MakePanel();
            player.MediaEnded+=delegate {player.Close();last=null;};
            player.MediaFailed+=delegate {last=null;status.Text="无法试听，请在录音目录中打开。";};
            timer.Tick+=delegate {Tick();};
            dismiss.Tick+=delegate {
                dismiss.Stop();
                int ticket=++transition;
                var fade=new DoubleAnimation(0,TimeSpan.FromMilliseconds(240));
                fade.Completed+=delegate {
                    if(ticket==transition && !quitting && capture==null && !saving) Hide();
                };
                BeginAnimation(OpacityProperty,fade);
            };
            Closing+=(s,e)=>{
                if(saving){e.Cancel=true;return;}
                if(capture!=null && !quitting){e.Cancel=true; Toggle();return;}
                quitting=true; timer.Stop(); dismiss.Stop(); player.Close();
                tray.Visible=false;
                if(tray.ContextMenu!=null) tray.ContextMenu.Dispose();
                if(tray.Icon!=null) tray.Icon.Dispose();
                tray.Dispose();
                panel.Close();
                if(buttons!=null) buttons.Dispose();
                if(capture!=null) capture.Dispose();
            };
            status.Text="按录音键开始说话，再按一次结束。";
        }
        public void Start() {
            // Keep the native handle for hotkeys, without showing a window at startup.
            new System.Windows.Interop.WindowInteropHelper(this).EnsureHandle();
            buttons=new Buttons(this,Toggle);
            tray.Icon=System.Drawing.Icon.ExtractAssociatedIcon(Assembly.GetExecutingAssembly().Location);
            tray.Text="EchoTap · 单击打开录音面板";
            tray.MouseClick+=(s,e)=>{if(e.Button==Forms.MouseButtons.Left) OpenPanel();};
            var menu=new Forms.ContextMenu();
            menu.MenuItems.Add("录音面板与设置",delegate {OpenPanel();});
            menu.MenuItems.Add("打开录音目录",delegate {ShowFolder();});
            menu.MenuItems.Add("退出 EchoTap",delegate {Dispatcher.BeginInvoke(new Action(Close));});
            tray.ContextMenu=menu;
            tray.Visible=true;
            if(!buttons.Choose(prefs.Button)) {
                Report("按键被占用，请在设置里换一个。","!",false);
                OpenPanel();
            }
        }
        void Reveal() {
            bool animate=!IsVisible || dismiss.IsEnabled || Opacity<1;
            ++transition;
            dismiss.Stop();
            BeginAnimation(OpacityProperty,null);
            if(!animate) return;
            var time=TimeSpan.FromMilliseconds(160);
            var scale=new DoubleAnimation(.83,1,time) {EasingFunction=new QuadraticEase {EasingMode=EasingMode.EaseOut}};
            zoom.BeginAnimation(ScaleTransform.ScaleXProperty,scale);
            zoom.BeginAnimation(ScaleTransform.ScaleYProperty,scale);
            BeginAnimation(OpacityProperty,new DoubleAnimation(0,1,time));
            if(!IsVisible) Show();
        }
        void StartMeter() {
            disc.Background=Fade("#9687FF","#503BCD");
            disc.Child=meter=new WaveMeter();
            pulse.Width=pulse.Height=60;
            pulse.Visibility=Visibility.Visible;
            Reveal();
        }
        void MeterFrame(int peak,string stamp) {
            double level=meter.Update(peak,stamp);
            pulse.Width=pulse.Height=60+14*level;
            pulse.Opacity=.17+.18*level;
        }
        void Badge(string text,bool ok) {
            pulse.Visibility=Visibility.Hidden;
            disc.Background=ok?Fade("#2BB98F","#167A73"):Fade("#FF785D","#D63051");
            var l=Label(text,text.Length>4?13:18,Brushes.White);
            l.HorizontalAlignment=HorizontalAlignment.Center; disc.Child=l;
            Reveal();
        }
        void Report(string text,string sign,bool ok) {
            status.Text=text; ToolTip=text; Badge(sign,ok);
            dismiss.Interval=TimeSpan.FromMilliseconds(ok?650:2400);
            dismiss.Start();
        }
        Window MakePanel() {
            var w=new Window {Title="EchoTap 2.0",WindowStyle=WindowStyle.None,AllowsTransparency=true,Background=Brushes.Transparent,
                Width=396,Height=428,Topmost=true,ShowInTaskbar=false,ResizeMode=ResizeMode.NoResize};
            var stack=new StackPanel();
            w.Content=new Border {Child=stack,CornerRadius=new CornerRadius(18),Background=Ink("#191A26"),Padding=new Thickness(18),
                BorderBrush=Ink("#424258"),BorderThickness=new Thickness(1)};
            var header=new DockPanel();
            var close=Cmd("收起",w.Hide);DockPanel.SetDock(close,Dock.Right);header.Children.Add(close);
            var title=Label("EchoTap  2.0",20,Brushes.White);
            title.MouseLeftButtonDown+=delegate {w.DragMove();};
            header.Children.Add(title); stack.Children.Add(header);
            status.Margin=new Thickness(0,12,0,12); status.Height=38; status.Foreground=Ink("#C9C8E9");stack.Children.Add(status);
            var tools=new StackPanel {Orientation=Orientation.Horizontal};
            SetButton(action,"开始录音",Toggle,true);
            SetButton(settings,"设置",()=>{choices.PlacementTarget=settings; choices.IsOpen=true;});
            tools.Children.Add(action); tools.Children.Add(settings); tools.Children.Add(Cmd("录音目录",ShowFolder));stack.Children.Add(tools);
            var recent=Label("最近录音   ·   拖入聊天框或点击复制",13,Ink("#AFAECD")); recent.Margin=new Thickness(0,20,0,8);stack.Children.Add(recent);
            stack.Children.Add(new ScrollViewer {Content=rows,Height=206,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
            w.KeyDown+=(s,e)=>{if(e.Key==Key.Escape) w.Hide();};
            w.Closing+=(s,e)=>{if(!quitting){e.Cancel=true;w.Hide();}};
            w.IsVisibleChanged+=delegate {if(!w.IsVisible) {player.Close();last=null;}};
            return w;
        }
        void OpenPanel() {
            Refresh();
            var r=SystemParameters.WorkArea;
            panel.Left=Math.Max(r.Left,Math.Min(Left+Width-panel.Width,r.Right-panel.Width));
            panel.Top=Math.Max(r.Top,Math.Min(Top>panel.Height+10?Top-panel.Height-6:Top+Height,r.Bottom-panel.Height));
            panel.Show(); panel.Activate();
        }
        void Refresh() {
            rows.Children.Clear();
            try {
                foreach(var path in Library.Files().Take(20)) {
                    var row=new DockPanel {Margin=new Thickness(0,3,0,3)};
                    var copy=Cmd("复制",()=>{try { Destination.Copy(path);status.Text="已复制录音";}catch(Exception){status.Text="剪贴板繁忙，请拖入录音。";}});
                    var play=Cmd("试听",()=>{
                        if(capture!=null) return;
                        if(last==path){player.Close();last=null;return;}
                        last=path;player.Open(new Uri(path));player.Play();
                    });
                    DockPanel.SetDock(copy,Dock.Right);DockPanel.SetDock(play,Dock.Right);
                    row.Children.Add(copy);row.Children.Add(play);
                    var name=Label(File.GetLastWriteTime(path).ToString("MM/dd  HH:mm:ss")+"   "+System.IO.Path.GetExtension(path).Substring(1).ToUpperInvariant(),13,Brushes.White);
                    name.Cursor=Cursors.Hand;
                    name.MouseMove+=(s,e)=>{
                        if(e.LeftButton==MouseButtonState.Pressed && File.Exists(path))
                            DragDrop.DoDragDrop(name,new DataObject(DataFormats.FileDrop,new string[]{path}),DragDropEffects.Copy);
                    };
                    row.Children.Add(name);rows.Children.Add(row);
                }
                if(rows.Children.Count==0) rows.Children.Add(Label("录音完成后会显示在这里。",13,Brushes.LightGray));
            }catch(IOException){status.Text="暂时无法读取录音。";}
        }
        void ShowFolder() {
            try { Directory.CreateDirectory(Library.Folder);Process.Start("explorer.exe","\""+Library.Folder+"\""); }
            catch(Exception) {status.Text="无法打开目录。";}
        }
        MenuItem Item(string label,Action call,bool selected=false) {
            var item=new MenuItem {Header=label,IsChecked=selected};
            item.Click+=delegate {call(); prefs.Store();};
            return item;
        }
        void BuildMenu() {
            choices.Items.Clear();
            choices.Items.Add(Item("打开录音面板",OpenPanel));
            var key=new MenuItem {Header="录音按键",IsEnabled=capture==null && !saving};
            foreach(int code in new[]{1,2,117,118,119,120,121,122,123})
                key.Items.Add(Item(code<=2?"鼠标侧键 "+code:"F"+(code-111),()=>{
                    if(buttons.Choose(code)) prefs.Button=code;
                    else Report("按键被占用，保留原设置。","!",false);
                },prefs.Button==code));
            choices.Items.Add(key);
            var input=new MenuItem {Header="麦克风",IsEnabled=capture==null};
            input.Items.Add(Item("系统默认",()=>prefs.Device=-1,prefs.Device<0));
            for(int i=0;i<Capture.waveInGetNumDevs();i++){
                int id=i;
                input.Items.Add(Item(Capture.DeviceName(i),()=>prefs.Device=id,prefs.Device==id));
            }
            choices.Items.Add(input);
            choices.Items.Add(Item("自动贴入 ChatGPT / Codex",()=>{prefs.Paste=!prefs.Paste;if(prefs.Paste)prefs.Copy=true;},prefs.Paste));
            choices.Items.Add(Item("自动复制文件",()=>{prefs.Copy=!prefs.Copy;if(!prefs.Copy)prefs.Paste=false;},prefs.Copy));
            choices.Items.Add(Item("优先保存 MP3",()=>prefs.Mp3=!prefs.Mp3,prefs.Mp3));
            choices.Items.Add(Item("仅保留最近 20 条新版录音",()=>prefs.Limit=!prefs.Limit,prefs.Limit));
            choices.Items.Add(Item("打开录音目录",ShowFolder));
            choices.Items.Add(new Separator());
            choices.Items.Add(Item("退出 EchoTap",Close));
        }
        void Tick() {
            if(target!=null) target.Check();
            if(capture==null) return;
            try {
                capture.Read();
                int t=(int)capture.Seconds;
                if(t>=1800){Toggle();return;}
                string stamp=(t/60)+":"+(t%60).ToString("00");
                MeterFrame(capture.Peak,stamp);
                status.Text="正在录音   "+stamp;
            } catch(Exception ex) {Release();Report(ex.Message,"!",false);}
        }
        void Release() {
            if(capture!=null) capture.Dispose();
            timer.Stop();capture=null;target=null;action.Content="开始录音";
        }
        async void Toggle() {
            if(saving || quitting) return;
            if(capture==null) {
                try {
                    player.Close();last=null;
                    target=new Destination();
                    capture=new Capture(prefs.Device);
                    ToolTip="录音中 · 再按一次结束";
                    StartMeter();timer.Start();
                    action.Content="停止录音";
                } catch(Exception ex){Release(); Report(ex.Message,"!",false);}
                return;
            }
            saving=true;action.IsEnabled=false;
            try {
                byte[] samples=capture.Finish();
                capture.Dispose();capture=null;
                if(samples.Length<17640) {Report("录音太短，未保存。","!",false);return;}
                Badge("···",true);status.Text="正在保存…";
                bool mp3=prefs.Mp3, limit=prefs.Limit;
                string file=await Task.Run(()=>Library.Save(samples,mp3,limit));
                if(panel.IsVisible) Refresh();
                bool copied=false,pasted=false;
                if(prefs.Copy && target.Sequence==Destination.GetClipboardSequenceNumber()) {
                    for(int i=0;i<3;i++) {
                        if(target.Sequence!=Destination.GetClipboardSequenceNumber()) break;
                        try {Destination.Copy(file); copied=true; break;}
                        catch(System.Runtime.InteropServices.ExternalException){}
                        await Task.Delay(45);
                    }
                    uint current=Destination.GetClipboardSequenceNumber();
                    if(copied && prefs.Paste && target.Valid){
                        await Task.Delay(85);
                        if(prefs.Paste) pasted=target.TryPaste(file,current);
                    }
                }
                Report(pasted?"已按 Ctrl+V，请检查附件。":copied?"已复制，可按 Ctrl+V。":"已保存，可从面板拖入。","✓",true);
            } catch(Exception ex) {Report(ex.Message,"!",false);}
            finally {Release();saving=false;action.IsEnabled=true;}
        }
    }

    static class Entry {
        [STAThread] static void Main() {
            bool first;
            // The old versions use this public Windows mutex name too. A second
            // mouse hook would otherwise compete with the first application.
            using(var mutex=new Mutex(false,@"Local\VoiceDrop_SingleInstance",out first)) {
                if(!first) {
                    MessageBox.Show("已有录音工具在运行。请先退出 EchoTap 或 VoiceDrop。","EchoTap");
                    return;
                }
                var app=new Application { ShutdownMode=ShutdownMode.OnMainWindowClose };
                var widget=new Widget(Options.Load());
                app.MainWindow=widget;
                widget.Start();
                app.Run();
            }
        }
    }
}


