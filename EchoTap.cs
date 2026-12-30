using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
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
[assembly: AssemblyVersion("2.0.10.0")]
[assembly: AssemblyFileVersion("2.0.10.0")]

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

    // Two cascaded filters keep position and velocity continuous across audio blocks.
    sealed class Motion {
        double guide;
        public double Value {get;private set;}
        public Motion(double initial) {guide=Value=initial;}
        public double Advance(double target,double dt) {
            double step=Math.Max(0,dt)/(target>guide ? .041 : .061);
            double decay=Math.Exp(-step);
            Value=target+(Value-target+(guide-target)*step)*decay;
            guide=target+(guide-target)*decay;
            return Value;
        }
    }
    sealed class WaveMeter : StackPanel {
        readonly WaveLevels levels=new WaveLevels();
        readonly Motion halo=new Motion(0);
        readonly Motion[] smooth=new Motion[5];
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
                smooth[i]=new Motion(4.2);
                bars[i]=new Rectangle {Width=3.8,Height=4.2,RadiusX=1.9,RadiusY=1.9,
                    VerticalAlignment=VerticalAlignment.Center,Fill=Brushes.White,
                    Margin=new Thickness(1.35,0,1.35,0)};
                strip.Children.Add(bars[i]);
            }
            Children.Add(strip);
            Children.Add(clock);
        }
        public void Update(int peak,string stamp) {
            levels.Push(peak);
            if(clock.Text!=stamp) clock.Text=stamp;
        }
        public double Animate(double dt) {
            for(int i=0;i<bars.Length;i++)
                bars[i].Height=smooth[i].Advance(levels.Height(i),dt);
            return halo.Advance(levels.Level,dt);
        }
    }

    public class Options {
        public double X=-1,Y=-1;
        public int Button=2,Device=-1;
        public bool Paste=true,Copy=true,Mp3=true,Limit=true;
        public PasteProfiles Profiles=new PasteProfiles();
        public PlaybackMode PlaybackVolume=PlaybackMode.Reduce;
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
        readonly Ellipse pulse=new Ellipse {Fill=Ink("#8EAFC0"),Opacity=.14,Visibility=Visibility.Hidden};
        readonly Stopwatch animation=new Stopwatch();
        double previousTime;
        WaveMeter meter;
        readonly DispatcherTimer timer=new DispatcherTimer {Interval=TimeSpan.FromMilliseconds(50)};
        readonly DispatcherTimer resetBadge=new DispatcherTimer();
        readonly Forms.NotifyIcon tray=new Forms.NotifyIcon();
        readonly MediaPlayer player=new MediaPlayer();
        readonly ContextMenu choices=new ContextMenu();
        readonly TextBlock status=new TextBlock {Foreground=Brushes.White,TextWrapping=TextWrapping.Wrap,MaxWidth=340};
        readonly StackPanel rows=new StackPanel();
        readonly Window panel;
        readonly Button action=new Button();
        readonly Button settings=new Button();
        Buttons buttons;
        Capture capture;
        readonly Playback playback=new Playback();
        Destination target;
        bool saving,dragged,quitting;
        Point origin,dragStart;
        readonly TranslateTransform slide=new TranslateTransform();
        readonly DispatcherTimer dockTimer=new DispatcherTimer {Interval=TimeSpan.FromSeconds(2)};
        readonly DispatcherTimer panelTimer=new DispatcherTimer {Interval=TimeSpan.FromSeconds(5)};
        bool idle,transferring;
        Rect WorkArea() {
            var source=PresentationSource.FromVisual(this);
            if(source==null) return SystemParameters.WorkArea;
            var r=Forms.Screen.FromHandle(new System.Windows.Interop.WindowInteropHelper(this).Handle).WorkingArea;
            return Rect.Transform(new Rect(r.X,r.Y,r.Width,r.Height),source.CompositionTarget.TransformFromDevice);
        }
        void DockBall() {
            dockTimer.Stop();
            if(!idle || quitting || disc.IsMouseCaptured || choices.IsOpen) return;
            var r=WorkArea();
            bool right=Left+Width/2>=r.Left+r.Width/2;
            Left=right?r.Right-Width:r.Left;
            Top=Math.Max(r.Top,Math.Min(Top,r.Bottom-Height));
            slide.X=(right?1:-1)*((Width+disc.Width)/2-16);
        }
        void Expand() {
            dockTimer.Stop();
            slide.X=0;
        }
        void MoveBall(Vector delta) {
            var r=WorkArea();
            double x=dragStart.X+delta.X;
            Left=Math.Max(r.Left,Math.Min(x,r.Right-Width));
            Top=Math.Max(r.Top,Math.Min(dragStart.Y+delta.Y,r.Bottom-Height));
            slide.X=idle?Math.Max(-50,Math.Min(50,x-Left)):0;
        }
        void SchedulePanelClose() {
            panelTimer.Stop();
            if(!quitting && panel.IsVisible && !panel.IsMouseOver && !choices.IsOpen &&
               last==null && !transferring && capture==null && !saving) panelTimer.Start();
        }
        string last;
        static Brush Ink(string code) {return (Brush)new BrushConverter().ConvertFromString(code);}
        static Brush Fade(string top,string bottom) {
            return new LinearGradientBrush((Color)ColorConverter.ConvertFromString(top),(Color)ColorConverter.ConvertFromString(bottom),65);
        }
        static TextBlock Label(string text,int size,Brush ink) {
            return new TextBlock {Text=text,FontSize=size,Foreground=ink,VerticalAlignment=VerticalAlignment.Center,FontWeight=FontWeights.SemiBold};
        }
        static void SetButton(Button b,string title,Action click,bool main=false) {
            b.Content=title; b.Foreground=Brushes.White; b.Background=Ink(main?"#466879":"#303D49");
            b.Padding=new Thickness(11,7,11,7); b.Margin=new Thickness(0,0,6,0);
            b.BorderThickness=new Thickness(0); b.Cursor=Cursors.Hand;
            b.Click+=delegate {click();};
        }
        static Button Cmd(string text,Action call) {var b=new Button();SetButton(b,text,call);return b;}
        public Widget(Options options) {
            prefs=options;
            WindowStyle=WindowStyle.None; AllowsTransparency=true; Background=null;
            Width=Height=76; Topmost=true; ShowInTaskbar=false; ShowActivated=false; Title="EchoTap";
            var area=SystemParameters.WorkArea;
            Left=prefs.X<0?area.Right-110:Math.Max(area.Left,Math.Min(prefs.X,area.Right-Width));
            Top=prefs.Y<0?area.Bottom-152:Math.Max(area.Top,Math.Min(prefs.Y,area.Bottom-Height));
            var layout=new Grid();
            layout.Children.Add(pulse);layout.Children.Add(disc);
            Content=layout; Cursor=Cursors.Hand;
            disc.Effect=new System.Windows.Media.Effects.DropShadowEffect {BlurRadius=10,ShadowDepth=1,Opacity=.12};
            disc.RenderTransform=slide;
            dockTimer.Tick+=delegate {DockBall();};
            disc.MouseLeftButtonDown+=(s,e)=>{
                dockTimer.Stop();
                origin=PointToScreen(e.GetPosition(this));
                dragStart=new Point(Left+slide.X,Top);
                dragged=false; disc.CaptureMouse();
            };
            disc.LostMouseCapture+=delegate {if(idle && !quitting) dockTimer.Start();};
            disc.MouseMove+=(s,e)=>{
                if(!disc.IsMouseCaptured || e.LeftButton!=MouseButtonState.Pressed) return;
                var delta=PointToScreen(e.GetPosition(this))-origin;
                if(!dragged && delta.Length<4) return;
                dragged=true;
                delta=PresentationSource.FromVisual(this).CompositionTarget.TransformFromDevice.Transform(delta);
                MoveBall(delta);
            };
            disc.MouseLeftButtonUp+=delegate {
                if(!disc.IsMouseCaptured) return;
                disc.ReleaseMouseCapture();
                if(dragged) {Expand(); if(idle) dockTimer.Start(); prefs.X=Left;prefs.Y=Top;prefs.Store();}
                else if(panel.IsVisible) panel.Hide(); else OpenPanel();
            };
            disc.ContextMenu=choices;
            choices.Opened+=delegate {panelTimer.Stop(); BuildMenu();};
            panel=MakePanel();
            choices.Closed+=delegate {SchedulePanelClose(); if(idle) dockTimer.Start();};
            panel.MouseEnter+=delegate {panelTimer.Stop();};
            panel.MouseLeave+=delegate {SchedulePanelClose();};
            panel.PreviewKeyDown+=delegate {SchedulePanelClose();};
            panelTimer.Tick+=delegate {
                panelTimer.Stop();
                if(!panel.IsMouseOver && !choices.IsOpen && last==null && !transferring &&
                   capture==null && !saving && !panel.IsMouseCaptureWithin) panel.Hide();
                else SchedulePanelClose();
            };
            player.MediaEnded+=delegate {player.Close();last=null;SchedulePanelClose();};
            player.MediaFailed+=delegate {last=null;SchedulePanelClose();status.Text="无法试听，请在录音目录中打开。";};
            timer.Tick+=delegate {Tick();};
            resetBadge.Tick+=delegate {
                resetBadge.Stop();
                if(!quitting && capture==null && !saving) ShowIdle();
            };
            Closing+=(s,e)=>{
                if(saving){e.Cancel=true;return;}
                if(capture!=null && !quitting){e.Cancel=true; Toggle();return;}
                quitting=true; panelTimer.Stop(); dockTimer.Stop(); StopMotion(); timer.Stop(); resetBadge.Stop(); player.Close();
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
            Application.Current.Exit+=delegate {playback.Dispose();};
            Application.Current.SessionEnding+=delegate {playback.Dispose();};
            Application.Current.DispatcherUnhandledException+=delegate {playback.Dispose();};
            Show();
            ShowIdle();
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
        void ShowIdle() {
            ToolTip="单击打开录音面板 · 右键设置 · 拖动调整位置";
            disc.Background=Fade("#7692A1","#435F70");
            var bars=new StackPanel {Orientation=Orientation.Horizontal,
                HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center};
            foreach(int height in new[]{10,20,28,17,9})
                bars.Children.Add(new Rectangle {Width=4,Height=height,RadiusX=2,RadiusY=2,
                    Fill=Brushes.White,Margin=new Thickness(1.5,0,1.5,0),VerticalAlignment=VerticalAlignment.Center});
            disc.Child=bars; idle=true; DockBall();
        }
        void StartMeter() { idle=false; Expand(); panelTimer.Stop();
            StopMotion();
            disc.Background=Fade("#7692A1","#435F70");
            disc.Child=meter=new WaveMeter();
            pulse.Width=pulse.Height=60;
            pulse.Opacity=.12;
            pulse.Visibility=Visibility.Visible;
            previousTime=0;
            animation.Restart();
            CompositionTarget.Rendering+=RenderMeter;
            resetBadge.Stop();
        }
        void MeterFrame(int peak,string stamp) {
            meter.Update(peak,stamp);
        }
        void RenderMeter(object sender,EventArgs args) {
            double now=animation.Elapsed.TotalSeconds;
            double level=meter.Animate(now-previousTime);
            previousTime=now;
            pulse.Width=pulse.Height=60+7*level;
            pulse.Opacity=.12+.08*level;
        }
        void StopMotion() {
            CompositionTarget.Rendering-=RenderMeter;
            animation.Stop();
        }
        void Badge(string text,bool ok) { idle=false; Expand();
            StopMotion();
            pulse.Visibility=Visibility.Hidden;
            disc.Background=ok?Fade("#6C9392","#426969"):Fade("#BC8072","#91584E");
            var l=Label(text,text.Length>4?13:18,Brushes.White);
            l.HorizontalAlignment=HorizontalAlignment.Center; disc.Child=l;
            resetBadge.Stop();
        }
        void Report(string text,string sign,bool ok) {
            status.Text=text; ToolTip=text; Badge(sign,ok);
            resetBadge.Interval=TimeSpan.FromMilliseconds(ok?650:2400);
            resetBadge.Start();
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
            w.IsVisibleChanged+=delegate {if(!w.IsVisible) {panelTimer.Stop();player.Close();last=null;}};
            return w;
        }
        void OpenPanel() {
            Refresh();
            var r=WorkArea();
            panel.Left=Math.Max(r.Left,Math.Min(Left+Width-panel.Width,r.Right-panel.Width));
            panel.Top=Math.Max(r.Top,Math.Min(Top>panel.Height+10?Top-panel.Height-6:Top+Height,r.Bottom-panel.Height));
            panel.Show(); panel.Activate(); SchedulePanelClose();
        }
        void Refresh() {
            rows.Children.Clear();
            try {
                foreach(var path in Library.Files().Take(20)) {
                    var row=new DockPanel {Margin=new Thickness(0,3,0,3)};
                    var copy=Cmd("复制",()=>{try { Destination.Copy(path);status.Text="已复制录音";}catch(Exception){status.Text="剪贴板繁忙，请拖入录音。";}});
                    var play=Cmd("试听",()=>{
                        if(capture!=null) return;
                        if(last==path){player.Close();last=null;SchedulePanelClose();return;}
                        panelTimer.Stop();last=path;player.Open(new Uri(path));player.Play();
                    });
                    DockPanel.SetDock(copy,Dock.Right);DockPanel.SetDock(play,Dock.Right);
                    row.Children.Add(copy);row.Children.Add(play);
                    var name=Label(File.GetLastWriteTime(path).ToString("MM/dd  HH:mm:ss")+"   "+System.IO.Path.GetExtension(path).Substring(1).ToUpperInvariant(),13,Brushes.White);
                    name.Cursor=Cursors.Hand;
                    name.MouseMove+=(s,e)=>{
                        if(e.LeftButton==MouseButtonState.Pressed && File.Exists(path))
                        {
                            transferring=true; panelTimer.Stop();
                            try {DragDrop.DoDragDrop(name,new DataObject(DataFormats.FileDrop,new string[]{path}),DragDropEffects.Copy);}
                            finally {transferring=false; SchedulePanelClose();}
                        }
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
            var sound=new MenuItem {Header="录音时的系统音量",IsEnabled=capture==null};
            foreach(PlaybackMode mode in Enum.GetValues(typeof(PlaybackMode))) {
                string label=mode==PlaybackMode.Reduce?"降低 80%":mode==PlaybackMode.Mute?"静音":"保持不变";
                sound.Items.Add(Item(label,()=>prefs.PlaybackVolume=mode,prefs.PlaybackVolume==mode));
            }
            choices.Items.Add(sound);
            choices.Items.Add(Item("自动贴入",()=>{prefs.Paste=!prefs.Paste;if(prefs.Paste)prefs.Copy=true;},prefs.Paste));
            var apps=new MenuItem {Header="按应用设置贴入方式",IsEnabled=!saving && capture==null};
            for(int i=0;i<PasteProfiles.Titles.Length;i++) {
                int id=i;
                var entry=new MenuItem {Header=PasteProfiles.Titles[id]};
                foreach(PasteStyle style in Enum.GetValues(typeof(PasteStyle))) {
                    string label=style==PasteStyle.File?"录音文件":style==PasteStyle.Path?"本机路径（含用户名）":"仅复制，不贴入";
                    entry.Items.Add(Item(label,()=>prefs.Profiles.Set(id,style),prefs.Profiles.For(id)==style));
                }
                apps.Items.Add(entry);
            }
            choices.Items.Add(apps);
            choices.Items.Add(Item("自动复制",()=>{prefs.Copy=!prefs.Copy;if(!prefs.Copy)prefs.Paste=false;},prefs.Copy));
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
                double before=capture.Seconds;
                capture.Read();
                if(capture.Seconds==before) return;
                int t=(int)capture.Seconds;
                if(t>=1800){Toggle();return;}
                string stamp=(t/60)+":"+(t%60).ToString("00");
                MeterFrame(capture.Peak,stamp);
                status.Text="正在录音   "+stamp;
            } catch(Exception ex) {Release();Report(ex.Message,"!",false);}
        }
        void Release() {
            playback.Dispose();
            if(capture!=null) capture.Dispose();
            timer.Stop();capture=null;target=null;action.Content="开始录音";
        }
        async void Toggle() {
            if(saving || quitting) return;
            if(capture==null) {
                try {
                    player.Close();last=null;
                    target=new Destination();
                    try {playback.Begin(prefs.PlaybackVolume);}
                    catch(System.Runtime.InteropServices.COMException) {playback.Dispose();}
                    capture=new Capture(prefs.Device);
                    ToolTip="录音中 · 再按一次结束";
                    StartMeter();timer.Start();
                    action.Content="停止录音";
                } catch(Exception ex){Release(); SchedulePanelClose(); Report(ex.Message,"!",false);}
                return;
            }
            saving=true;action.IsEnabled=false;
            try {
                byte[] samples=capture.Finish();
                playback.Dispose();
                capture.Dispose();capture=null;
                if(samples.Length<17640) {Report("录音太短，未保存。","!",false);return;}
                Badge("···",true);status.Text="正在保存…";
                bool mp3=prefs.Mp3, limit=prefs.Limit;
                string file=await Task.Run(()=>Library.Save(samples,mp3,limit));
                if(panel.IsVisible) Refresh();
                bool copied=false,pasted=false;
                target.Check();
                var mode=target.Valid && prefs.Paste ? prefs.Profiles.For(target.Client) : PasteStyle.Manual;
                try {
                if(prefs.Copy && target.Sequence==Destination.GetClipboardSequenceNumber()) {
                    for(int i=0;i<3;i++) {
                        if(target.Sequence!=Destination.GetClipboardSequenceNumber()) break;
                        try {Destination.Copy(file,mode); copied=true; break;}
                        catch(System.Runtime.InteropServices.ExternalException){}
                        await Task.Delay(45);
                    }
                    uint current=Destination.GetClipboardSequenceNumber();
                    if(copied && prefs.Paste && target.Valid && mode!=PasteStyle.Manual){
                        await Task.Delay(85);
                        if(prefs.Paste) pasted=target.TryPaste(file,current,mode);
                    }
                }
                } catch(System.Runtime.InteropServices.ExternalException) {pasted=false;}

                string hint=mode==PasteStyle.Path?"已按 Ctrl+V，请检查本机路径。":"已按 Ctrl+V，请检查附件。";
                Report(pasted?hint:copied?"已复制，可按 Ctrl+V。":"已保存，可从录音面板找回。","✓",true);
            } catch(Exception ex) {Report(ex.Message,"!",false);}
            finally {Release();saving=false;action.IsEnabled=true;SchedulePanelClose();}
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
