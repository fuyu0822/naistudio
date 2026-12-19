using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace NAIStudio
{
    internal partial class Studio
    {
        Border Tile(BitmapSource source, string fallback, int size)
        {
            var frame=new Border { Background=Color("Mint"), Width=size, Height=size, CornerRadius=new CornerRadius(9), Margin=new Thickness(0,0,12,0) };
            if (source!=null) frame.Background=new ImageBrush(source) { Stretch=Stretch.UniformToFill };
            else
            {
                var t=Text(fallback,18,"Sea",true);
                t.HorizontalAlignment=HorizontalAlignment.Center;
                frame.Child=t;
            }
            return frame;
        }
        BitmapSource Portrait(string avatar)
        {
            if(String.IsNullOrEmpty(avatar)) return null;
            try { return Pictures.Read(Convert.FromBase64String(avatar),160).Bitmap; } catch { return null; }
        }
        internal Window RoleEditor(Window owner, Character draft)
        {
            var w=Dialog(owner,"编辑角色卡",600,782);
            w.MinWidth=540;
            var shell=Shell(w);
            var contents=new StackPanel { Margin=new Thickness(0,0,8,0) };
            var name=Input(draft.Name);
            var positive=Input(draft.Prompt,91);
            var negative=Input(draft.Negative,64);
            var notes=Input(draft.Note,58);
            var face=Tile(Portrait(draft.Avatar),"图",62);
            var choose=ActionButton("选择头像",()=>{
                var file=new OpenFileDialog {Title="选择小头像", Filter="图片|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.webp"};
                if(file.ShowDialog(w)!=true) return;
                try
                {
                    if(new FileInfo(file.FileName).Length>Pictures.Limit) throw new InvalidDataException("头像图片不能超过 48 MB。");
                    draft.Avatar=Pictures.Avatar(File.ReadAllBytes(file.FileName));
                    face.Background=new ImageBrush(Portrait(draft.Avatar)){Stretch=Stretch.UniformToFill};
                    face.Child=null;
                }
                catch(Exception ex) { Alert(w,Friendly.Error(ex)); }
            });
            contents.Children.Add(Row(face,choose,ActionButton("清除",()=>{
                draft.Avatar=""; face.Background=Color("Mint"); face.Child=Text("  无",15,"Sea");
            },"Quiet")));
            contents.Children.Add(Caption("名字"));
            contents.Children.Add(name);
            contents.Children.Add(Caption("角色参考图（可选）"));
            var refPanel=new DockPanel{Margin=new Thickness(10,9,8,9)};
            var thumb=new Image {Width=77,Height=78,Stretch=Stretch.Uniform};
            RenderOptions.SetBitmapScalingMode(thumb,BitmapScalingMode.HighQuality);
            var blank=Text("未设置",13,"Sub");
            blank.HorizontalAlignment=HorizontalAlignment.Center;
            var picture=new Grid();
            picture.Children.Add(thumb);
            picture.Children.Add(blank);
            DockAt(refPanel,new Border {Background=Brushes.White,CornerRadius=new CornerRadius(8),
                Child=picture,Margin=new Thickness(0,0,12,0)},Dock.Left);
            var controls=new StackPanel {VerticalAlignment=VerticalAlignment.Center};
            refPanel.Children.Add(controls);
            var description=Text("选中角色会自动带图，点「开始画」才发送。",13,"Sub");
            description.Margin=new Thickness(1,6,0,0);
            var pick=ActionButton("选择参考图",null,"Soft");
            var use=ActionButton("用当前参考图");
            use.IsEnabled=photo!=null;
            use.ToolTip="把画图页正在使用的参考图存到角色卡";
            var clear=ActionButton("移除",null,"Quiet");
            controls.Children.Add(Row(pick,use,clear));
            controls.Children.Add(description);
            Action<ReferencePhoto> display=img=>{
                blank.Visibility=Visible(img==null);
                thumb.Source=img==null?null:img.Bitmap;
                pick.Content=img==null?"选择参考图":"更换参考图";
                clear.IsEnabled=draft.HasReference;
                description.Text=img==null?"选中角色会自动带图，点「开始画」才发送。":"选中角色会带上此图  ·  "+img.Description;
            };
            try { display(db.LoadReference(draft)); }
            catch { display(null); description.Text="原参考图无法读取，请重新选图或移除。"; }
            pick.Click+=(s,e)=>{
                var file=new OpenFileDialog { Title="选择存进角色卡的参考图",Filter="图片|*.png;*.jpg;*.jpeg;*.webp;*.bmp;*.gif;*.tiff;*.tif" };
                if(file.ShowDialog(w)!=true) return;
                try
                {
                    var image=ReferencePhoto.Open(file.FileName);
                    draft.SetReference(image); display(image);
                }
                catch(Exception ex) { Alert(w,"选图失败。"+Friendly.Error(ex)); }
            };
            use.Click+=(s,e)=>{ draft.SetReference(photo); display(photo); };
            clear.Click+=(s,e)=>{ draft.SetReference(null); display(null); };
            contents.Children.Add(new Border { Background=Color("Mint"),CornerRadius=new CornerRadius(10),Child=refPanel });
            contents.Children.Add(Caption("角色提示词（有参考图时可留空）"));
            contents.Children.Add(positive);
            contents.Children.Add(Caption("角色负面词（可选）"));
            contents.Children.Add(negative);
            contents.Children.Add(Caption("备注（仅本机和导出的角色卡可见）"));
            contents.Children.Add(notes);
            var save=ActionButton("保存角色",()=>{
                try
                {
                    draft.Name=name.Text;
                    draft.Prompt=positive.Text;
                    draft.Negative=negative.Text;
                    draft.Note=notes.Text;
                    draft.Validate();
                    w.DialogResult=true;
                }
                catch(Exception ex) { Alert(w,Friendly.Error(ex)); }
            },"Primary");
            var bar=Row(save,ActionButton("取消",w.Close));
            bar.Margin=new Thickness(0,17,0,0);
            DockAt(shell,bar,Dock.Bottom);
            shell.Children.Add(Scroll(contents));
            return w;
        }
        internal Window MakeRoles()
        {
            var w=Dialog(Main,"角色库",744,584);
            var shell=Shell(w);
            var list=new StackPanel {Margin=new Thickness(0,0,7,0)};
            var feedback=Text("点角色名即可使用。标有「含参考图」的角色会自动带图，开始画时一起发送。",14,"Sub");
            feedback.Margin=new Thickness(1,11,0,17);
            Action refresh=null;
            Action<Character,Character> edit=(draft,existing)=>{
                if(RoleEditor(w,draft).ShowDialog()!=true) return;
                var next=db.Roles.ToList();
                if(existing==null) next.Insert(0,draft);
                else next[next.IndexOf(existing)]=draft;
                db.SaveRoles(next);
                if(existing!=null && role==existing) SelectRole(draft);
                feedback.Text="已保存「"+draft.Name+"」，点名字即可使用。";
                refresh();
            };
            var heading=new DockPanel();
            DockAt(heading,Row(ActionButton("导入角色卡",()=>{
                var dialog=new OpenFileDialog {Title="导入工作台角色卡",Filter="JSON 角色卡|*.json"};
                if(dialog.ShowDialog(w)!=true) return;
                try { edit(Store.Import(dialog.FileName),null); }
                catch(Exception ex) { Alert(w,"无法导入。"+Friendly.Error(ex)); }
            }),ActionButton("＋ 新建角色",()=>edit(new Character(),null),"Primary")),Dock.Right);
            heading.Children.Add(Text("角色库",22,"Ink",true));
            DockAt(shell,heading,Dock.Top);
            DockAt(shell,feedback,Dock.Top);
            shell.Children.Add(Scroll(list));
            refresh=()=>{
                list.Children.Clear();
                if(db.Roles.Count==0)
                {
                    var empty=Text("还没有角色。新建一张卡，保存常用的外貌和服装描述。",16,"Sub");
                    empty.Margin=new Thickness(8,60,8,0); empty.TextAlignment=TextAlignment.Center;
                    list.Children.Add(empty);
                }
                foreach(var card in db.Roles)
                {
                    var bar=new DockPanel {Margin=new Thickness(0,6,0,6)};
                    var editB=ActionButton("编辑",()=>edit(card.Copy(),card));
                    var duplicate=ActionButton("复制",()=>{
                        var copy=card.Copy(); copy.Name=copy.Name+" 副本";
                        var next=db.Roles.ToList(); next.Insert(0,copy); db.SaveRoles(next);
                        feedback.Text="已复制「"+card.Name+"」。"; refresh();
                    });
                    var export=ActionButton("导出",()=>{
                        bool include=false;
                        if(card.HasReference)
                        {
                            var answer=MessageBox.Show(w,"要把参考图也存进导出的 JSON 吗？\n\n是　接收人可以看到并使用这张图\n否　只导出文字、备注和头像\n取消　停止导出","导出「"+card.Name+"」",MessageBoxButton.YesNoCancel,MessageBoxImage.Question,MessageBoxResult.No);
                            if(answer==MessageBoxResult.Cancel) return;
                            include=answer==MessageBoxResult.Yes;
                            if(!include && String.IsNullOrWhiteSpace(card.Prompt))
                            {
                                Alert(w,"这张卡只有参考图。若要不带图导出，请先补充角色提示词。");
                                return;
                            }
                        }
                        var save=new SaveFileDialog { Filter="JSON 角色卡|*.json", FileName="NAI_"+String.Join("_",card.Name.Split(Path.GetInvalidFileNameChars()))+".json", Title="导出角色卡" };
                        if(save.ShowDialog(w)!=true) return;
                        try { db.Export(save.FileName,card,include); feedback.Text=include?"角色卡已导出，含参考图、头像和备注。":"角色卡已导出，含头像和备注，未附参考图。"; }
                        catch(Exception ex) { Alert(w,Friendly.Error(ex)); }
                    });
                    var remove=ActionButton("删除",()=>{
                        if(!Confirm(w,"删除角色「"+card.Name+"」？已保存的图片和提示词会保留。")) return;
                        var next=db.Roles.ToList(); next.Remove(card); db.SaveRoles(next);
                        if(role==card) SelectRole(null);
                        feedback.Text="已删除角色。"; refresh();
                    },"Quiet");
                    remove.Foreground=Brushes.Firebrick;
                    DockAt(bar,Row(editB,duplicate,export,remove),Dock.Right);
                    var content=new DockPanel();
                    DockAt(content,Tile(Portrait(card.Avatar),System.Globalization.StringInfo.GetNextTextElement(card.Name),49),Dock.Left);
                    var col=new StackPanel {VerticalAlignment=VerticalAlignment.Center};
                    var title=Text(card.Name,16,"Ink",true);
                    var detail=Text((card.HasReference?"含参考图  ":"")+(card.Prompt??"").Replace("\r"," ").Replace("\n"," "),13,card.HasReference?"Sea":"Sub");
                    detail.TextWrapping=title.TextWrapping=TextWrapping.NoWrap;
                    detail.TextTrimming=title.TextTrimming=TextTrimming.CharacterEllipsis;
                    col.Children.Add(title); col.Children.Add(detail); content.Children.Add(col);
                    var add=ActionButton("",()=>{ SelectRole(card); w.Close(); },role==card?"Soft":null);
                    add.ToolTip=card.Prompt;
                    add.Padding=new Thickness(9);
                    add.Content=content; add.HorizontalContentAlignment=HorizontalAlignment.Stretch;
                    bar.Children.Add(add);
                    list.Children.Add(bar);
                }
            };
            refresh();
            w.MinWidth=630;
            return w;
        }
        void Roles() { MakeRoles().ShowDialog(); }

        internal Window MakeGallery()
        {
            var w=Dialog(Main,"本地图库",1020,742);
            w.MinWidth=790; w.MinHeight=490;
            var shell=Shell(w);
            var title=Text("本地图库",22,"Ink",true);
            title.Margin=new Thickness(0,0,0,16);
            DockAt(shell,title,Dock.Top);
            var left=new DockPanel { Width=244, Margin=new Thickness(0,0,20,0) };
            DockAt(shell,left,Dock.Left);
            var list=new ListBox();
            var right=new DockPanel();
            shell.Children.Add(right);
            var pic=new Image { Stretch=Stretch.Uniform, Cursor=Cursors.Hand, ToolTip="点击放大" };
            var placeholder=Text("还没有图片，画好第一张后就能在这里找到它。",15,"Sub");
            placeholder.TextAlignment=TextAlignment.Center;
            var display=new Grid {Margin=new Thickness(9)};
            display.Children.Add(pic); display.Children.Add(placeholder);
            var caption=Text("",14,"Sub");
            caption.MaxHeight=43;
            caption.Margin=new Thickness(0,10,0,8);
            var prompt=Input("",99); prompt.IsReadOnly=true;
            var feedback=Text("点击图片可放大。",13,"Sea");
            feedback.Margin=new Thickness(0,9,0,0);
            Entry active=null;
            pic.MouseLeftButtonUp+=(s,e)=> { if(active!=null) Zoom(w,active); };
            int page=0;
            const int perPage=24;
            Action refresh=null;
            var actions=new WrapPanel { Margin=new Thickness(0,11,0,0) };
            actions.Children.Add(ActionButton("复制提示词",()=>CopyText(w,active.Prompt,feedback),"Soft"));
            actions.Children.Add(ActionButton("另存为",()=>{
                string ext=Path.GetExtension(active.FilePath);
                var file=new SaveFileDialog { Filter="原格式图片|*"+ext,FileName=Path.GetFileName(active.FilePath),DefaultExt=ext };
                if(file.ShowDialog(w)!=true) return;
                try { File.Copy(active.FilePath,file.FileName,true); feedback.Text="图片已另存。"; }
                catch(Exception ex) { Alert(w,Friendly.Error(ex)); }
            }));
            actions.Children.Add(ActionButton("文件夹",()=>OpenDirectory(w,Path.GetDirectoryName(active.FilePath))));
            actions.Children.Add(ActionButton("在画布查看",()=>{ ShowImage(active); w.Close(); }));
            var use=ActionButton("作参考图",null,"Soft");
            use.Click+=async (s,e)=>{
                if(active==null) return;
                string path=active.FilePath;
                w.Close();
                await ReadReference(path);
            };
            actions.Children.Add(use);
            foreach(bool scene in new[]{false,true})
            {
            var collect=ActionButton(scene?"收藏场景":"收藏画师串",()=>{
                if(active==null) return;
                try
                {
                    var draft=FromGallery(active,prompt.SelectedText,scene);
                    var editor=MixEditor(w,draft,null,scene);
                    if(editor.ShowDialog()!=true) return;
                    if((bool)editor.Tag) {w.Close();return;}
                    feedback.Text=scene?"已把这张图与场景动作一起收藏。":"已把这张图和画师串一起收藏。";
                }
                catch(Exception ex){ Alert(w,"无法收藏这张图。"+Friendly.Error(ex)); }
            },"Soft");
            collect.ToolTip=scene?"收藏选中的文字或当时的场景词，并用这张图做例图。":"用这张图做例图。可在上方选中画师串，或使用生成时记录的画师串。";
            actions.Children.Add(collect);
            }
            foreach(Button button in actions.Children) button.Padding=new Thickness(8,5,8,5);
            var del=ActionButton("删除",()=>{
                var choice=MessageBox.Show(w,"是否同时永久删除原图？\n\n是　删除记录和原图\n否　只移除图库记录\n取消　保留所有内容\n\n"+active.FilePath,"删除图库记录",MessageBoxButton.YesNoCancel,MessageBoxImage.Warning,MessageBoxResult.Cancel);
                if(choice==MessageBoxResult.Cancel) return;
                try
                {
                    db.Remove(active,choice==MessageBoxResult.Yes);
                    ShowImage(current==active?db.Gallery.FirstOrDefault():current);
                    refresh();
                    feedback.Text=choice==MessageBoxResult.Yes?"已删除记录和原图。":"已移除记录，原图保留。";
                }
                catch(Exception ex) { Alert(w,Friendly.Error(ex)); }
            },"Quiet");
            del.Foreground=Brushes.Firebrick;
            actions.Children.Add(del);
            DockAt(right,feedback,Dock.Bottom);
            DockAt(right,actions,Dock.Bottom);
            DockAt(right,prompt,Dock.Bottom);
            DockAt(right,caption,Dock.Bottom);
            right.Children.Add(new Border { CornerRadius=new CornerRadius(11), Background=(Brush)Main.Resources["Dots"],Child=display });
            var prev=ActionButton("上一页",()=>{page--; refresh();});
            var next=ActionButton("下一页",()=>{page++; refresh();});
            var indicator=Text("",13,"Sub");
            var controls=Row(prev,next,indicator);
            controls.Margin=new Thickness(0,10,0,0);
            DockAt(left,controls,Dock.Bottom);
            left.Children.Add(list);
            list.SelectionChanged+=(s,e)=>{
                var item=list.SelectedItem as ListBoxItem;
                active=item==null?null:(Entry)item.Tag;
                actions.IsEnabled=active!=null;
                pic.Source=null;
                caption.Text=""; prompt.Text="";
                placeholder.Visibility=Visibility.Visible;
                placeholder.Text="还没有图片，画好第一张后就能在这里找到它。";
                if(active==null) return;
                feedback.Text="点击图片可放大。";
                caption.Text=(active.UsedReference?"用过参考图  ·  ":"")+active.Model+"   ·   "+active.When;
                caption.ToolTip=caption.Text+"\n"+active.FilePath;
                prompt.Text=active.Prompt+(String.IsNullOrEmpty(active.NativeDetails)?"":"\n\n"+active.NativeDetails);
                try { pic.Source=Pictures.Load(active.FilePath,1600); placeholder.Visibility=Visibility.Collapsed; }
                catch { placeholder.Text="原图不可用，仍可复制提示词。\n"+active.FilePath; }
            };
            refresh=()=>{
                list.Items.Clear();
                int total=Math.Max(1,(db.Gallery.Count+perPage-1)/perPage);
                title.Text="本地图库  ·  "+db.Gallery.Count+" 张";
                page=Math.Max(0,Math.Min(page,total-1));
                prev.IsEnabled=page>0; next.IsEnabled=page<total-1;
                indicator.Text=(page+1)+" / "+total;
                foreach(var record in db.Gallery.Skip(page*perPage).Take(perPage))
                {
                    BitmapSource thumb=null;
                    try { thumb=Pictures.Load(record.FilePath,126); } catch {}
                    var row=new DockPanel();
                    DockAt(row,Tile(thumb,"?",57),Dock.Left);
                    var detail=new StackPanel {VerticalAlignment=VerticalAlignment.Center};
                    detail.Children.Add(Text(record.When.Substring(5,11),14,"Ink",true));
                    detail.Children.Add(Text(record.Width+" × "+record.Height,13,"Sub"));
                    row.Children.Add(detail);
                    list.Items.Add(new ListBoxItem { Content=row, Tag=record });
                }
                actions.IsEnabled=list.Items.Count>0;
                if(list.Items.Count>0) list.SelectedIndex=0;
            };
            refresh();
            return w;
        }
        void Gallery() { MakeGallery().ShowDialog(); }
        void Zoom(Window owner,Entry item)
        {
            try
            {
                var source=Pictures.Load(item.FilePath,20000);
                var w=Dialog(owner,"查看原图",1100,820);
                w.WindowState=WindowState.Maximized;
                var p=Shell(w);
                var scroller=new ScrollViewer { HorizontalScrollBarVisibility=ScrollBarVisibility.Auto,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Background=(Brush)Main.Resources["Dots"] };
                var img=new Image { Source=source, Stretch=Stretch.Fill,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center };
                scroller.Content=img;
                double scale=1;
                var value=Text("",14,"Sub");
                Action<double> resize=z=>{
                    scale=Math.Max(0.01,Math.Min(6,z));
                    img.Width=source.PixelWidth*scale; img.Height=source.PixelHeight*scale;
                    value.Text=Math.Round(scale*100)+"%     "+item.Width+" × "+item.Height;
                };
                Action fit=()=>resize(Math.Min((scroller.ActualWidth-8)/source.PixelWidth,(scroller.ActualHeight-8)/source.PixelHeight));
                var tools=Row(ActionButton("适应窗口",fit),ActionButton("原始大小",()=>resize(1)),ActionButton("－",()=>resize(scale/1.25)),ActionButton("＋",()=>resize(scale*1.25)),value);
                tools.Margin=new Thickness(0,0,0,12); DockAt(p,tools,Dock.Top);
                p.Children.Add(scroller);
                w.ContentRendered+=(s,e)=>fit();
                scroller.PreviewMouseWheel+=(s,e)=>{ if((Keyboard.Modifiers&ModifierKeys.Control)!=0){ resize(scale*(e.Delta>0?1.2:1/1.2)); e.Handled=true; } };
                w.ShowDialog();
            }
            catch(Exception ex) { Alert(owner,Friendly.Error(ex)); }
        }
    }
}
