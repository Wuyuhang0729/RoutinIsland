using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Reflection;
using System.Windows;
using System.Windows.Input;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;
using System.Windows.Shapes;
using System.Windows.Controls.Primitives;
using Forms = System.Windows.Forms;
using Path = System.IO.Path;
[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.7.1")]

namespace RoutinIsland {
    internal sealed class Metric {
        public string Label { get; set; }
        public string Left { get; set; }
        public string Percent { get; set; }
        public string Reset { get; set; }
        public string Used { get; set; }
        public string Color { get; set; }
        public double Width { get; set; }
        public double Fraction { get; private set; }
        public Visibility Track { get; set; }

        public Metric(string name, decimal? left, decimal? used, decimal? total, string date, string color, bool tokens=false) {
            Label = name + "剩余";
            bool unlimited = total <= 0;
            double fraction = Usage.Fraction(left ?? 0, total ?? 0);
            Fraction = fraction;
            Left = unlimited ? "不限" : Usage.Amount(left, tokens);
            Used = "已用 " + Usage.Amount(used, tokens) + (unlimited ? "" : " / " + Usage.Amount(total, tokens));
            Reset = tokens ? "Token 资源包" : unlimited && String.IsNullOrWhiteSpace(date) ? "" : Usage.Reset(date);
            Percent = unlimited ? "" : fraction > 0 && fraction < .01 ? "<1%" :
                fraction < 1 && fraction > .99 ? ">99%" : (fraction * 100).ToString("0") + "%";
            Color = !unlimited && fraction <= .1 ? "#FFA186" : !unlimited && fraction <= .2 ? "#F7C675" : color;
            Track = unlimited ? Visibility.Collapsed : Visibility.Visible;
            Width = fraction > 0 ? Math.Max(2, 314 * fraction) : 0;
        }
    }

    // Exact damped spring in seconds. Reversing the target preserves velocity.
    internal sealed class Spring {
        public double Position {get; private set;} = 1;
        public double Velocity {get; private set;}
        public void Reset(double value) { Position=value; Velocity=0; }
        public bool Advance(bool closing, double seconds) {
            double target=closing?0:1;
            double x=Position-target, v=Velocity;
            if (closing) {
                // Critical damping keeps the closing edge above the header.
                const double k=23;
                double d=Math.Exp(-k*seconds), b=v+k*x;
                Position=(x+b*seconds)*d;
                Velocity=(v-k*b*seconds)*d;
            } else {
                const double decay=10.6, frequency=10.8;
                double phase=seconds*frequency, s=Math.Sin(phase), c=Math.Cos(phase);
                double d=Math.Exp(-decay*seconds), b=(v+decay*x)/frequency;
                Position=1+d*(x*c+b*s);
                Velocity=d*(v*c-(frequency*x+decay*b)*s);
            }
            if (Position<0) Reset(0);
            if (Math.Abs(Position-target)<.0012 && Math.Abs(Velocity)<.035) {
                Reset(target); return true;
            }
            return false;
        }
    }

    internal sealed class Island {
        const string Mint = "#68E5C2", Blue = "#91B6FF", Gold = "#F7C675", Coral = "#FFA186";
        readonly Window window;
        readonly DispatcherTimer timer = new DispatcherTimer { Interval=TimeSpan.FromSeconds(5) };
        readonly Forms.NotifyIcon tray;
        readonly ContextMenu menu = new ContextMenu();
        readonly string settings = Path.Combine(Local.Folder, "window.txt");
        readonly EventWaitHandle restore;
        readonly bool testing;
        string key;
        bool mini, busy, editing, blocked, dragging;
        bool docked, pin;
        readonly Spring motion=new Spring();
        readonly Stopwatch clock=new Stopwatch();
        readonly RotateTransform arrow=new RotateTransform();
        readonly TranslateTransform markOffset=new TranslateTransform();
        double extension;
        readonly DispatcherTimer hover=new DispatcherTimer();
        readonly DispatcherTimer leave=new DispatcherTimer();
        DateTime next, updated;
        Usage last;
        Point? start;
        T E<T>(string name) where T:class => (T)window.FindName(name);
        TextBlock Text(string name) => E<TextBlock>(name);
        Button Btn(string name) => E<Button>(name);
        PasswordBox Secret => E<PasswordBox>("Secret");
        static Brush BrushOf(string hex) => (Brush)new BrushConverter().ConvertFromString(hex);
        void Show(string name, bool visible) { E<UIElement>(name).Visibility = visible ? Visibility.Visible : Visibility.Collapsed; }
        void SetPlan(string s) { Text("Plan").Text=s; Text("Plan").ToolTip=s; }
        void Summary(string amount, string label="", string color=Mint, Metric quota=null) {
            Text("WeekLabel").Text=label;
            Show("WeekLabel",label.Length>0);
            Text("ShortWeek").Text=amount;
            Text("ShortWeek").Foreground=quota==null?BrushOf(color):Brushes.White;
            Text("ShortPercent").Text=quota?.Percent ?? "";
            Text("ShortPercent").Foreground=E<Border>("ShortFill").Background=BrushOf(color);
            Show("ShortPercent",quota!=null);
            Show("ShortTrack",quota!=null);
            double fraction=quota?.Fraction ?? 0;
            E<Border>("ShortFill").Width=fraction==0?0:Math.Max(2,E<Grid>("Mini").Width*fraction);
        }
        void State(string text, string color = Mint) {
            Text("Status").Text=text; Text("Status").ToolTip=text;
            Text("Status").Foreground=BrushOf(color == Mint ? "#A3AFC3" : color);
            E<Ellipse>("Lamp").Fill=E<Ellipse>("Dot").Fill=BrushOf(color);
            E<Grid>("Head").ToolTip=docked?null:Text("Plan").Text+" · "+text+"\n拖到顶部吸附，单击切换大小，右键打开菜单";
        }
        void Notice(string s) {
            Show("Setup",false); Show("Metrics",false); Show("Notice",true);
            Text("Notice").Text=s;
        }
        void View(Usage data) {
            Show("Refresh",!mini);
            if (data == null) {
                SetPlan("无可用订阅");
                Notice("这个密钥当前没有可用订阅。可从右下角菜单打开套餐页核对。");
                Summary("暂无额度");
                return;
            }
            SetPlan(data.planName);
            Metric week, month=null;
            if (data.Tokens) {
                week=new Metric("Token ",data.remainingTokens,data.consumedTokens,data.totalTokens,null,Mint,true);
            } else {
                week=new Metric("周",data.weeklyRemainingUsd,data.weeklyUsedUsd,data.weeklyLimitUsd,data.weekWindowEndAt,Mint);
                month=new Metric("月",data.monthlyRemainingUsd,data.monthlyUsedUsd,data.monthlyLimitUsd,data.monthWindowEndAt,Blue);
            }
            E<ContentControl>("Week").Content=week;
            Show("Month",month!=null);
            E<ContentControl>("Month").Content=month;
            Summary(week.Left,week.Label,week.Color,week);
            Show("Metrics",true); Show("Notice",false); Show("Setup",false);
        }
        void Setup(string message = null) {
            if (busy) return;
            editing=true; Secret.Clear(); Fold(false);
            Show("Metrics",false); Show("Notice",false); Show("Setup",true); Show("Refresh",false);
            SetPlan(key==null ? "待连接" : "更换密钥");
            Summary("点击展开连接");
            State(message ?? "仅向 api.routin.ai 查询用量",message == null ? Mint : Gold);
            Btn("Website").Content=key==null ? "打开套餐页  ↗" : "返回";
        }
        void CancelEdit() {
            if (busy || key==null) return;
            editing=false; Secret.Clear(); Show("Setup",false);
            SetPlan("同步中"); Notice("正在获取订阅用量…"); Show("Refresh",true);
            if (updated!=default(DateTime)) View(last);
            _=Sync();
        }
        async Task Sync(bool connect=false) {
            if (testing || busy || editing!=connect) return;
            string candidate=connect?Secret.Password.Trim():key;
            if (!Routin.Valid(candidate)) {
                if (!connect) Setup();
                State("请粘贴 plan- 开头的订阅密钥",Gold);
                return;
            }
            busy=true; Btn("Refresh").IsEnabled=Btn("Connect").IsEnabled=Secret.IsEnabled=false;
            E<CheckBox>("Remember").IsEnabled=false;
            State(connect?"正在验证订阅密钥…":"正在更新…",Blue);
            int seconds=60;
            try {
                var result=await Routin.Query(candidate);
                bool saved=true;
                if (connect) {
                    try { Local.Save(E<CheckBox>("Remember").IsChecked==true?candidate:null); }
                    catch { saved=false; }
                    Secret.Clear(); key=candidate; editing=false; Fold(false);
                }
                blocked=false; last=result; updated=DateTime.Now;
                View(result);
                State(saved ? updated.ToString("HH:mm:ss")+" 更新   ·   每分钟同步" : "仅本次连接，本地密钥文件未更新",saved?Mint:Gold);
                if (connect) { SavePosition(); ScheduleCollapse(); }
            } catch(QueryError e) {
                if (connect) State(e.Message,Coral);
                else {
                    blocked=e.Invalid;
                    if (e.Limited) seconds=300;
                    if (blocked || updated==default(DateTime)) {
                        if (blocked) { last=null; updated=default(DateTime); }
                        SetPlan(blocked?"需重连":"未同步");
                        Notice(blocked?"请在右下角菜单选择「更换密钥」。":"暂时无法获取用量，将自动重试。");
                        Summary(blocked?"需重新连接":"同步失败","",Coral);
                        if (!docked) Fold(false);
                    } else if (!docked && mini) Fold(false);
                    if (updated!=default(DateTime)) Summary("同步失败","",Coral);
                    State(e.Message+(updated==default(DateTime)?"":" · 上次 "+updated.ToString("MM/dd HH:mm")),Coral);
                }
            } finally {
                next=DateTime.UtcNow.AddSeconds(seconds);
                busy=false; Btn("Refresh").IsEnabled=Btn("Connect").IsEnabled=Secret.IsEnabled=true;
                E<CheckBox>("Remember").IsEnabled=true;
            }
        }
        void Fold(bool value, bool animate=true) {
            bool changed=mini!=value;
            mini=value;
            Btn("Fold").ToolTip=mini?"展开":"收起";
            if (!animate || !window.IsVisible) {
                Settle(); return;
            }
            if (!changed && !clock.IsRunning) { Settle(); return; }
            if (!clock.IsRunning) {
                PaintMotion(motion.Position,false);
                clock.Restart();
                CompositionTarget.Rendering+=OnFrame;
            }
        }
        void OnFrame(object sender,EventArgs args) {
            double dt=clock.Elapsed.TotalSeconds;
            if (dt<.001) return;
            clock.Restart();
            if (!window.IsVisible || motion.Advance(mini,dt)) Settle();
            else PaintMotion(motion.Position,false);
        }
        void Settle() {
            if (clock.IsRunning) {
                CompositionTarget.Rendering-=OnFrame;
                clock.Reset();
            }
            motion.Reset(mini?0:1);
            PaintMotion(motion.Position,true);
        }
        static double Ease(double t) {
            t=Math.Max(0,Math.Min(1,t));
            return t*t*(3-2*t);
        }
        void PaintMotion(double p,bool settled) {
            var body=E<StackPanel>("Body");
            var reveal=E<StackPanel>("Reveal");
            var expanded=E<StackPanel>("Expanded");
            var surface=E<Grid>("Surface");
            var standard=E<DockPanel>("Standard");
            var small=E<Grid>("Mini");
            extension=p;
            // Only the shell follows the spring past its rest position. Finish
            // changing text layout while both header labels are transparent.
            double u=Math.Min(1,p), blend=Ease((u-.42)/.31);
            double spread=Ease(u/.50), layout=Ease((u-.23)/.19);
            body.Width=docked?352:240+112*spread;
            E<Grid>("Head").Margin=docked?new Thickness(16,5+layout,12,5*(1-layout)):
                new Thickness(14+2*layout,5+8*layout,14-2*layout,5*(1-layout));
            markOffset.X=docked?54*(1-Ease(u/.42)):0;
            arrow.Angle=180*(1-p);
            small.Opacity=1-Ease(u/.23);
            standard.Opacity=Btn("Refresh").Opacity=Btn("Fold").Opacity=blend;
            Show("Fold",blend>0);
            Btn("Fold").IsHitTestVisible=blend>.8;
            Show("Mini",small.Opacity>0); Show("Standard",blend>0);
            Show("Refresh",blend>0&&!editing);
            Btn("Refresh").IsHitTestVisible=blend>.8;
            Show("Reveal",!settled||!mini);
            reveal.IsHitTestVisible=!mini&&u>.85;
            bool twoRows=E<StackPanel>("Metrics").Visibility==Visibility.Visible &&
                E<ContentControl>("Month").Visibility==Visibility.Visible;
            expanded.Opacity=Ease((u-(twoRows ? .50 : .58))/.26);
            E<ContentControl>("Month").Opacity=Ease((u-.76)/.19);
            E<Border>("Rule").Opacity=E<DockPanel>("Footer").Opacity=Ease((u-.935)/.065);
            if (!docked) E<Border>("Card").CornerRadius=new CornerRadius(23+16*Math.Sin(Math.PI*u));
            if (settled) {
                reveal.Height=double.NaN;
                surface.MinHeight=0;
            } else {
                // Measure the full contents once per layout change. Reveal without scaling type.
                expanded.Measure(new Size(352,double.PositiveInfinity));
                double full=expanded.DesiredSize.Height;
                reveal.Height=p*full;
                // Reserve the transparent overshoot area so the native window doesn't
                // need to be recreated or resized on every frame while docked.
                if (docked) surface.MinHeight=62+full*1.07;
            }
            if (docked && settled) DrawNotch();
        }
        // Both coordinates increase monotonically along the left half. This
        // prevents a pinched waist, including at the shortest dock height.
        internal static StreamGeometry Outline(double w,double h,double p) {
            double t=Math.Min(1,p), wave=Math.Pow(Math.Sin(Math.PI*t),2);
            double inset=56*(1-Ease(t/.55));
            double total=w+104, mid=total/2, lip=12-9*Ease(t/.65)+inset;
            double side=46-3*Ease(t)-2*wave+inset;
            double drop=Math.Min(h*.13,20)*wave;
            double radius=Math.Min((h-drop)*.5,25+9*t+15*wave);
            double gap=Math.Max(0,h-drop-2*radius);
            double slope=.40*(1-Ease(gap/54));
            double x=side+gap*slope, y=radius+gap;
            double bend=radius*(.68-.12*Ease(gap/54));
            double edge=x+34+19*wave;
            double handle=Math.Min(44,(mid-edge)*.4);
            Point[] a={
                new Point(lip,0),
                new Point(lip+22,0),new Point(side-bend*slope,radius-bend),new Point(side,radius),
                new Point(side+gap*slope/3,radius+gap/3),new Point(x-gap*slope/3,y-gap/3),new Point(x,y),
                new Point(x+bend*slope,y+bend),new Point(edge-22,h-drop*1.18),new Point(edge,h-drop),
                new Point(edge+handle,h-drop+drop*.18*handle/22),new Point(mid-handle,h),new Point(mid,h)
            };
            var shape=new StreamGeometry();
            Point Mirror(Point q) => new Point(total-q.X,q.Y);
            using (var g=shape.Open()) {
                g.BeginFigure(a[0],true,true);
                for(int i=1;i<a.Length;i+=3) g.BezierTo(a[i],a[i+1],a[i+2],true,true);
                for(int i=a.Length-2;i>0;i-=3) g.BezierTo(Mirror(a[i]),Mirror(a[i-1]),Mirror(a[i-2]),true,true);
            }
            shape.Freeze();
            return shape;
        }
        void DrawNotch() {
            if (!docked) return;
            var card=E<Border>("Card");
            double h=card.ActualHeight, w=card.ActualWidth;
            if (h<1 || w<1) return;
            var shape=Outline(w,h,extension);
            E<System.Windows.Shapes.Path>("Silhouette").Data=shape;
            var mask=shape.Clone();
            mask.Transform=new TranslateTransform(-53,-1);
            mask.Freeze();
            E<StackPanel>("Body").Clip=mask;
        }
        void Dock(bool value) {
            leave.Stop(); hover.Stop();
            docked=value; pin=false;
            E<Grid>("Mini").Margin=new Thickness(docked?64:10,0,0,0);
            if (!docked) E<StackPanel>("Body").Clip=null;
            var card=E<Border>("Card");
            card.Margin=docked?new Thickness(52,0,52,12):new Thickness(12);
            card.Background=docked?Brushes.Transparent:(Brush)card.FindResource("shell");
            card.BorderBrush=docked?Brushes.Transparent:BrushOf("#455062");
            card.Effect=docked?null:new System.Windows.Media.Effects.DropShadowEffect {BlurRadius=18,ShadowDepth=4,Opacity=.33};
            Show("Wings",docked);
            if (docked) E<Grid>("Head").ToolTip=null;
            Fold(docked?!editing:mini,false);
            if (window.IsVisible) {window.UpdateLayout();Clamp();}
            DrawNotch();
        }
        void ScheduleCollapse() {
            if (docked && !pin && !mini && !editing && !window.IsMouseOver && !menu.IsOpen && !dragging) {
                leave.Stop();leave.Start();
            }
        }
        void Toggle() {
            hover.Stop();leave.Stop();pin=false;
            Fold(!mini);SavePosition();
        }
        void FinishDrag() {
            var screen=Forms.Screen.FromHandle(new System.Windows.Interop.WindowInteropHelper(window).Handle);
            var matrix=PresentationSource.FromVisual(window).CompositionTarget.TransformFromDevice;
            var y=matrix.Transform(new Point(screen.WorkingArea.Left,screen.WorkingArea.Top)).Y;
            bool snap=AtTop(window.Top,y);
            Dock(snap);
            if (!snap) {
                var bottom=matrix.Transform(new Point(screen.WorkingArea.Right,screen.WorkingArea.Bottom)).Y;
                var left=matrix.Transform(new Point(screen.WorkingArea.Left,screen.WorkingArea.Top)).X;
                var right=matrix.Transform(new Point(screen.WorkingArea.Right,screen.WorkingArea.Bottom)).X;
                if (window.Left-left<14) window.Left=left-10;
                if (right-window.Left-window.ActualWidth<14) window.Left=right-window.ActualWidth+10;
                if (bottom-window.Top-window.ActualHeight<14) window.Top=bottom-window.ActualHeight+10;
            }
            Clamp(); SavePosition();
        }
        internal static bool AtTop(double origin, double workTop) => origin-workTop<=32;
        void SavePosition() {
            if (testing) return;
            try {
                Directory.CreateDirectory(Local.Folder);
                File.WriteAllLines(settings,new[]{ ((int)window.Left).ToString(), ((int)window.Top).ToString(), mini.ToString(),docked.ToString(),pin.ToString() });
            } catch (IOException) {} catch (UnauthorizedAccessException) {}
        }
        void Clamp() {
            if (!window.IsVisible || dragging || window.ActualWidth<=0) return;
            var screen=Forms.Screen.FromHandle(new System.Windows.Interop.WindowInteropHelper(window).Handle);
            var work=screen.WorkingArea;
            var matrix=PresentationSource.FromVisual(window).CompositionTarget.TransformFromDevice;
            Point min=matrix.Transform(new Point(work.Left,work.Top)), max=matrix.Transform(new Point(work.Right,work.Bottom));
            if (docked) {
                window.Left=(min.X+max.X-window.ActualWidth)/2;
                window.Top=min.Y;
                return;
            }
            window.Left=Math.Max(min.X-10,Math.Min(window.Left,max.X-window.ActualWidth+10));
            window.Top=Math.Max(min.Y-10,Math.Min(window.Top,max.Y-window.ActualHeight+10));
        }
        void BringBack() {
            if (!window.IsVisible) window.Show();
            Clamp(); window.Activate();
        }
        void Site() {
            try { Process.Start(new ProcessStartInfo(Routin.Plans){UseShellExecute=true}); }
            catch { State("请在浏览器中打开 Routin 套餐页",Gold); }
        }
        void AddItem(string title, Action action,bool enabled=true) {
            var item=new MenuItem { Header=title, IsEnabled=enabled, Padding=new Thickness(7,5,13,5) };
            item.Click+=(s,e)=>action(); menu.Items.Add(item);
        }
        void Menu() {
            menu.Items.Clear();
            AddItem(mini?"展开详情":"收起为悬浮岛",Toggle);
            if (docked && !editing) AddItem(pin?"恢复移开收起":"保持展开",()=>{
                pin=!pin; Fold(!pin);SavePosition();
            });
            AddItem(docked?"取消顶部吸附":"吸附到屏幕顶部",()=>{
                if (docked) {Dock(false); window.Top+=48;Clamp();} else Dock(true);
                SavePosition();
            });
            if (!editing) AddItem("立即更新",()=>_=Sync(),!busy);
            AddItem("打开 Routin 套餐页",Site);
            if (key!=null) AddItem(editing?"取消更换": "更换密钥",()=>{if(editing) CancelEdit(); else Setup();},!busy);
            if (key!=null||File.Exists(Path.Combine(Local.Folder,"subscription.dat")))
                AddItem("断开并清除本机密钥",()=>{
                    if (MessageBox.Show(window,"清除本机保存的订阅密钥并断开？这不会更改 Routin 账户。","Routin 额度悬浮岛",MessageBoxButton.OKCancel,MessageBoxImage.Question)!=MessageBoxResult.OK) return;
                    try { Local.Save(null); } catch { State("密钥文件清除失败",Coral); return; }
                    key=null; last=null; updated=default(DateTime); blocked=false;
                    E<ContentControl>("Week").Content=E<ContentControl>("Month").Content=null; Setup();
                },!busy);
            menu.Items.Add(new Separator());
            AddItem("隐藏到托盘",()=>window.Hide());
            AddItem("退出",()=>window.Close());
            menu.PlacementTarget=window; menu.Placement=PlacementMode.MousePoint; menu.IsOpen=true;
        }
        public Island(EventWaitHandle evt,bool test=false) {
            restore=evt; testing=test;
            using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("Island.xaml"))
                window=(Window)XamlReader.Load(stream);
            E<System.Windows.Shapes.Path>("Chevron").RenderTransform=arrow;
            E<Viewbox>("Mark").RenderTransform=markOffset;
            var area=SystemParameters.WorkArea;
            window.Left=area.Left+(area.Width-378)/2; window.Top=area.Top+1;
            bool small=false,attach=true,keep=false;
            if (!testing) try {
                var s=File.ReadAllLines(settings);
                window.Left=int.Parse(s[0]);window.Top=int.Parse(s[1]);small=bool.Parse(s[2]);
                attach=s.Length>3?bool.Parse(s[3]):AtTop(window.Top,area.Top);
                keep=s.Length>4 && bool.Parse(s[4]);
            } catch {}
            if (!testing) {
                tray=new Forms.NotifyIcon { Icon=System.Drawing.Icon.ExtractAssociatedIcon(Assembly.GetExecutingAssembly().Location),
                    Text="Routin 额度悬浮岛 · 单击显示", Visible=true };
                tray.MouseClick+=(s,e)=>{BringBack(); if (e.Button==Forms.MouseButtons.Right) Menu();};
            }
            window.Closed+=(s,e)=>{CompositionTarget.Rendering-=OnFrame;timer.Stop();hover.Stop();leave.Stop();SavePosition();tray?.Dispose();};
            window.IsVisibleChanged+=(s,e)=>{if(!window.IsVisible&&clock.IsRunning) Settle();};
            window.SizeChanged+=(s,e)=>Clamp();
            E<Border>("Card").SizeChanged+=(s,e)=>DrawNotch();
            hover.Interval=TimeSpan.FromMilliseconds(180);
            leave.Interval=TimeSpan.FromMilliseconds(420);
            hover.Tick+=(s,e)=>{
                hover.Stop();
                if (docked && mini && window.IsMouseOver && !dragging && start==null && !menu.IsOpen) Fold(false);
            };
            leave.Tick+=(s,e)=>{
                leave.Stop();
                if(docked&&!editing&&!pin&&!dragging&&!window.IsMouseOver&&!menu.IsOpen) Fold(true);
            };
            window.MouseEnter+=(s,e)=>{
                leave.Stop();
                if(docked && mini && !dragging && !menu.IsOpen) {
                    if(clock.IsRunning) Fold(false); else hover.Start();
                }
            };
            window.MouseLeave+=(s,e)=>{hover.Stop();ScheduleCollapse();};
            menu.Closed+=(s,e)=>ScheduleCollapse();
            window.MouseRightButtonUp+=(s,e)=>{if (!Secret.IsMouseOver) { e.Handled=true;Menu(); }};
            var head=E<Grid>("Head");
            head.MouseLeftButtonDown+=(s,e)=>{start=e.GetPosition(head);head.CaptureMouse();};
            head.MouseMove+=(s,e)=>{
                if (start==null || e.LeftButton!=MouseButtonState.Pressed || (e.GetPosition(head)-start.Value).Length<4) return;
                start=null;head.ReleaseMouseCapture();dragging=true;
                try {window.DragMove();} catch(InvalidOperationException){} finally {dragging=false;FinishDrag();}
            };
            head.MouseLeftButtonUp+=(s,e)=>{ if (start!=null){start=null;head.ReleaseMouseCapture();Toggle();} };
            head.LostMouseCapture+=(s,e)=>start=null;
            Btn("Fold").Click+=(s,e)=>Toggle();
            Btn("Refresh").Click+=async(s,e)=>await Sync();
            Btn("More").Click+=(s,e)=>Menu();
            Btn("Website").Click+=(s,e)=>{if (key!=null) CancelEdit();else Site();};
            Btn("Connect").Click+=async(s,e)=>await Sync(true);
            Secret.PasswordChanged+=(s,e)=>Show("Hint", Secret.SecurePassword.Length==0);
            window.PreviewKeyDown+=(s,e)=>{
                if (e.Key==Key.Escape) { if (editing&&key!=null) CancelEdit();else Fold(true); e.Handled=true;}
                if (e.Key==Key.F5&&!editing) { _=Sync();e.Handled=true; }
            };
            timer.Tick+=(s,e)=>{
                if (restore!=null&&restore.WaitOne(0)) BringBack();
                if (!editing&&!blocked&&!busy&&DateTime.UtcNow>=next) _=Sync();
            };
            if(testing) {Setup(); return;}
            try { key=Local.Read(); } catch { Setup("无法解密本机密钥，请重新连接"); }
            if (key!=null) {
                SetPlan("同步中"); Summary("—","周剩余");
                Show("Refresh",true); Notice("正在获取订阅用量…"); Fold(small);
                _=Sync();
            } else if (!editing) Setup();
            if (attach) {Dock(true); if (keep && !editing) {pin=true;Fold(false);}}
            window.Show(); window.UpdateLayout(); Clamp(); SavePosition(); timer.Start();
        }
#if TEST
        // Compare actual layout coordinates, including nested Viewboxes and
        // render transforms, while the shell expands and rebounds.
        public void TestTextPositions(Usage data) {
            editing=false;
            View(data);
            State("15:08:29 更新   ·   每分钟同步");
            var surface=E<Grid>("Surface");
            var panel=new Grid {Resources=window.Resources,UseLayoutRounding=true};
            window.Content=null;
            try {
                foreach(bool snap in new[]{true,false}) {
                    Dock(snap);
                    panel.Children.Add(surface);
                    var positions=new System.Collections.Generic.Dictionary<TextBlock,Point>();
                    void Inspect(DependencyObject parent) {
                        var element=parent as UIElement;
                        if (element!=null && (element.Visibility!=Visibility.Visible || element.Opacity<=0)) return;
                        var label=parent as TextBlock;
                        if (label!=null && label.Text.Length>0) {
                            Point pt=label.TranslatePoint(new Point(),surface);
                            if (positions.TryGetValue(label,out var start) && (pt-start).Length>.01)
                                throw new Exception($"Moving text: {label.Text} at {start} -> {pt}, phase {extension}");
                            positions[label]=pt;
                        }
                        for(int i=0;i<VisualTreeHelper.GetChildrenCount(parent);i++)
                            Inspect(VisualTreeHelper.GetChild(parent,i));
                    }
                    for(int step=0;step<=107;step++) {
                        if (step==0 || step==107) Fold(step==0,false);
                        else PaintMotion(step/100.0,false);
                        panel.InvalidateMeasure();
                        surface.InvalidateMeasure();
                        panel.Measure(new Size(1000,1000));
                        panel.Arrange(new Rect(panel.DesiredSize));
                        panel.UpdateLayout();
                        Inspect(surface);
                    }
                    if (positions.Count<16) throw new Exception("Missing quota labels");
                    Console.WriteLine("OK: {0} fixed labels across 108 phases, docked={1}",positions.Count,snap);
                    panel.Children.Remove(surface);
                }
            } finally {
                panel.Children.Remove(surface);
                window.Content=surface;
            }
        }
        public void TestTransition(Usage data) {
            // Run the real WPF dispatcher and rendering clock without showing sample data.
            window.Opacity=0;
            window.ShowActivated=false;
            window.IsHitTestVisible=false;
            editing=false;
            View(data);
            Dock(true);
            window.Show();window.UpdateLayout();
            if (Text("WeekLabel").Text!="周剩余" || Text("ShortWeek").Text!=Usage.Amount(data.weeklyRemainingUsd)
                || E<DockPanel>("Standard").IsVisible || !E<Viewbox>("Mark").IsVisible || Btn("Fold").IsVisible
                || Text("ShortPercent").Text!="83%" || !E<Border>("ShortTrack").IsVisible
                || Math.Abs(E<Border>("ShortFill").ActualWidth/E<Border>("ShortTrack").ActualWidth-.828)>.01
                || E<StackPanel>("Reveal").IsVisible) throw new Exception("Unexpected compact display");
            double startHeight=E<Border>("Card").ActualHeight,peak=0,openHeight=0;
            var frame=new DispatcherFrame();
            var watch=Stopwatch.StartNew();
            var check=new DispatcherTimer { Interval=TimeSpan.FromMilliseconds(12) };
            int n=0;
            check.Tick+=(s,e)=>{
                var h=E<Border>("Card").ActualHeight;
                peak=Math.Max(peak,h);
                if (!clock.IsRunning && !mini) {
                    openHeight=h;
                    Fold(true);
                }
                if (clock.IsRunning) n++;
                if ((!clock.IsRunning && mini)||watch.ElapsedMilliseconds>3500) frame.Continue=false;
            };
            Fold(false);
            check.Start();
            Dispatcher.PushFrame(frame);
            check.Stop();
            window.UpdateLayout();
            var endHeight=E<Border>("Card").ActualHeight;
            Console.WriteLine("WPF: start {0}, peak {1}, open {2}, end {3}, samples {4}",startHeight,peak,openHeight,endHeight,n);
            window.Close();
            if (n<5 || peak<=openHeight || openHeight<200 || Math.Abs(endHeight-startHeight)>1 || clock.IsRunning)
                throw new Exception("Unexpected WPF spring state");
        }
        public void Capture(string path,Usage data=null,bool compact=false,bool snap=false,double? phase=null) {
            Dock(snap);
            if (data!=null) { editing=false; View(data); State("15:08:29 更新   ·   每分钟同步"); Fold(compact); }
            if (phase.HasValue) PaintMotion(phase.Value,false);
            var panel=new Grid {Resources=window.Resources};
            System.Windows.Documents.TextElement.SetForeground(panel,window.Foreground);
            System.Windows.Documents.TextElement.SetFontFamily(panel,window.FontFamily);
            System.Windows.Documents.TextElement.SetFontSize(panel,window.FontSize);
            TextOptions.SetTextFormattingMode(panel,TextFormattingMode.Display);
            var card=E<Grid>("Surface");
            window.Content=null; panel.Children.Add(card);
            panel.Measure(new Size(1000,1000)); panel.Arrange(new Rect(panel.DesiredSize));panel.UpdateLayout();
            DrawNotch();panel.UpdateLayout();
            var frame=new System.Windows.Media.Imaging.RenderTargetBitmap((int)panel.ActualWidth,(int)panel.ActualHeight,96,96,PixelFormats.Pbgra32);
            frame.Render(panel);
            panel.Children.Remove(card); window.Content=card;
            var png=new System.Windows.Media.Imaging.PngBitmapEncoder();
            png.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(frame));
            using(var output=File.Create(path)) png.Save(output);
        }
#endif
        [STAThread]
        public static void Main() {
            bool first;
            using(var mutex=new Mutex(true,@"Local\RoutinIsland.App.1",out first))
            using(var evt=new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\RoutinIsland.Open.1")) {
                if (!first) { evt.Set();return; }
                var app=new Application { ShutdownMode=ShutdownMode.OnLastWindowClose };
                var island=new Island(evt);
                app.Run();
                GC.KeepAlive(island);
            }
        }
    }
}
