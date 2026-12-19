using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Web.Script.Serialization;
using Microsoft.Win32;

namespace NAIStudio
{
    internal sealed class ArtistMix
    {
        public string Name="", Tags="", Note="", ExampleId="";
        public bool Starred;
        // Optional relative viewport for a card thumbnail within a full example sheet.
        public double[] Focus {get;set;}
        public BitmapSource View(BitmapSource source)
        {
            if(source==null || Focus==null || Focus.Length!=4 ||
                Focus.Any(x=>Double.IsNaN(x)||x<0||x>1)) return source;
            int w=source.PixelWidth,h=source.PixelHeight;
            int x0=(int)(w*Focus[0]),y0=(int)(h*Focus[1]);
            int x1=(int)(w*Focus[2]),y1=(int)(h*Focus[3]);
            if(x1<=x0 || y1<=y0) return source;
            return new CroppedBitmap(source,new Int32Rect(x0,y0,x1-x0,y1-y0));
        }
        [ScriptIgnore] public ReferencePhoto NewExample;
        public ArtistMix Draft() { return (ArtistMix)MemberwiseClone(); }
        public void Validate()
        {
            if(String.IsNullOrWhiteSpace(Name) || String.IsNullOrWhiteSpace(Tags))
                throw new InvalidDataException("请填写收藏名字和提示词原文。");
            if(Name.Length>80 || Tags.Length>50000 || (Note??"").Length>5000)
                throw new InvalidDataException("名字最多 80 字，提示词最多 5 万字，备注最多 5000 字。");
            Name=Name.Trim();
            Note=Note??"";
        }
        public void SetExample(ReferencePhoto value) { ExampleId=""; NewExample=value; Focus=null; }
    }

