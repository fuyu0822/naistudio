using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using Path = System.IO.Path;

namespace NAIStudio
{
    internal static class Program
    {
        [STAThread]
        public static void Main()
        {
            bool first;
            using (var mutex = new Mutex(true, @"Local\NAIStudio_8F76B983_Desktop", out first))
            {
                if (!first) { MessageBox.Show("工作台已经打开，请从任务栏切回。","NAI 傻瓜工作台"); return; }
                var app = new Application();
                app.DispatcherUnhandledException += (s,e) => {
                    e.Handled = true;
                    MessageBox.Show(Friendly.Error(e.Exception),"操作提示",MessageBoxButton.OK,MessageBoxImage.Information);
                };
                ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
                string home = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"NAIStudio");
                try
                {
                    var ui = new Studio(new Store(home));
                    app.Run(ui.Main);
                }
                catch (Exception ex) { MessageBox.Show(Friendly.Error(ex)+"\n\n本地数据目录\n"+home,"工作台启动失败"); }
            }
        }
    }

    internal partial class Studio
    {
        public readonly Window Main;
        readonly Store db;
        Endpoint C { get { return db.Settings.Active; } }
        bool Native { get { return db.Settings.Native; } }
        Character role;
        Entry current;
        CancellationTokenSource job;
        string phase;
        string apiReport;
        Stopwatch watch;
        DispatcherTimer ticker;
        T Get<T>(string name) where T:FrameworkElement { return (T)Main.FindName(name); }
        Button Btn(string name) { return Get<Button>(name); }
        TextBox Box(string name) { return Get<TextBox>(name); }
        TextBlock Label(string name) { return Get<TextBlock>(name); }
        ComboBox Combo(string name) { return Get<ComboBox>(name); }
        Brush Color(string key) { return (Brush)Main.Resources[key]; }
        Style Look(string key) { return (Style)Main.Resources[key]; }
        static Visibility Visible(bool show) { return show ? Visibility.Visible : Visibility.Collapsed; }
        static void Alert(Window owner, string message)
        {
            MessageBox.Show(owner, message, "NAI 傻瓜工作台", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        static bool Confirm(Window owner, string message)
        {
            return MessageBox.Show(owner,message,"请确认",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)==MessageBoxResult.Yes;
        }
        void Status(string text, bool error = false)
        {
            var label = Label("Status");
            label.Foreground = error ? Brushes.Firebrick : Color("Sub");
            Btn("CopyApiHelp").Visibility=Visibility.Collapsed;
            apiReport=null;
            label.Text = text;
            label.ToolTip = text;
        }

        public Studio(Store storage, bool welcome = true)
        {
            db = storage;
            var bin = Assembly.GetExecutingAssembly();
            using (var file = bin.GetManifestResourceStream("Main.xaml")) Main = (Window)XamlReader.Load(file);
            using (var file = bin.GetManifestResourceStream("Logo.ico"))
            {
                var source = new IconBitmapDecoder(file,BitmapCreateOptions.PreservePixelFormat,BitmapCacheOption.OnLoad).Frames.Last();
                Main.Icon = source;
                Get<Image>("Logo").Source = source;
            }
            Main.Width = Math.Min(Main.Width,SystemParameters.WorkArea.Width-16);
            Main.Height = Math.Min(Main.Height,SystemParameters.WorkArea.Height-16);
            Main.SizeChanged += (s,e) => Box("Prompt").Height = Math.Max(126, Math.Min(320,Main.ActualHeight - 625));
            Btn("SettingsButton").Click += (s,e) => Settings(false,false);
            Btn("RefreshModels").Click += (s,e) => Settings(false,!Native);
            Btn("Picker").Click += (s,e) => { if(C.Models.Count==0) Settings(false,false); else ModelMenu(); };
            Btn("RolesButton").Click += (s,e) => Roles();
            foreach(string id in new[]{"StylesButton","AddStyle","SwapStyle"})
                Btn(id).Click+=(s,e)=>MakeArtists().ShowDialog();
            foreach(string id in new[]{"ScenesButton","AddScene","SwapScene"})
                Btn(id).Click+=(s,e)=>MakeArtists(true).ShowDialog();
            Btn("DropScene").Click+=(s,e)=>ApplyMix(null,true);
            Btn("DropStyle").Click+=(s,e)=>ApplyMix(null);
            Btn("AddRole").Click += (s,e) => Roles();
            Btn("RemoveRole").Click += (s,e) => SelectRole(null);
            Btn("GalleryButton").Click += (s,e) => Gallery();
            Btn("OpenFolder").Click += (s,e) => {
                if (String.IsNullOrEmpty(db.Settings.Folder)) Settings(true,false);
                else OpenDirectory(Main, current == null ? db.Settings.Folder : Path.GetDirectoryName(current.FilePath));
            };
            Get<Image>("Photo").MouseLeftButtonUp += (s,e) => { if(current != null) Zoom(Main,current); };
            Btn("Previous").Click += (s,e) => ShowImage(db.Gallery[db.Gallery.IndexOf(current)-1]);
            Btn("Next").Click += (s,e) => ShowImage(db.Gallery[db.Gallery.IndexOf(current)+1]);
            Box("Prompt").TextChanged += (s,e) => {
                Get<TextBlock>("Hint").Visibility = Visible(Box("Prompt").Text.Length==0);
                Label("Chars").Text = Box("Prompt").Text.Length.ToString("N0")+" 字";
            };
            Box("Negative").TextChanged += (s,e) => Label("NegativeState").Text = String.IsNullOrWhiteSpace(Box("Negative").Text) ? "可选" : "已填写";
            foreach(string name in new[]{"Params","NegativeBlock"})
            {
                var item=Get<Expander>(name);
                item.Expanded+=(s,e)=>Main.Dispatcher.BeginInvoke(DispatcherPriority.Loaded,new Action(()=>item.BringIntoView()));
            }
            Box("Seed").TextChanged += (s,e) => ParamLabel();
            Combo("Size").SelectionChanged += (s,e) => ParamLabel();
            Combo("Amount").SelectionChanged += (s,e) => ParamLabel();
            Btn("Preview").Click += (s,e) => Preview();
            Btn("CopyApiHelp").Click+=async (s,e)=>{
                var report=apiReport;
                if(String.IsNullOrEmpty(report)) return;
                var button=Btn("CopyApiHelp");
                if(await CopyAsync(Main,report,t=>{ if(report==apiReport) button.Content=t; }) && report==apiReport)
                    button.Content="已复制排查说明 · 不含密钥";
            };
            Btn("Go").Click += async (s,e) => {
                if(job != null) { job.Cancel(); Label("GoLabel").Text="正在取消…"; Btn("Go").IsEnabled=false; return; }
                await Draw();
            };
            Main.Closing += (s,e) => {
                if(job == null) return;
                e.Cancel=true;
                if(Confirm(Main,"正在等待图片。要取消等待吗？已发出的请求仍可能计费。取消后可关闭窗口。")) job.Cancel();
            };
            ticker = new DispatcherTimer { Interval=TimeSpan.FromMilliseconds(300) };
            ticker.Tick += (s,e) => Tick();
            WireReference();
            Combo("NativeMode").ItemsSource=NativeSpec.Names;
            Combo("NativeMode").SelectedIndex=0;
            Combo("Steps").ItemsSource=new int[]{14,20,23,24,28};
            Combo("Steps").SelectedItem=23;
            Combo("Scale").ItemsSource=new double[]{2,3,4,4.5,5,5.5,6,7,8};
            Combo("Scale").SelectedItem=5.0;
            Combo("NativeMode").SelectionChanged+=(s,e)=>RefreshNative(true);
            Get<Slider>("Strength").ValueChanged+=(s,e)=>Label("StrengthValue").Text=e.NewValue.ToString("0.00");
            UpdateModel();
            ShowImage(db.Gallery.FirstOrDefault());
            Status(C.Models.Count==0 ? "先在设置中填好接口和密钥，拉取模型。" : "准备就绪");
            if(welcome) Main.ContentRendered += OnFirstShow;
        }
        void OnFirstShow(object sender, EventArgs args)
        {
            Main.ContentRendered -= OnFirstShow;
            if (String.IsNullOrEmpty(db.Settings.Folder)) Settings(true,false);
            if (db.DamagedRecords>0) Alert(Main,"已跳过 "+db.DamagedRecords+" 条损坏的图库记录，原文件未更改。");
        }
        int Count { get { return Combo("Amount").SelectedIndex+1; } }
        string Resolution { get { return Combo("Size").SelectedIndex == 0 ? "" : ((ComboBoxItem)Combo("Size").SelectedItem).Content.ToString().Replace(" ",""); } }
        void ParamLabel()
        {
            if(job==null) Label("GoLabel").Text="开始画"+(Count>1?"  ·  "+Count+" 张":"")+(photo==null?"":"  ·  含参考图");
            string size = Resolution=="" ? (Native?"832×1216":"默认尺寸") : Resolution;
            Label("ParamState").Text = size + " · "+Count+" 张 · "+ (String.IsNullOrWhiteSpace(Box("Seed").Text)?"随机":"指定种子");
        }
        internal string Message()
        {
            var extra=Box("Prompt").Text;
            string sceneText=sceneMix==null?extra:sceneMix.Tags+(String.IsNullOrWhiteSpace(extra)?"":"\n"+extra);
            if(Native)
                return String.Join(", ",new[]{mix==null?"":mix.Tags,sceneMix==null?"":sceneMix.Tags,extra,role==null?"":role.Prompt}.Where(t=>!String.IsNullOrWhiteSpace(t)));
            var body=Texts.Compose(sceneText,role,Box("Negative").Text,Resolution,Box("Seed").Text);
            return mix==null?body:mix.Tags+(body.Length>0?"\n"+body:"");
        }
        internal NativeSpec NativeRequest()
        {
            var dims=(Resolution==""?"832×1216":Resolution).Split('×');
            uint seed;
            if(!UInt32.TryParse(Box("Seed").Text.Trim(),out seed)) seed=NativeSpec.RandomSeed();
            return new NativeSpec {
                Model=C.Selected,Positive=Message(),Seed=seed,Width=Int32.Parse(dims[0]),Height=Int32.Parse(dims[1]),
                Negative=String.Join(", ",new[]{role==null?"":role.Negative,Box("Negative").Text}.Where(t=>!String.IsNullOrWhiteSpace(t))),
                Reference=photo,Mode=Combo("NativeMode").SelectedIndex,Strength=Math.Round(Get<Slider>("Strength").Value,2),
                Steps=(int)Combo("Steps").SelectedItem,Scale=(double)Combo("Scale").SelectedItem
            };
        }
        void RefreshNative(bool reset=false)
        {
            Get<Border>("ReferenceOptions").Visibility=Visible(Native && photo!=null);
            if(!Native) return;
            int mode=Combo("NativeMode").SelectedIndex;
            var power=Get<Slider>("Strength");
            var v5=(C.Selected??"").StartsWith("nai-diffusion-5-");
            power.Maximum=v5 && mode!=3 ? 5 : 1;
            if(reset) power.Value=mode==3?0.65:1.0;
            Label("StrengthValue").Text=power.Value.ToString("0.00");
            Label("StrengthTitle").Text=mode==3?"重绘强度":"参考强度";
            Label("StrengthHelp").Text=mode==3?"底图将居中裁切到画幅。强度越高，变化越大。":
                (mode==2?"提取画风。":mode==1?"同时参考人物和画风。":"参考人物外观，动作由提示词指定。")+"需站点支持，可能额外计费。";
        }
        void UpdateModel()
        {
            Btn("RefreshModels").Content=Native?"接口设置":"拉取模型";
            var badge=Label("NativeBadge");
            badge.Visibility=Visible(Native);
            badge.Text="NAI 原生  ·  "+(String.IsNullOrWhiteSpace(C.BaseUrl)?"未设置站点":new Uri(C.BaseUrl).Authority);
            badge.ToolTip=C.BaseUrl;
            Get<Grid>("NativeParams").Visibility=Visible(Native);
            ((ComboBoxItem)Combo("Size").Items[0]).Content=Native?"默认 832 × 1216":"模型默认";
            if(Native) Combo("Amount").SelectedIndex=0;
            Combo("Amount").IsEnabled=!Native;
            Box("Negative").ToolTip=Native?"单独发送到负面提示词字段":"发送时会自动添加「不要出现：」";
            Label("SizeHint").Text=Native?"原生模式每次请求 1 张，尺寸、种子和负面词单独发送。":"尺寸和种子随文字发送，由模型决定是否采用。多张会按需补发，可能按次计费。";
            RefreshNative(); ParamLabel();
            var t = Label("ModelLabel");
            t.Text = String.IsNullOrEmpty(C.Selected) ? (C.Models.Count==0?"先到设置中连接站点":"搜索并选择模型") :
                (C.Favorites.Contains(C.Selected)?"★  ":"")+C.Selected;
            t.Foreground = Color(String.IsNullOrEmpty(C.Selected) ? "Sub" : "Ink");
            t.ToolTip = t.Text;
        }
        internal void SelectRole(Character selected)
        {
            var lastRole=role;
            role = selected;
            Get<Border>("Chip").Visibility = Visible(role!=null);
            Label("RoleLabel").Text = role == null ? "" : "已加入  ·  "+role.Name;
            Label("RoleLabel").ToolTip = role == null ? null : role.Prompt;
            Btn("AddRole").Content = role == null ? "＋ 角色" : "换角色";
            if(role!=null && role.HasReference)
            {
                try
                {
                    Attach(db.LoadReference(role),true);
                    Status("已加入「"+role.Name+"」和卡内参考图。点「移除」只影响这次画图。");
                }
                catch
                {
                    Attach(null);
                    Status("已加入角色文字，参考图无法读取。请编辑角色重新选图。",true);
                }
                return;
            }
            // Keep a photo picked before the first role. Never carry one across a role switch.
            Attach(lastRole==null && role!=null ? photo : null);
            Status(role==null?"已移除本次角色和参考图。":(photo==null?"已加入角色「"+role.Name+"」。":"点「存进角色卡」可记住这张参考图。"));
        }
        internal void ShowImage(Entry entry)
        {
            current = entry;
            int n = db.Gallery.Count, i = db.Gallery.IndexOf(entry);
            var image = Get<Image>("Photo");
            image.Source=null;
            Label("GalleryCount").Text=n.ToString();
            Get<StackPanel>("Pager").Visibility=Visible(n>1 && i>=0);
            Label("Page").Text=(i+1)+" / "+n;
            Btn("Previous").IsEnabled=i>0;
            Btn("Next").IsEnabled=i>=0 && i<n-1;
            if (entry!=null)
            {
                Label("PhotoInfo").Text=entry.Width+" × "+entry.Height+"    ·    "+entry.When;
                Label("PhotoSub").Text=(entry.UsedReference?"用过参考图  ·  ":"")+entry.Model;
                try { image.Source=Pictures.Load(entry.FilePath,2000); }
                catch { Label("EmptyTitle").Text="无法打开这张图片"; Label("EmptySub").Text="原图可能已移动，请在本地图库查看详情。"; }
            }
            else
            {
                Label("EmptyTitle").Text="你的画会出现在这里";
                Label("EmptySub").Text="选好模型，写下灵感，点「开始画」";
                Label("PhotoInfo").Text="图片自动保存到本地";
                Label("PhotoSub").Text=String.IsNullOrEmpty(db.Settings.Folder)?"首次使用请先选择保存位置":db.Settings.Folder;
            }
            Label("PhotoSub").ToolTip=Label("PhotoSub").Text;
            Get<StackPanel>("Empty").Visibility=Visible(image.Source==null);
        }
        void Tick()
        {
            var t=watch.Elapsed;
            Label("ProgressText").Text=phase+"   ·   已用 "+((int)t.TotalMinutes).ToString("00")+":"+t.Seconds.ToString("00");
        }
        void Busy(bool value)
        {
            Get<StackPanel>("Form").IsEnabled=Get<StackPanel>("Toolbar").IsEnabled=!value;
            Btn("OpenFolder").IsEnabled=!value;
            Btn("Go").IsEnabled=true;
            Label("GoLabel").Text=value?"取消等待":"开始画";
            Btn("Go").Background=value?Brushes.IndianRed:Color("Sea");
            Get<Border>("Busy").Visibility=Visible(value);
            if(value) { watch=Stopwatch.StartNew(); phase="正在准备"; Tick(); ticker.Start(); }
            else { ticker.Stop(); ParamLabel(); }
        }
        internal async Task Draw()
        {
            if(readingPhoto || job!=null) return;
            if(String.IsNullOrEmpty(C.Selected) || String.IsNullOrEmpty(C.EncryptedKey) || String.IsNullOrEmpty(db.Settings.Folder))
            {
                Status("请先设置站点、保存位置并选择模型。",true);
                if(C.Models.Count==0 || String.IsNullOrEmpty(C.EncryptedKey) || String.IsNullOrEmpty(db.Settings.Folder)) Settings(false,false);
                else ModelMenu();
                return;
            }
            if(sceneMix==null && mix==null && (role==null || String.IsNullOrWhiteSpace(role.Prompt)) && String.IsNullOrWhiteSpace(Box("Prompt").Text))
            { Status(photo==null?"先写一段提示词，或选择有提示词的角色。":"已选好参考图，再写一句想画的场景吧。",true); Box("Prompt").Focus(); return; }
            uint parsed;
            var seed=Box("Seed").Text.Trim();
            if(seed.Length>0 && !UInt32.TryParse(seed,System.Globalization.NumberStyles.None,null,out parsed))
            { Get<Expander>("Params").IsExpanded=true; Box("Seed").Focus(); Status("种子请填 0 到 4294967295 的整数，或留空。",true); return; }
            int target=Native?1:Count, saved=0, failed=0;
            string text=Message(), lastError="", manual=Box("Prompt").Text;
            var permissions=new Dictionary<string,bool>(StringComparer.OrdinalIgnoreCase);
            Func<string,bool> approve = origin => {
                if(!permissions.ContainsKey(origin))
                    permissions[origin]=Confirm(Main,"站点返回了外部图片地址\n\n"+origin+"\n\n允许本次绘画从这里下载图片吗？不会发送 API Key。选择「否」将跳过这个来源。");
                return permissions[origin];
            };
            job=new CancellationTokenSource();
            var ct=job.Token;
            Busy(true);
            Status("目标 "+target+" 张，取消等待不会撤销站点已收到的请求。");
            try
            {
                Store.CheckFolder(db.Settings.Folder);
                using (var api = new Api(C.BaseUrl, db.Key(),900,C.UseProxy))
                {
                    for(int request=1; request<=target && saved<target; request++)
                    {
                        ct.ThrowIfCancellationRequested();
                        phase="正在画第 "+request+" 批"; Tick();
                        var spec=Native?NativeRequest():null;
                        var images=Native?await api.NativeGenerate(spec,ct):null;
                        var links=Native?null:await api.Generate(C.Selected,text,ct,photo==null?null:photo.DataUrl);
                        var received=Native?images.Count:links.Count;
                        for(int n=0;n<received;n++)
                        {
                            ct.ThrowIfCancellationRequested();
                            phase=(Native?"正在保存 ":"正在下载 ")+(n+1)+" / "+received+"，已保存 "+saved+" 张"; Tick();
                            try
                            {
                                byte[] bytes=Native?images[n]:await api.Download(links[n],approve,ct);
                                ct.ThrowIfCancellationRequested();
                                var item=await Task.Run(()=>db.Record(bytes,text,C.Selected,photo!=null,mix,sceneMix,manual,spec==null?"":spec.Details()),ct);
                                db.Gallery.Insert(0,item);
                                saved++;
                                ShowImage(item);
                            }
                            catch(OperationCanceledException) { throw; }
                            catch(Exception ex) { failed++; lastError=Friendly.Error(ex); }
                        }
                        if(failed>0) break;
                    }
                }
                if(failed>0)
                {
                    Status("已保存 "+saved+" 张，"+failed+" 张失败。"+lastError,true);
                    Alert(Main,Label("Status").Text+"\n\n已停止补发，避免额外计费。");
                }
                else Status("画好了，已保存 "+saved+" 张。点击图片可放大。");
            }
            catch(OperationCanceledException) { Status("已取消等待，保留已保存的 "+saved+" 张。站点仍可能计费。"); }
            catch(NativeRequestException ex)
            {
                Status(ex.Message,true);
                apiReport=ex.Report;
                Btn("CopyApiHelp").Content="复制给站方的排查说明";
                Btn("CopyApiHelp").Visibility=Visibility.Visible;
            }
            catch(Exception ex) { Status((saved==0?"":"已保存 "+saved+" 张。")+Friendly.Error(ex),true); }
            finally { Busy(false); job.Dispose(); job=null; }
        }
    }
}
