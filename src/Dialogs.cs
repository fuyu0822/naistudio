using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using Microsoft.Win32;
using Forms = System.Windows.Forms;

namespace NAIStudio
{
    internal partial class Studio
    {
        Window Dialog(Window owner,string title,double width,double height)
        {
            var w = new Window {
                Title=title, Owner=owner.IsVisible?owner:null, Icon=Main.Icon, WindowStartupLocation=WindowStartupLocation.CenterOwner,
                Width=Math.Min(width,SystemParameters.WorkArea.Width-30), Height=Math.Min(height,SystemParameters.WorkArea.Height-25),
                MinWidth=Math.Min(width,460), MinHeight=360, ShowInTaskbar=false, FontFamily=Main.FontFamily,
                FontSize=15, Foreground=Color("Ink"), Background=Brushes.White, UseLayoutRounding=true, Language=Main.Language
            };
            w.Resources.MergedDictionaries.Add(Main.Resources);
            TextOptions.SetTextFormattingMode(w,TextFormattingMode.Display);
            w.PreviewKeyDown+=(s,e)=> { if(e.Key==Key.Escape && !e.Handled) w.Close(); };
            return w;
        }
        TextBlock Text(string value, double font=15, string color="Ink", bool bold=false)
        {
            return new TextBlock { Text=value, FontSize=font, Foreground=Color(color),
                TextWrapping=TextWrapping.Wrap, FontWeight=bold?FontWeights.SemiBold:FontWeights.Normal, VerticalAlignment=VerticalAlignment.Center };
        }
        TextBlock Caption(string value)
        {
            var t=Text(value,15,"Ink",true);
            t.Margin=new Thickness(0,16,0,7);
            return t;
        }
        TextBox Input(string value,int height=0)
        {
            var t=new TextBox {Text=value??""};
            if(height>0) { t.Height=height; t.TextWrapping=TextWrapping.Wrap; t.AcceptsReturn=true; t.VerticalScrollBarVisibility=ScrollBarVisibility.Auto; t.VerticalContentAlignment=VerticalAlignment.Top; }
            return t;
        }
        Button ActionButton(string text, Action action=null,string style=null)
        {
            var b=new Button { Content=text, Margin=new Thickness(0,0,8,0), MinHeight=37, VerticalAlignment=VerticalAlignment.Center };
            if(style!=null) b.Style=Look(style);
            if(action!=null) b.Click+=(s,e)=>action();
            return b;
        }
        static StackPanel Row(params UIElement[] children)
        {
            var p=new StackPanel { Orientation=Orientation.Horizontal };
            foreach(var child in children) p.Children.Add(child);
            return p;
        }
        static void DockAt(DockPanel panel,UIElement child,Dock where)
        {
            DockPanel.SetDock(child,where);
            panel.Children.Add(child);
        }
        static ScrollViewer Scroll(FrameworkElement view)
        {
            return new ScrollViewer { Content=view, VerticalScrollBarVisibility=ScrollBarVisibility.Auto, HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled };
        }
        static DockPanel Shell(Window dialog)
        {
            var p=new DockPanel {Margin=new Thickness(24,19,24,22)};
            dialog.Content=p;
            return p;
        }
        void OpenDirectory(Window w,string folder)
        {
            try
            {
                if(!Store.LocalPath(folder) || !Directory.Exists(folder)) throw new DirectoryNotFoundException();
                Process.Start(new ProcessStartInfo { FileName=folder, UseShellExecute=true, Verb="open" });
                if(w==Main) Status("已打开保存文件夹。");
            }
            catch(Exception ex) { Alert(w,Friendly.Error(ex)); }
        }
        void Preview() { MakePreview().ShowDialog(); }
        internal Window MakePreview()
        {
            string value=Message();
            var spec=Native?NativeRequest():null;
            var w=Dialog(Main,"预览发送内容",665,(photo==null?515:660)+(Native?65:0));
            var p=Shell(w);
            DockAt(p,Text("最终消息",21,"Ink",true),Dock.Top);
            var caption=Text(Native?"NAI 原生 · "+C.Selected+"  ·  "+(C.UseProxy?"系统代理设置":"直连")+"\n"+
                (C.BaseUrl==""?"尚未填写站点":C.BaseUrl+NativeSpec.Route)+"\n"+
                spec.Summary(String.IsNullOrWhiteSpace(Box("Seed").Text)?"随机":Box("Seed").Text.Trim())+" · 单次 1 张":
                (C.Selected==""?"尚未选择模型":C.Selected)+"\n目标 "+Count+" 张，最多发送 "+Count+" 次同样的消息。",14,"Sub");
            caption.Margin=new Thickness(0,9,0,15);
            DockAt(p,caption,Dock.Top);
            if(photo!=null)
            {
                var strip=new DockPanel {Margin=new Thickness(0,0,0,14)};
                var shown=Native?Pictures.Read(spec.PreparedPhoto(),300).Bitmap:photo.Bitmap;
                DockAt(strip,new Image { Source=shown, Stretch=Stretch.Uniform, Width=136, Height=127, Margin=new Thickness(0,0,14,0) },Dock.Left);
                string host=String.IsNullOrWhiteSpace(C.BaseUrl)?"尚未设置站点":new Uri(C.BaseUrl).GetLeftPart(UriPartial.Authority);
                strip.Children.Add(Text(Native?spec.ModeName+"  ·  "+(spec.Mode==3?"居中裁切":"等比适配")+
                    "\n\n将发送左侧预览图对应的 PNG 和提示词到 "+host+"。请确认本站支持此用法和计费方式。":
                    "角色参考图  ·  "+photo.Description+"\n\n每次请求都会将此图和下方文字一起发送到 "+host+"。模型需支持图片输入。",14,"Sub"));
                DockAt(p,strip,Dock.Top);
            }
            var feedback=Text("",14,"Sea");
            var copy=ActionButton(Native?"复制正向词":"复制文字",()=>CopyText(w,value,feedback),"Primary");
            copy.IsEnabled=value.Length>0;
            var row=Row(copy,ActionButton("返回编辑",w.Close),feedback);
            row.Margin=new Thickness(0,14,0,0);
            DockAt(p,row,Dock.Bottom);
            var t=Input(Native?"正向提示词\n"+value+"\n\n负面词\n"+(spec.Negative==""?"（空）":spec.Negative):value,200);
            t.Height=Double.NaN;
            t.IsReadOnly=true;
            p.Children.Add(t);
            return w;
        }
        internal Window MakeSettings(bool first, bool fetch)
        {
            var w=Dialog(Main,first?"首次设置":"工作台设置",654,790);
            var shell=Shell(w);
            var stack=new StackPanel {Margin=new Thickness(1,0,9,0)};
            stack.Children.Add(Text(first?"先选好图片存放位置":"连接与存储",23,"Ink",true));
            var intro=Text("只在你发起操作时连接站点。角色卡、图库记录和设置保留在本机。",14,"Sub");
            intro.Margin=new Thickness(0,6,0,4);
            stack.Children.Add(intro);
            stack.Children.Add(Caption("图片保存到"));
            var directory=Input(String.IsNullOrEmpty(db.Settings.Folder)?
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures),"NAI工作台"):db.Settings.Folder);
            directory.Name="OutputDirectory";
            var folderLine=new DockPanel();
            var browse=ActionButton("选择文件夹",()=>{
                using(var picker=new Forms.FolderBrowserDialog { Description="选择工作台的图片保存位置", SelectedPath=directory.Text, ShowNewFolderButton=true })
                {
                    if(picker.ShowDialog()==Forms.DialogResult.OK) directory.Text=picker.SelectedPath;
                }
            });
            browse.Margin=new Thickness(9,0,0,0);
            DockAt(folderLine,browse,Dock.Right);
            folderLine.Children.Add(directory);
            stack.Children.Add(folderLine);
            stack.Children.Add(Caption("接口模式"));
            var protocol=new ComboBox {Name="ApiMode",ItemsSource=new[]{"OpenAI 兼容 · 聊天生图","NovelAI 原生兼容 · ZIP 回图"},SelectedIndex=Native?1:0};
            stack.Children.Add(protocol);
            var heading=new DockPanel {Margin=new Thickness(0,13,0,5)};
            var official=ActionButton("填入官方站",null,"Quiet");
            official.ToolTip=NativeSpec.OfficialSite;
            var presets=Row(official);
            DockAt(heading,presets,Dock.Right);
            heading.Children.Add(Text("接口根地址（Base URL）",15,"Ink",true));
            stack.Children.Add(heading);
            var url=Input(""); url.Name="ApiRoot";
            stack.Children.Add(url);
            var example=Text("",13,"Sub");
            example.Margin=new Thickness(1,5,0,0);
            stack.Children.Add(example);
            stack.Children.Add(Caption("API Key"));
            var password=new PasswordBox { PasswordChar='●' };
            var hint=Text("",13,"Sub");
            hint.Margin=new Thickness(1,5,0,12);
            stack.Children.Add(password);
            stack.Children.Add(hint);
            var proxy=new CheckBox {Name="SystemProxy",Content="使用系统代理",FontSize=14,Foreground=Color("Ink"),VerticalContentAlignment=VerticalAlignment.Center};
            var proxyNote=Text("默认直连，不修改 Windows 网络设置。",13,"Sub");
            proxyNote.Margin=new Thickness(12,0,0,0);
            var network=new DockPanel {Margin=new Thickness(1,0,0,14)};
            DockAt(network,proxy,Dock.Left); network.Children.Add(proxyNote);
            stack.Children.Add(network);
            var test=ActionButton("测试连接");
            var pull=ActionButton("拉取模型",null,"Soft");
            var count=Text("",14,"Sub");
            stack.Children.Add(Row(test,pull,count));
            var diagnostics=new StackPanel();
            var keyStatus=Text("",14,"Ink",true);
            keyStatus.Name="LocalKeyState";
            var next=Text("保存后点「开始画」才会带 Key 请求出图，可能计费。",13,"Sub");
            next.Margin=new Thickness(0,4,0,0);
            diagnostics.Children.Add(keyStatus);
            diagnostics.Children.Add(next);
            var keyPanel=new Border {Child=diagnostics,Background=Color("Mint"),Padding=new Thickness(14,10,14,10),
                CornerRadius=new CornerRadius(10),Margin=new Thickness(0,12,0,0)};
            stack.Children.Add(keyPanel);
            var info=Text("",14,"Sub");
            info.Name="ConnectionStatus";
            info.Margin=new Thickness(0,13,0,10);
            DockAt(shell,info,Dock.Bottom);
            var save=ActionButton(first?"保存并进入":"保存设置",null,"Primary");
            var close=ActionButton("取消",w.Close);
            var stop=ActionButton("停止等待");
            stop.Visibility=Visibility.Collapsed;
            var actions=Row(save,close,stop);
            DockPanel.SetDock(actions,Dock.Bottom);
            shell.Children.Insert(0,actions);
            shell.Children.Add(Scroll(stack));
            bool native=false,reading=false;
            Endpoint profile=null;
            List<string> list=null;
            string cacheUrl="";
            Action keyState=()=>{
                keyPanel.Visibility=Visible(native);
                if(!native) return;
                var entered=password.Password;
                if(password.Password.Length>0) hint.Text="两种模式分开保存密钥。请勿把官方密钥交给第三方。";
                keyStatus.Foreground=Color("Ink");
                if(String.IsNullOrWhiteSpace(entered)) keyStatus.Text="API Key 未填写，仍可单独测试网络。";
                else
                {
                    try
                    {
                        keyStatus.Text=Api.CleanKey(entered)==entered.Trim()?"API Key 已填写，网络测试不会发送或验证它。":
                            "已识别 Bearer 前缀，保存时会自动去掉。密钥尚未验证。";
                    }
                    catch(ServiceException ex) { keyStatus.Text=ex.Message; keyStatus.Foreground=Brushes.Firebrick; }
                }
            };
            password.PasswordChanged+=(s,e)=>{
                if(reading) return;
                if(!native && password.Password.Length>0) hint.Text="密钥由当前 Windows 账户加密保存。更换站点需重新填写。";
                keyState();
            };
            Action resetProbe=()=>{
                if(native && !reading)
                {
                    info.Foreground=Color("Sub");
                    info.Text="网络测试可选。可直接保存设置，回到主页选模型。";
                }
            };
            proxy.Checked+=(s,e)=>resetProbe();
            proxy.Unchecked+=(s,e)=>resetProbe();
            Action choose=()=>{
                native=protocol.SelectedIndex==1;
                profile=native?db.Settings.NativeSite:db.Settings;
                reading=true;
                password.Clear();
                url.Text=cacheUrl=profile.BaseUrl;
                list=profile.Models;
                proxy.IsChecked=profile.UseProxy;
                presets.Visibility=Visible(native);
                example.Text=native?"自动追加 /ai/generate-image。使用兼容服务时，请手动填写其根地址。":"请填写服务商提供的根地址，按需保留 /v1 后缀。";
                hint.Text=native?"两种模式分开保存密钥。请勿把官方密钥交给第三方。":"密钥由当前 Windows 账户加密保存。更换站点需重新填写。";
                try { password.Password=Store.Unlock(profile); } catch { hint.Text="原密钥无法解密，请重新填写。"; }
                test.Content=native?"测试网络":"测试连接";
                pull.Visibility=Visible(!native);
                count.Text=native?"内置 V5 / V4.5，实际可用性由站点决定。":"已缓存 "+list.Count+" 个模型";
                info.Foreground=Color("Sub");
                info.Text=native?"网络测试可选。可直接保存设置，回到主页选模型。":
                    first?"可以先保存目录，稍后再设置接口。":"测试连接只读取模型列表，拉取后点「保存设置」生效。";
                reading=false;
                keyState();
            };
            protocol.SelectionChanged+=(s,e)=>choose();
            official.Click+=(s,e)=>url.Text=NativeSpec.OfficialSite;
            url.TextChanged+=(s,e)=>{
                if(reading) return;
                if(password.Password.Length>0)
                {
                    password.Clear();
                    hint.Text="地址已变化，请重新填写这个站点的 API Key。";
                }
                if(!native) count.Text=url.Text.Trim().TrimEnd('/')==cacheUrl?"已缓存 "+list.Count+" 个模型":"请重新拉取模型";
                info.Text=native?"网络测试可选。可直接保存设置，回到主页选模型。":"拉取模型后请保存设置。";
                info.Foreground=Color("Sub");
            };
            choose();
            CancellationTokenSource pending=null;
            Action<bool> load=async get=>{
                if(pending!=null) return;
                pending=new CancellationTokenSource();
                stack.IsEnabled=save.IsEnabled=false;
                stop.Visibility=Visibility.Visible;
                info.Foreground=Color("Sea");
                info.Text=get?"正在拉取模型…":"正在测试连接…";
                try
                {
                    if(native)
                    {
                        info.Text=await Api.NativeProbe(url.Text,proxy.IsChecked==true,pending.Token);
                        return;
                    }
                    string endpoint=Api.Normalize(url.Text);
                    using(var api=new Api(endpoint,password.Password,900,proxy.IsChecked==true))
                    {
                        var models=await api.Models(pending.Token);
                        var n=models.Count(Texts.IsImageModel);
                        if(get)
                        {
                            list=models; cacheUrl=endpoint;
                            count.Text="已拉取 "+models.Count+" 个模型";
                            info.Text="找到 "+n+" 个疑似生图模型。点保存后即可搜索和标星。";
                        }
                        else info.Text="连接成功，账户可见 "+models.Count+" 个模型，含 "+n+" 个疑似生图模型。";
                    }
                }
                catch(OperationCanceledException) { info.Text="已停止等待。"; }
                catch(Exception ex) { info.Foreground=Brushes.Firebrick; info.Text=Friendly.Error(ex); }
                finally { pending.Dispose(); pending=null; stack.IsEnabled=save.IsEnabled=true; stop.Visibility=Visibility.Collapsed; }
            };
            stop.Click+=(s,e)=> { if(pending!=null) pending.Cancel(); };
            test.Click+=(s,e)=>load(false);
            pull.Click+=(s,e)=>load(true);
            w.Closing+=(s,e)=> { if(pending!=null) pending.Cancel(); };
            save.Click+=(s,e)=>{
                try
                {
                    string site=String.IsNullOrWhiteSpace(url.Text)?"":native?NativeSpec.Root(url.Text):Api.Normalize(url.Text);
                    string key=password.Password.Trim();
                    if(key.Length>0) { key=Api.CleanKey(key); using(var api=new Api(site,key)) {} }
                    string folder=directory.Text.Trim().Trim('"');
                    Store.CheckFolder(folder);
                    var models=native?NativeSpec.Models.ToList():site==cacheUrl?list:new List<string>();
                    string selected=models.Contains(profile.Selected)?profile.Selected:models.FirstOrDefault(Texts.IsImageModel)??"";
                    var backup=new Endpoint();
                    backup.CopyFrom(profile);
                    bool wasNative=Native;
                    string oldFolder=db.Settings.Folder,oldSite=C.BaseUrl;
                    try
                    {
                        profile.EncryptedKey=Store.LockKey(key,site); profile.BaseUrl=site;
                        profile.UseProxy=proxy.IsChecked==true;
                        profile.Models=models; profile.Selected=selected;
                        db.Settings.Folder=folder; db.Settings.Native=native;
                        db.Save();
                    }
                    catch
                    {
                        profile.CopyFrom(backup);
                        db.Settings.Native=wasNative; db.Settings.Folder=oldFolder;
                        throw;
                    }
                    bool cleared=photo!=null && (wasNative!=native || oldSite!=site);
                    if(cleared) Attach(null);
                    UpdateModel(); ShowImage(current);
                    Status(cleared?"已更换接口，已移除本次参考图。请重新选角色或添加参考图。":
                        native?(key.Length>0?"已切换至 NAI 原生模式。可添加参考图或直接写提示词。":"已保存原生设置。出图前请填写本站 API Key。"):
                        "已保存设置。"+(models.Count==0?"填写接口与密钥后，点「拉取模型」。":"可搜索 "+models.Count+" 个模型。"));
                    w.Close();
                }
                catch(Exception ex) { info.Foreground=Brushes.Firebrick; info.Text=Friendly.Error(ex); }
            };
            if(fetch && !native && C.BaseUrl!="" && password.Password.Length>0) w.ContentRendered+=(s,e)=>{ if(!native) load(true); };
            return w;
        }
        void Settings(bool first,bool fetch) { MakeSettings(first,fetch).ShowDialog(); }

        public class ModelRow
        {
            public string Id { get;set; }
            public string Star { get;set; }

        }
        internal Popup CreateModelMenu()
        {
            var anchor=Btn("Picker");
            var popup=new Popup {PlacementTarget=anchor, Placement=PlacementMode.Bottom, StaysOpen=false, AllowsTransparency=true, VerticalOffset=3};
            var panel=new DockPanel { Margin=new Thickness(13) };
            popup.Child=new Border { Width=Math.Max(360,anchor.ActualWidth), Height=Math.Min(392,SystemParameters.WorkArea.Height-170),
                BorderBrush=Color("Line"), BorderThickness=new Thickness(1), CornerRadius=new CornerRadius(12), Background=Brushes.White,
                Child=panel, Resources=Main.Resources };
            var search=Input("");
            search.ToolTip=Native?"按 5-full 或 4-5 搜索。预设型号需站点支持。":"输入模型名的一部分，例如 nai-5";
            var searchLine=new DockPanel();
            DockAt(searchLine,Text("搜索  ",14,"Sub"),Dock.Left);
            searchLine.Children.Add(search);
            DockAt(panel,searchLine,Dock.Top);
            Button all=ActionButton("全部"), pics=ActionButton("生图"), fav=ActionButton("★ 常用");
            var tabs=Row(all,pics,fav);
            tabs.Margin=new Thickness(0,10,0,4);
            DockAt(panel,tabs,Dock.Top);
            var result=Text("",13,"Sub");
            DockAt(panel,result,Dock.Bottom);
            var options=new ListBox { FontFamily=Main.FontFamily, FontSize=14 };
            options.ItemTemplate=(DataTemplate)XamlReader.Parse(
              @"<DataTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'>
                <DockPanel><Button DockPanel.Dock='Right' Content='{Binding Star}' ToolTip='切换星标' FontSize='20' Foreground='#B47017' Padding='6,0' Background='Transparent' BorderThickness='0'/>
                <TextBlock VerticalAlignment='Center' Text='{Binding Id}' TextWrapping='Wrap' ToolTip='{Binding Id}'/></DockPanel></DataTemplate>");
            panel.Children.Add(options);
            int mode=0;
            Action<int> filter=which=>{
                mode=which;
                var rows=Texts.Find(C,search.Text,mode);
                var normal=(Style)Main.Resources[typeof(Button)];
                all.Style=mode==0?Look("Soft"):normal; pics.Style=mode==1?Look("Soft"):normal; fav.Style=mode==2?Look("Soft"):normal;
                var favorites=new HashSet<string>(C.Favorites);
                options.ItemsSource=rows.Select(id=>new ModelRow {Id=id,Star=favorites.Contains(id)?"★":"☆"}).ToList();
                result.Text=rows.Count==0?"没有匹配的模型。":rows.Count+" 个模型  ·  点名称选择，点星号收藏";
            };
            all.Click+=(s,e)=>filter(0); pics.Click+=(s,e)=>filter(1); fav.Click+=(s,e)=>filter(2);
            search.TextChanged+=(s,e)=>filter(mode);
            options.AddHandler(Button.ClickEvent,new RoutedEventHandler((s,e)=>{
                var b=e.OriginalSource as Button;
                if(b==null) return;
                var m=b.DataContext as ModelRow;
                if(m==null) return;
                if(!C.Favorites.Remove(m.Id)) C.Favorites.Add(m.Id);
                db.Save(); UpdateModel(); filter(mode);
                result.Text=C.Favorites.Contains(m.Id)?"已加入常用模型。":"已取消星标。";
                e.Handled=true;
            }));
            Action<ModelRow> select=m=>{
                if(m==null) return;
                C.Selected=m.Id; db.Save(); UpdateModel(); popup.IsOpen=false;
                Status("已选择模型。"+(Texts.IsImageModel(m.Id)?"":"这个模型可能只支持文字。"));
            };
            options.SelectionChanged+=(s,e)=>select(options.SelectedItem as ModelRow);
            panel.PreviewKeyDown+=(s,e)=>{
                if(e.Key==Key.Escape) popup.IsOpen=false;
                if(e.Key==Key.Enter && options.Items.Count>0) select((ModelRow)options.Items[0]);
            };
            filter(0);
            popup.Opened+=(s,e)=>search.Focus();
            return popup;
        }
        void ModelMenu()
        {
            CreateModelMenu().IsOpen=true;
        }
    }
}