    // Independent of the character's reference photo. Examples are never attached to requests.
    internal sealed class ArtistLibrary
    {
        readonly string index,examples;
        List<ArtistMix> items;
        readonly bool sceneLibrary;
        public ArtistLibrary(string home,bool scenes=false)
        {
            sceneLibrary=scenes;
            index=Path.Combine(home,scenes?"scenes.json":"artists.json");
            examples=Path.Combine(home,scenes?"scene-examples":"artist-examples");
        }
        List<ArtistMix> Items
        {
            get
            {
                if(items==null)
                {
                    var loaded=File.Exists(index)?Json.Parse<List<ArtistMix>>(File.ReadAllText(index)):new List<ArtistMix>();
                    if(loaded==null || loaded.Any(m=>m==null)) throw new InvalidDataException("收藏库读取失败，原文件已保留。");
                    foreach(var m in loaded) m.Validate();
                    items=loaded;
                }
                return items;
            }
        }
        public List<ArtistMix> Find(string search,bool stars)
        {
            string q=search.Trim();
            return Items.Where(m=>(!stars || m.Starred) && (m.Name+"\n"+m.Tags+"\n"+m.Note)
                .IndexOf(q,StringComparison.OrdinalIgnoreCase)>=0).OrderByDescending(m=>m.Starred).ToList();
        }
        string FileFor(string id)
        {
            Guid key;
            if(!Guid.TryParseExact(id,"N",out key) || id!=key.ToString("N"))
                throw new InvalidDataException("例图编号无效。");
            return Path.Combine(examples,id+".img");
        }
        public ReferencePhoto Picture(ArtistMix m)
        {
            if(m.NewExample!=null) return m.NewExample;
            if(String.IsNullOrEmpty(m.ExampleId)) return null;
            string path=FileFor(m.ExampleId);
            if(!File.Exists(path) || new FileInfo(path).Length>12*1024*1024)
                throw new InvalidDataException("例图已丢失或损坏，请重新选图。");
            return ReferencePhoto.Restore(File.ReadAllBytes(path),false);
        }
        public BitmapSource Thumb(ArtistMix m,int side)
        {
            try
            {
                if(m.NewExample!=null) return m.View(m.NewExample.Bitmap);
                return String.IsNullOrEmpty(m.ExampleId)?null:m.View(Pictures.Load(FileFor(m.ExampleId),m.Focus==null?side:Math.Min(1536,side*3)));
            }
            catch { return null; }
        }
        void Release(string id)
        {
            if(String.IsNullOrEmpty(id) || Items.Any(m=>m.ExampleId==id)) return;
            try { File.Delete(FileFor(id)); }
            catch(InvalidDataException) {} catch(IOException) {} catch(UnauthorizedAccessException) {}
        }
        public void Save(ArtistMix draft,ArtistMix old=null)
        {
            draft.Validate();
            var next=Items.ToList();
            if(old!=null)
            {
                int i=next.IndexOf(old);
                if(i<0 || old==draft) throw new InvalidDataException("收藏已变化，请重新打开。");
                next[i]=draft;
            }
            else next.Insert(0,draft);
            string created=null;
            try
            {
                if(draft.NewExample!=null)
                {
                    var bytes=draft.NewExample.Bytes();
                    Directory.CreateDirectory(examples);
                    string id=Guid.NewGuid().ToString("N");
                    using(var f=new FileStream(FileFor(id),FileMode.CreateNew,FileAccess.Write))
                    {
                        created=id;
                        f.Write(bytes,0,bytes.Length);
                    }
                    draft.ExampleId=id;
                }
                Json.Write(index,next);
            }
            catch
            {
                if(created!=null) { draft.ExampleId=""; Release(created); }
                throw;
            }
            items=next;
            draft.NewExample=null;
            if(old!=null) Release(old.ExampleId);
        }
        public void Delete(ArtistMix item)
        {
            var next=Items.ToList();
            if(!next.Remove(item)) throw new InvalidDataException("找不到这条收藏。");
            Json.Write(index,next);
            items=next;
            Release(item.ExampleId);
        }
        sealed class Portable
        {
            public string Name="", Tags="", Note="", Example="", Kind="";
            public Portable[] Cards {get;set;}
            public double[] Focus {get;set;}
        }
        public void Export(string file,ArtistMix item,bool include)
        {
            var pic=include?Picture(item):null;
            Json.Write(file,new Portable { Kind=sceneLibrary?"scene":"artist", Focus=include?item.Focus:null, Name=item.Name, Tags=item.Tags, Note=item.Note, Example=pic==null?"":pic.DataUrl });
        }
        public static ArtistMix Import(string file)
        {
            var rows=ReadCards(file,false);
            if(rows.Count!=1) throw new InvalidDataException("请选择单张卡片。");
            return rows[0];
        }
        public static List<ArtistMix> ReadCards(string file,bool scenes)
        {
            if(new FileInfo(file).Length>48*1024*1024) throw new InvalidDataException("收藏文件不能超过 48 MB。");
            var data=Json.Parse<Portable>(File.ReadAllText(file));
            if(data==null) throw new InvalidDataException("无法读取收藏。");
            var cards=data.Cards??new[]{data};
            if(cards.Length==0 || cards.Length>32) throw new InvalidDataException("每个文件里可以放 1 到 32 张卡。");
            if((!String.IsNullOrEmpty(data.Kind) && data.Kind!=(scenes?"scene":"artist")) ||
               cards.Any(x=>x==null || (!String.IsNullOrEmpty(x.Kind) && x.Kind!=(scenes?"scene":"artist"))))
                throw new InvalidDataException(scenes?"这不是场景动作包，请检查文件或到画师串库导入。":"这不是画师串包，请检查文件或到场景动作库导入。");
            return cards.Select(DecodeCard).ToList();
        }
        public int AddCards(List<ArtistMix> rows)
        {
            var next=Items.ToList();
            var fresh=new List<ArtistMix>();
            foreach(var row in rows)
            {
                row.Validate();
                if(!next.Concat(fresh).Any(x=>x.Name==row.Name && x.Tags==row.Tags)) fresh.Add(row);
            }
            if(fresh.Count==0) return 0;
            var files=new List<string>();
            try
            {
                foreach(var item in fresh)
                {
                    if(item.NewExample==null) continue;
                    Directory.CreateDirectory(examples);
                    string id=Guid.NewGuid().ToString("N");
                    var bytes=item.NewExample.Bytes();
                    using(var stream=new FileStream(FileFor(id),FileMode.CreateNew,FileAccess.Write))
                    {
                        files.Add(id);
                        stream.Write(bytes,0,bytes.Length);
                    }
                    item.ExampleId=id;
                }
                next.InsertRange(0,fresh);
                Json.Write(index,next);
            }
            catch
            {
                foreach(string id in files) Release(id);
                foreach(var item in fresh) if(item.NewExample!=null) item.ExampleId="";
                throw;
            }
            items=next;
            foreach(var item in fresh) item.NewExample=null;
            return fresh.Count;
        }
        static ArtistMix DecodeCard(Portable data)
        {
            var m=new ArtistMix {Name=data.Name,Tags=data.Tags,Note=data.Note};
            m.Validate();
            if(!String.IsNullOrEmpty(data.Example))
            {
                if(!data.Example.StartsWith("data:image/png;base64,",StringComparison.Ordinal) &&
                   !data.Example.StartsWith("data:image/jpeg;base64,",StringComparison.Ordinal))
                    throw new InvalidDataException("导入只接受内嵌的 PNG 或 JPEG 例图。");
                m.SetExample(ReferencePhoto.Restore(Convert.FromBase64String(data.Example.Substring(data.Example.IndexOf(',')+1)),true));
                m.Focus=data.Focus;
            }
            return m;
        }
    }

    internal partial class Studio
    {
        ArtistMix mix,sceneMix;
        internal void ApplyMix(ArtistMix value,bool scene=false)
        {
            if(scene) sceneMix=value; else mix=value;
            string key=scene?"Scene":"Style";
            Get<Border>(key+"Chip").Visibility=Visible(value!=null);
            Btn("Add"+key).Visibility=Visible(value==null);
            Label(key+"Label").Text=value==null?"":(scene?"场景  ·  ":"画风  ·  ")+value.Name;
            Label(key+"Label").ToolTip=value==null?null:value.Tags;
            var thumb=Get<Border>(key+"Thumb");
            var lib=scene?db.Scenes:db.Artists;
            var bitmap=value==null?null:lib.Thumb(value,90);
            thumb.Background=bitmap==null?null:new ImageBrush(bitmap){Stretch=Stretch.UniformToFill};
            thumb.Visibility=Visible(bitmap!=null);
            Get<ScrollViewer>("FormScroll").ScrollToTop();
            UpdateHint();
            Status(value==null?"已移除本次"+(scene?"场景动作":"画师串")+"，收藏仍保留。":
                "已套用「"+value.Name+"」。"+(scene?"可直接开始画，也能补充细节。":"只发送画师串文字，例图不上传。"));
        }
        void UpdateHint()
        {
            Label("Hint").Text=sceneMix!=null?"场景动作已选好，这里可以留空。\n想加细节？直接写在这里。":
                photo==null?"描述想画的画面，或直接粘贴提示词。\n支持画师串和 NAI 权重语法。":
                "例如：参考图中角色的发型和五官，换上白色外套，站在雨后的车站。";
        }
        internal void SaveMix(ArtistMix draft,ArtistMix old,bool apply,bool scene=false)
        {
            (scene?db.Scenes:db.Artists).Save(draft,old);
            if(apply || (old!=null && (scene?sceneMix:mix)==old)) ApplyMix(draft,scene);
        }
        internal void DeleteMix(ArtistMix value,bool scene=false)
        {
            (scene?db.Scenes:db.Artists).Delete(value);
            if((scene?sceneMix:mix)==value) ApplyMix(null,scene);
        }
        void ViewExample(Window owner,BitmapSource src)
        {
            if(src==null) return;
            var win=Dialog(owner,"查看例图",900,820);
            win.Background=Color("Ink");
            win.Content=new Image { Source=src, Stretch=Stretch.Uniform, Margin=new Thickness(12) };
            win.ShowDialog();
        }
        internal Window MixEditor(Window parent, ArtistMix draft, ArtistMix old,bool scene=false)
        {
            var lib=scene?db.Scenes:db.Artists;
            string noun=scene?"场景动作":"画师串";
            var win=Dialog(parent,(old==null?"新建":"编辑")+noun,665,738);
            win.MinWidth=538;
            var shell=Shell(win);
            var content=new StackPanel { Margin=new Thickness(0,0,9,0) };
            var title=Text((old==null?"收藏":"编辑")+noun,22,"Ink",true);
            content.Children.Add(title);
            var name=Input(draft.Name);
            var tags=Input(draft.Tags,105);
            string initialTags=tags.Text;
            var note=Input(draft.Note,63);
            content.Children.Add(Caption("名字"));
            content.Children.Add(name);
            content.Children.Add(Caption(scene?"场景与动作提示词":"画师串原文"));
            content.Children.Add(tags);
            var tip=Text(scene?"可单独使用。画图页输入框里的补充文字会接在这段之后。":"会原样放在场景词前，保留换行和权重。",13,"Sub");
            tip.Margin=new Thickness(0,5,0,0);
            content.Children.Add(tip);
            content.Children.Add(Caption(scene?"场景例图（可选）":"画风例图（可选）"));
            var preview=new Image {Stretch=Stretch.Uniform,Cursor=Cursors.Hand,ToolTip="点击放大"};
            RenderOptions.SetBitmapScalingMode(preview,BitmapScalingMode.HighQuality);
            var empty=Text("拖入一张图片",14,"Sub");
            empty.HorizontalAlignment=HorizontalAlignment.Center;
            var layer=new Grid();
            layer.Children.Add(preview);
            layer.Children.Add(empty);
            var area=new DockPanel {Margin=new Thickness(10)};
            var frame=new Border {Width=145,Height=142,Background=Brushes.White,
                CornerRadius=new CornerRadius(8),Padding=new Thickness(4),Child=layer,Margin=new Thickness(0,0,15,0)};
            DockAt(area,frame,Dock.Left);
            var buttons=new StackPanel {VerticalAlignment=VerticalAlignment.Center};
            var pick=ActionButton("选择例图",null,"Soft");
            var paste=ActionButton("粘贴图片");
            var paint=ActionButton("用当前画布");
            paint.IsEnabled=current!=null && File.Exists(current.FilePath);
            var clear=ActionButton("移除例图",null,"Quiet");
            var bottom=Row(paint,clear);
            bottom.Margin=new Thickness(0,7,0,7);
            buttons.Children.Add(Row(pick,paste));
            buttons.Children.Add(bottom);
            var hint=Text("只在本机展示。例图不会发给模型。",13,"Sub");
            buttons.Children.Add(hint);
            area.Children.Add(buttons);
            var drop=new Border { Background=new SolidColorBrush(System.Windows.Media.Color.FromRgb(244,243,252)),
                CornerRadius=new CornerRadius(12),Child=area,AllowDrop=true };
            content.Children.Add(drop);
            Action<ReferencePhoto> display=pic=>{
                preview.Source=pic==null?null:draft.View(pic.Bitmap);
                empty.Visibility=Visible(pic==null);
                clear.IsEnabled=pic!=null || !String.IsNullOrEmpty(draft.ExampleId);
                pick.Content=pic==null?"选择例图":"更换例图";
                hint.Text=pic==null?"只在本机展示。例图不会发给模型。":"点图放大  ·  "+pic.Description+"\n例图只在本机展示。";
            };
            Action<Func<ReferencePhoto>> replace=load=>{
                try { var img=load(); draft.SetExample(img); display(img); }
                catch(Exception ex){ Alert(win,"选择例图失败。"+Friendly.Error(ex)); }
            };
            try { display(lib.Picture(draft)); }
            catch { display(null); hint.Text="例图无法读取，可换一张或移除。"; }
            preview.MouseLeftButtonUp+=(s,e)=>{ if(preview.Source!=null) ViewExample(win,lib.Picture(draft).Bitmap); };
            pick.Click+=(s,e)=>{
                var f=new OpenFileDialog {Title="选择例图",Filter="图片|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.webp;*.tif;*.tiff"};
                if(f.ShowDialog(win)==true) replace(()=>ReferencePhoto.Open(f.FileName));
            };
            paste.Click+=(s,e)=>replace(()=>{
                var image=Clipboard.GetImage();
                if(image==null) throw new InvalidDataException("剪贴板里没有图片，请先复制一张。");
                return ReferencePhoto.Prepare(image,false);
            });
            clear.Click+=(s,e)=>replace(()=>null);
            paint.Click+=(s,e)=>replace(()=>ReferencePhoto.Open(current.FilePath));
            drop.DragOver+=(s,e)=>{ e.Effects=e.Data.GetDataPresent(DataFormats.FileDrop)?DragDropEffects.Copy:DragDropEffects.None; e.Handled=true; };
            drop.Drop+=(s,e)=>{
                e.Handled=true;
                var files=e.Data.GetData(DataFormats.FileDrop) as string[];
                if(files==null || files.Length!=1) {Alert(win,"每条收藏请拖入一张例图。");return;}
                replace(()=>ReferencePhoto.Open(files[0]));
            };
            content.Children.Add(Caption("备注（仅在本机和导出的收藏里显示）"));
            content.Children.Add(note);
            Action<bool> save=use=>{
                try
                {
                    draft.Name=name.Text;
                    // WPF normalizes line endings when displaying a multiline string.
                    if(tags.Text!=initialTags) draft.Tags=tags.Text;
                    draft.Note=note.Text;
                    SaveMix(draft,old,use,scene);
                    win.Tag=use;
                    win.DialogResult=true;
                }
                catch(Exception ex) { Alert(win,Friendly.Error(ex)); }
            };
            var actions=Row(ActionButton("保存并使用",()=>save(true),"Primary"),ActionButton("保存",()=>save(false)),ActionButton("取消",win.Close));
            actions.Margin=new Thickness(0,17,0,0);
            DockAt(shell,actions,Dock.Bottom);
            shell.Children.Add(Scroll(content));
            return win;
        }
        internal ArtistMix FromGallery(Entry entry,string selection,bool scene=false)
        {
            var stored=scene?entry.SceneTags:entry.MixTags;
            var draft=new ArtistMix { Name=(scene?entry.SceneName:entry.MixName)??"", Tags=String.IsNullOrWhiteSpace(selection)?(stored??""):selection };
            draft.SetExample(ReferencePhoto.Open(entry.FilePath));
            return draft;
        }
        internal Window MakeArtists(bool scene=false)
        {
            var lib=scene?db.Scenes:db.Artists;
            var noun=scene?"场景动作":"画师串";
            var titleText=noun+"收藏库";
            var w=Dialog(Main,titleText,962,794);
            w.MinWidth=665; w.MinHeight=490;
            var shell=Shell(w);
            var title=Text(titleText,22,"Ink",true);
            var heading=new DockPanel();
            var add=ActionButton("＋ 新建"+noun,null,"Primary");
            var import=ActionButton("导入");
            DockAt(heading,Row(import,add),Dock.Right);
            heading.Children.Add(title);
            DockAt(shell,heading,Dock.Top);
            var help=Text(scene?"点例图或名字直接使用，无需另写场景。可与画师串和角色同时使用。":"点例图或名字直接使用。每次一串，例图仅在本机展示。",14,"Sub");
            help.Margin=new Thickness(0,7,0,15);
            DockAt(shell,help,Dock.Top);
            var filter=new DockPanel {Margin=new Thickness(0,0,0,8)};
            var all=ActionButton("全部",null,"Soft");
            var starred=ActionButton("★ 星标");
            var search=Input("");
            search.Name="FindMix";
            var field=new Grid {Margin=new Thickness(0,0,9,0)};
            var hint=Text(scene?"搜索场景、动作、提示词或备注":"搜索名字、画师标签或备注",14,"Sub");
            hint.IsHitTestVisible=false;
            hint.Margin=new Thickness(14,0,0,0);
            field.Children.Add(search); field.Children.Add(hint);
            DockAt(filter,Row(all,starred),Dock.Right);
            filter.Children.Add(field);
            DockAt(shell,filter,Dock.Top);
            int page=0;
            bool stars=false;
            const int pageSize=12;
            var cards=new WrapPanel();
            var scroll=Scroll(cards);
            var layout=new Grid();
            var none=new StackPanel {VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Center};
            var noTitle=Text("还没有收藏"+noun,20,"Ink",true);
            noTitle.HorizontalAlignment=HorizontalAlignment.Center;
            var noDetail=Text("把喜欢的"+noun+"和例图放在一张卡片里。",15,"Sub");
            noDetail.HorizontalAlignment=HorizontalAlignment.Center;
            noDetail.Margin=new Thickness(0,10,0,18);
            var first=ActionButton("＋ 新建"+noun,null,"Primary");
            first.HorizontalAlignment=HorizontalAlignment.Center;
            none.Children.Add(noTitle); none.Children.Add(noDetail); none.Children.Add(first);
            var prev=ActionButton("上一页");
            var next=ActionButton("下一页");
            var indicator=Text("",14,"Sub");
            indicator.Margin=new Thickness(7,0,14,0);
            var nav=Row(prev,indicator,next);
            nav.Margin=new Thickness(0,8,0,0);
            nav.HorizontalAlignment=HorizontalAlignment.Center;
            DockAt(shell,nav,Dock.Bottom);
            layout.Children.Add(scroll); layout.Children.Add(none); shell.Children.Add(layout);
            Action adjust=()=>{
                double width=scroll.ViewportWidth>0?scroll.ViewportWidth:scroll.ActualWidth-20;
                int across=Math.Max(2,Math.Min(5,(int)(width/265)));
                cards.ItemWidth=Math.Max(228,Math.Floor(width/across)-1);
            };
            scroll.ScrollChanged+=(s,e)=>{ if(e.ViewportWidthChange!=0) adjust(); };
            scroll.SizeChanged+=(s,e)=>adjust();
            Action refresh=null;
            Action<ArtistMix,ArtistMix> edit=(draft,old)=>{
                var editor=MixEditor(w,draft,old,scene);
                if(editor.ShowDialog()!=true) return;
                if((bool)editor.Tag) {w.Close();return;}
                if(old==null) { page=0; stars=false; search.Clear(); }
                help.Text="已保存「"+draft.Name+"」。点卡片即可使用。";
                refresh();
            };
            Action<ArtistMix> export=item=>{
                bool include=false;
                if(!String.IsNullOrEmpty(item.ExampleId))
                {
                    var result=MessageBox.Show(w,"要把例图一起导出吗？选择「否」只导出名字、原文和备注。",
                        "导出"+noun,MessageBoxButton.YesNoCancel,MessageBoxImage.Question,MessageBoxResult.No);
                    if(result==MessageBoxResult.Cancel) return;
                    include=result==MessageBoxResult.Yes;
                }
                var save=new SaveFileDialog {Title="导出"+noun,Filter=noun+" JSON|*.json",FileName=noun+"_"+String.Join("_",item.Name.Split(Path.GetInvalidFileNameChars()))+".json"};
                if(save.ShowDialog(w)!=true) return;
                lib.Export(save.FileName,item,include);
                help.Text=include?"已导出收藏和例图。":"已导出收藏文字和备注。";
            };
            refresh=()=>{
                var currentCard=scene?sceneMix:mix;
                var matches=lib.Find(search.Text,stars);
                int total=Math.Max(1,(matches.Count+pageSize-1)/pageSize);
                page=Math.Min(total-1,Math.Max(0,page));
                title.Text=titleText+"  ·  "+matches.Count;
                nav.Visibility=Visible(total>1);
                none.Visibility=Visible(matches.Count==0);
                bool noFilter=!stars && String.IsNullOrWhiteSpace(search.Text);
                noTitle.Text=noFilter?"还没有收藏"+noun:"没有匹配的"+noun;
                noDetail.Text=noFilter?"把喜欢的"+noun+"和例图放在一张卡片里。":"试试换个关键词，或切回「全部」。";
                first.Visibility=Visible(noFilter);
                all.Style=stars?(Style)Main.Resources[typeof(Button)]:Look("Soft");
                starred.Style=stars?Look("Soft"):(Style)Main.Resources[typeof(Button)];
                prev.IsEnabled=page>0; next.IsEnabled=page<total-1;
                indicator.Text=(page+1)+" / "+total;
                cards.Children.Clear();
                foreach(var item in matches.Skip(page*pageSize).Take(pageSize))
                {
                    var body=new DockPanel();
                    var textArea=new StackPanel {Margin=new Thickness(5,7,5,3)};
                    var name=Text(item.Name,16,item==currentCard?"Sea":"Ink",true);
                    var detail=Text(item.Tags.Replace("\r"," ").Replace("\n"," "),13,"Sub");
                    name.TextWrapping=detail.TextWrapping=TextWrapping.NoWrap;
                    name.TextTrimming=detail.TextTrimming=TextTrimming.CharacterEllipsis;
                    detail.Margin=new Thickness(0,3,0,0);
                    textArea.Children.Add(name);textArea.Children.Add(detail);
                    var image=lib.Thumb(item,500);
                    var layers=new Grid();
                    var pic=new Border { Height=162, CornerRadius=new CornerRadius(9),Background=Color("Mint"), Child=layers };
                    if(image!=null)
                    {
                        pic.Background=new ImageBrush(image){Stretch=Stretch.UniformToFill,Opacity=0.12};
                        var sample=new Image { Source=image,Stretch=Stretch.Uniform,Margin=new Thickness(0,2,0,2) };
                        RenderOptions.SetBitmapScalingMode(sample,BitmapScalingMode.HighQuality);
                        layers.Children.Add(sample);
                    }
                    else
                    {
                        var initials=Text(String.IsNullOrEmpty(item.ExampleId)?"暂无例图":"例图不可用",15,"Sea");
                        initials.HorizontalAlignment=HorizontalAlignment.Center;
                        layers.Children.Add(initials);
                    }
                    if(item==currentCard)
                    {
                        var flag=new Border { Background=Color("Sea"),CornerRadius=new CornerRadius(6),Padding=new Thickness(10,4,10,4),
                            VerticalAlignment=VerticalAlignment.Top,HorizontalAlignment=HorizontalAlignment.Left,Margin=new Thickness(9),
                            Child=new TextBlock{Text="使用中",Foreground=Brushes.White,FontSize=13}};
                        layers.Children.Add(flag);
                    }
                    var top=new StackPanel();
                    top.Children.Add(pic); top.Children.Add(textArea);
                    var apply=ActionButton("",()=>{ApplyMix(item,scene); w.Close();},"Quiet");
                    apply.Margin=new Thickness(0);
                    apply.Name="ChooseMix";apply.Tag=item;
                    apply.HorizontalContentAlignment=HorizontalAlignment.Stretch;
                    apply.Padding=new Thickness(2);
                    apply.Content=top;
                    var desc=String.IsNullOrEmpty(item.Note)?item.Tags:item.Note+"\n"+item.Tags;
                    apply.ToolTip=new TextBlock {Text=desc.Length>520?desc.Substring(0,520)+"…":desc,TextWrapping=TextWrapping.Wrap,MaxWidth=390};
                    var row=new DockPanel {Margin=new Thickness(1,0,1,0)};
                    var star=ActionButton(item.Starred?"★":"☆",()=>{
                        var updated=item.Draft();
                        updated.Starred=!updated.Starred;
                        SaveMix(updated,item,false,scene);
                        help.Text=updated.Starred?"已加星，星标收藏优先显示。":"已取消星标。";
                        refresh();
                    },"Quiet");
                    star.ToolTip="切换星标"; star.FontSize=21; star.Padding=new Thickness(6,0,6,0);
                    star.Foreground=Brushes.DarkGoldenrod;
                    var editB=ActionButton("编辑",()=>edit(item.Draft(),item),"Quiet");
                    var copy=ActionButton(scene?"复制词":"复制串",()=>CopyText(w,item.Tags,help),"Quiet");
                    var more=ActionButton("···",null,"Quiet");
                    more.Margin=new Thickness(0);
                    more.ToolTip="查看例图和原文、复制卡片、导出或删除";
                    var menu=new ContextMenu { FontFamily=Main.FontFamily, FontSize=15 };
                    Action<string,Action> addMenu=(label,action)=>{
                        var mi=new MenuItem { Header=label,Padding=new Thickness(9,6,14,6) };
                        mi.Click+=(s,e)=>action();
                        menu.Items.Add(mi);
                    };
                    if(image!=null) addMenu("查看完整例图",()=>ViewExample(w,lib.Picture(item).Bitmap));
                    addMenu("查看与复制原文",()=>MakeCopyWindow(w,item.Tags).ShowDialog());
                    addMenu("复制卡片",()=>{
                        var clone=item.Draft();
                        clone.Name=clone.Name+" 副本";
                        clone.Starred=false;
                        edit(clone,null);
                    });
                    addMenu("导出收藏",()=>export(item));
                    addMenu("删除收藏",()=>{
                        if(!Confirm(w,"删除「"+item.Name+"」和它的例图？图库原图和角色卡都会保留。")) return;
                        DeleteMix(item,scene); refresh(); help.Text="已删除收藏。";
                    });
                    more.Click+=(s,e)=>{menu.PlacementTarget=more;menu.IsOpen=true;};
                    DockAt(row,more,Dock.Right);
                    row.Children.Add(Row(star,editB,copy));
                    DockAt(body,row,Dock.Bottom);body.Children.Add(apply);
                    cards.Children.Add(new Border {Background=Brushes.White,CornerRadius=new CornerRadius(14),Padding=new Thickness(6,6,6,3),
                        Margin=new Thickness(2,6,9,6),BorderBrush=Color(item==currentCard?"Sea":"Line"),BorderThickness=new Thickness(1),Child=body});
                }
                adjust();
                scroll.ScrollToTop();
            };
            prev.Click+=(s,e)=>{page--;refresh();}; next.Click+=(s,e)=>{page++;refresh();};
            search.TextChanged+=(s,e)=>{page=0;hint.Visibility=Visible(search.Text.Length==0);refresh();};
            all.Click+=(s,e)=>{page=0;stars=false;refresh();};
            starred.Click+=(s,e)=>{page=0;stars=true;refresh();};
            RoutedEventHandler create=(s,e)=>edit(new ArtistMix(),null);
            add.Click+=create; first.Click+=create;
            import.Click+=async (s,e)=>{
                var f=new OpenFileDialog {Title="导入"+noun,Filter=noun+" JSON|*.json"};
                if(f.ShowDialog(w)!=true) return;
                try
                {
                    string file=f.FileName;
                    string previous=help.Text;
                    List<ArtistMix> cardsToAdd;
                    try
                    {
                        shell.IsEnabled=false;
                        help.Text="正在本机读取卡片和例图，请稍等…";
                        w.Cursor=Cursors.Wait;
                        cardsToAdd=await Task.Run(()=>ArtistLibrary.ReadCards(file,scene));
                    }
                    finally { shell.IsEnabled=true; w.Cursor=null; help.Text=previous; }
                    if(!w.IsVisible) return;
                    if(cardsToAdd.Count==1) { edit(cardsToAdd[0],null); return; }
                    if(!Confirm(w,"将 "+cardsToAdd.Count+" 张卡片导入"+titleText+"？\n\n名字和提示词都相同的收藏会跳过，不覆盖已有内容。")) return;
                    int added=lib.AddCards(cardsToAdd);
                    page=0; stars=false; search.Clear(); refresh();
                    help.Text="已导入 "+added+" 张，跳过 "+(cardsToAdd.Count-added)+" 张重复收藏。点卡片即可使用。";
                }
                catch(Exception ex){ if(w.IsVisible) Alert(w,"导入失败。"+Friendly.Error(ex)); }
            };
            refresh();
            return w;
        }
    }
}
