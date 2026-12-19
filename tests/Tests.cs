using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace NAIStudio
{
    internal class Tests
    {
        static string home;
        static int passed;
        const string Model="「示例站」生图-nai-5-full[0.06]";
        const string Prompt="1.2::artist xxx::, sunset,  花海\n  soft light  ";
        static readonly string token="fixture-"+Guid.NewGuid().ToString("N");
        static void Check(bool ok,string title)
        {
            if(!ok) throw new Exception("FAILED "+title);
            Console.WriteLine("PASS "+title);
            passed++;
        }
        static void Capture(Window w, string name, int width=0,int height=0)
        {
            var root=(FrameworkElement)w.Content;
            int x=width==0?(int)w.Width-16:width, y=height==0?(int)w.Height-38:height;
            var layout=new Size(x,y);
            root.Measure(layout); root.Arrange(new Rect(layout)); root.UpdateLayout();
            var image=new RenderTargetBitmap(x,y,96,96,PixelFormats.Pbgra32);
            var canvas=new DrawingVisual();
            using(var ctx=canvas.RenderOpen())
            {
                ctx.DrawRectangle(w.Background,null,new Rect(layout));
            }
            image.Render(canvas);
            image.Render(root);
            var encoder=new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(image));
            using(var file=File.Create(Path.Combine(home,name+".png"))) encoder.Save(file);
            Check(root.ActualWidth>0 && root.ActualHeight>0,"render "+name);
        }
        [STAThread]
        public static int Main(string[] args)
        {
            try
            {
                if(args.Length==2 && args[0]=="--reopen")
                {
                    home=args[1];
                    new Application();
                    var store=new Store(Path.Combine(home,"profile"));
                    var instance=new Studio(store,false);
                    var window=instance.Main;
                    var restoredStyle=store.Artists.Find("海风",false).Single();
                    Check(restoredStyle.Starred && store.Artists.Picture(restoredStyle).Bitmap!=null && restoredStyle.Tags==MixText,"new process restores saved tags, example and favorite");
                    var savedScene=store.Scenes.Find("窗边",true).Single();
                    Check(savedScene.Tags.Contains("by the window") && store.Scenes.Picture(savedScene).Bitmap!=null,"new process restores scene tags, example and star");
                    instance.SelectRole(store.Roles.Single());
                    Check(((Image)window.FindName("RefImage")).Source!=null && ((TextBlock)window.FindName("RefName")).Text.StartsWith("来自角色卡"),"separate process automatically loads card picture");
                    Check(store.Gallery.Count==6 && store.Settings.Selected==Model && store.Settings.Favorites.Contains(Model) &&
                        store.Roles.Single().Name=="测试角色" && store.Settings.Folder==Path.Combine(home,"图片") &&
                        store.Key().StartsWith("fixture-") && ((Image)window.FindName("Photo")).Source!=null,"independent process restored settings, DPAPI, character and canvas");
                    return 0;
                }
                home=Path.Combine(args.Length>0 && args[0]!=""?Path.GetFullPath(args[0]):Path.GetTempPath(),"NAICheck_"+Guid.NewGuid().ToString("N").Substring(0,8));
                Directory.CreateDirectory(home);
                Console.WriteLine(home);
                var app=new Application();
                app.ShutdownMode=ShutdownMode.OnExplicitShutdown;
                var db=new Store(Path.Combine(home,"profile"));
                var ui=new Studio(db,false);
                Capture(ui.Main,"main",1174,780);
                Capture(ui.MakeSettings(true,false),"settings");
                Capture(ui.MakeRoles(),"roles-empty");
                Capture(ui.RoleEditor(ui.Main,new Character()),"edit");
                Capture(ui.MakeGallery(),"gallery-empty");
                Capture(ui.Main,"small",890,585);
                Run(db,ui);
                Console.WriteLine("All checks passed: "+passed);
                return 0;
            }
            catch(Exception e)
            {
                Console.Error.WriteLine(e.ToString().Replace(token,"[redacted]"));
                return 1;
            }
        }
        static IEnumerable<T> Descendants<T>(DependencyObject root) where T:DependencyObject
        {
            for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++)
            {
                var child=VisualTreeHelper.GetChild(root,i);
                if(child is T) yield return (T)child;
                foreach(var inner in Descendants<T>(child)) yield return inner;
            }
        }
        static void Click(Button b) { b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent,b)); }
        static void ModelTest(Studio studio, Config config)
        {
            var popup=studio.CreateModelMenu();
            var frame=(Border)popup.Child;
            popup.Child=null;
            var host=new Window {Content=frame, Width=440, Height=444, FontFamily=studio.Main.FontFamily, Background=Brushes.White};
            Capture(host,"dropdown");
            var input=Descendants<TextBox>(frame).First();
            var list=Descendants<ListBox>(frame).First();
            input.Text="示例站";
            frame.UpdateLayout();
            Check(list.Items.Count==1,"model dropdown live search");
            var star=Descendants<Button>(list).First(b=>b.ToolTip!=null && b.ToolTip.ToString()=="切换星标");
            Click(star);
            frame.UpdateLayout();
            Check(config.Favorites.Contains(Model),"model dropdown star button");
            Click(Descendants<Button>(frame).First(b=>b.Content.ToString()=="★ 常用"));
            input.Text="";
            Check(list.Items.Count==1,"model dropdown favorites tab");
            list.SelectedIndex=0;
            Check(config.Selected==Model,"model dropdown select");
        }
        static void SettingsTest(Studio ui,Store db,string site)
        {
            var w=ui.MakeSettings(true,false);
            Capture(w,"wizard");
            var root=(FrameworkElement)w.Content;
            var boxes=Descendants<TextBox>(root).ToList();
            boxes[0].Text=db.Settings.Folder;
            boxes[1].Text=site+"/";
            var password=Descendants<PasswordBox>(root).Single();
            password.Password=token;
            var save=Descendants<Button>(root).First(b=>b.Content.ToString()=="保存并进入");
            foreach(string label in new[]{"测试连接","拉取模型"})
            {
                var btn=Descendants<Button>(root).First(b=>b.Content.ToString()==label);
                Click(btn);
                for(int n=0;n<200 && !save.IsEnabled;n++) Pump(Task.Delay(20).ContinueWith(t=>true));
                string expected=label=="测试连接"?"连接成功":"已拉取 4";
                Check(save.IsEnabled && Descendants<TextBlock>(root).Any(t=>t.Text.StartsWith(expected)),"wizard "+label);
            }
            Click(save);
            Check(db.Settings.Models.Count==4 && db.Settings.BaseUrl==site && db.Key()==token,"save settings button and URL normalization");
            var fresh=ui.MakeSettings(false,false);
            Capture(fresh,"masked");
            var active=(FrameworkElement)fresh.Content;
            Descendants<TextBox>(active).ToList()[1].Text="https://other.invalid/v1";
            Check(Descendants<PasswordBox>(active).Single().Password.Length==0,"clear stored password after site change");
        }
        static T Pump<T>(Task<T> task)
        {
            if(!task.IsCompleted)
            {
                var frame=new DispatcherFrame();
                var dispatcher=Dispatcher.CurrentDispatcher;
                task.ContinueWith(_=>dispatcher.BeginInvoke(new Action(()=>frame.Continue=false)));
                Dispatcher.PushFrame(frame);
            }
            return task.GetAwaiter().GetResult();
        }
        static async Task<bool> Draw(Studio ui)
        {
            await ui.Draw();
            return true;
        }
        static void ReferenceTest(Fixture server, Store original, byte[] png)
        {
            var store=new Store(Path.Combine(home,"ref-profile"));
            var conf=store.Settings;
            conf.Selected=Model;
            conf.Models=original.Settings.Models;
            conf.EncryptedKey=original.Settings.EncryptedKey;
            conf.BaseUrl=original.Settings.BaseUrl;
            conf.Folder=original.Settings.Folder;
            var ui=new Studio(store,false);
            string path=Path.Combine(home,"角色参考照片.png");
            File.WriteAllBytes(path,png);
            int before=server.Posts;
            Check(Pump(ui.ReadReference(path)),"load photo from local path");
            ((TextBox)ui.Main.FindName("Prompt")).Text="参考图中角色的发型和五官，穿白色外套，雨后的车站。";
            var preview=ui.MakePreview();
            Capture(ui.Main,"with-reference",1174,780);
            Capture(preview,"preview");
            Check(Descendants<Image>((FrameworkElement)preview.Content).Any(im=>im.Source!=null) &&
                ((TextBlock)ui.Main.FindName("GoLabel")).Text.Contains("含参考图") && server.Posts==before,"local photo preview, no chat POST until draw");
            string oldText=server.Expected;
            server.Expected=ui.Message();
            server.ExpectedReference=ReferencePhoto.Open(path).DataUrl;
            Pump(Draw(ui));
            Check(server.Error=="" && server.Posts==before+1 && store.Gallery.Count==2 && store.Gallery.All(r=>r.UsedReference && r.Prompt==ui.Message()),"OpenAI text + image_url message and both result images");
            var saved=File.ReadAllText(Directory.GetFiles(Path.Combine(home,"ref-profile","history"))[0]);
            Check(!saved.Contains("base64") && !saved.Contains("角色参考照片.png"),"no input photo or file name in gallery metadata");
            server.Code=400;
            ((ComboBox)ui.Main.FindName("Amount")).SelectedIndex=3;
            Pump(Draw(ui));
            Check(server.Posts==before+2 && ((TextBlock)ui.Main.FindName("Status")).Text.Contains("图文"),"unsupported reference feedback, no paid fallback");
            server.Code=200;
            ((ComboBox)ui.Main.FindName("Amount")).SelectedIndex=0;
            Click((Button)ui.Main.FindName("ClearPhoto"));
            server.ExpectedReference=null;
            Pump(Draw(ui));
            Check(server.Error=="" && !store.Gallery[0].UsedReference && server.Posts==before+3 && ((Image)ui.Main.FindName("RefImage")).Source==null,"remove reference and return to plain text");
            server.Expected=oldText;
            var source=Pictures.Read(png,256).Bitmap;
            var big=new TransformedBitmap(source,new ScaleTransform(8,7));
            var jpg=new JpegBitmapEncoder();
            var meta=new BitmapMetadata("jpg");
            meta.SetQuery("/app1/ifd/{ushort=274}",(ushort)6);
            meta.Comment="PRIVATE-METADATA";
            jpg.Frames.Add(BitmapFrame.Create(big,null,meta,null));
            var name=Path.Combine(home,"photo-input.jpg");
            using(var file=File.Create(name)) jpg.Save(file);
            var ready=ReferencePhoto.Open(name);
            var clean=Convert.FromBase64String(ready.DataUrl.Split(',')[1]);
            Check(ready.Bitmap.PixelHeight==1536 && ready.Bitmap.PixelWidth==1344 && ready.DataUrl.StartsWith("data:image/jpeg;base64,"),"JPEG EXIF orientation and resize to 1536");
            Check(!Encoding.ASCII.GetString(clean).Contains("PRIVATE-METADATA") && !Encoding.Unicode.GetString(clean).Contains("PRIVATE-METADATA"),"discard photo metadata");
        }
        static void CardTests(Store db,Studio ui,byte[] original)
        {
            var picture=Path.Combine(home,"card-original.png");
            File.WriteAllBytes(picture,original);
            var card=db.Roles.Single();
            ui.SelectRole(card);
            Check(!card.HasReference && ((Image)ui.Main.FindName("RefImage")).Source==null,"legacy card without reference");
            Check(Pump(ui.ReadReference(picture)),"attach image before pinning");
            var pin=(Button)ui.Main.FindName("PinPhoto");
            Check(pin.Visibility==Visibility.Visible,"pin action visible on temporary image");
            Capture(ui.Main,"card-pin",1174,780);
            Click(pin);
            card=db.Roles.Single();
            File.Delete(picture);
            Check(card.HasReference && card.Pending==null && pin.Visibility==Visibility.Collapsed && db.LoadReference(card).Bitmap!=null,"pin persists pixels independently of original file");
            var fresh=new Store(Path.Combine(home,"profile"));
            var stage=new Studio(fresh,false);
            var library=stage.MakeRoles();
            Capture(library,"card-list");
            var select=Descendants<Button>((FrameworkElement)library.Content).First(b=>b.ToolTip as string==card.Prompt);
            Click(select);
            var preview=(Image)stage.Main.FindName("RefImage");
            Check(preview.Source!=null && stage.Message().StartsWith(card.Prompt),"clicking a role restores both prompt and image");
            Capture(stage.Main,"card-active",1174,780);
            Click((Button)stage.Main.FindName("ClearPhoto"));
            Check(preview.Source==null && fresh.Roles[0].HasReference,"temporary clear preserves saved picture");
            stage.SelectRole(fresh.Roles[0]);
            Check(preview.Source!=null,"reselect restores picture after temporary clear");
            var draft=fresh.Roles[0].Copy();
            var editor=stage.RoleEditor(stage.Main,draft);
            Capture(editor,"card-editor");
            Click(Descendants<Button>((FrameworkElement)editor.Content).First(b=>(string)b.Content=="移除"));
            Check(!draft.HasReference && fresh.Roles[0].HasReference,"editing a draft does not touch the saved picture");
            Click(Descendants<Button>((FrameworkElement)editor.Content).First(b=>(string)b.Content=="用当前参考图"));
            Check(draft.Pending!=null,"editor can use current picture");
            stage.SelectRole(new Character {Name="无图角色",Prompt="red scarf"});
            Check(preview.Source==null,"switching to no-photo role clears previous reference");
            stage.SelectRole(fresh.Roles[0]);
            stage.SelectRole(null);
            Check(preview.Source==null,"removing role clears character photo");
            string with=Path.Combine(home,"export-picture.json"),without=Path.Combine(home,"export-text.json");
            fresh.Export(with,fresh.Roles[0],true);
            fresh.Export(without,fresh.Roles[0],false);
            var pic=Store.Import(with);
            var plain=Store.Import(without);
            Check(pic.HasReference && !plain.HasReference && pic.Name==plain.Name &&
              !File.ReadAllText(with).Contains(card.ReferenceId) && !File.ReadAllText(without).Contains("data:image"),"portable export with and without reference");
            string unrelated=Path.Combine(home,"untrusted.json");
            Json.Write(unrelated,new {Name="外部卡",Prompt="test",ReferenceId=card.ReferenceId});
            Check(!Store.Import(unrelated).HasReference,"import cannot use another local card ID");
            Json.Write(unrelated,new {Name="外部卡",Prompt="test",ReferenceImage="https://invalid.example/file.png"});
            bool refused=false;
            try { Store.Import(unrelated); } catch(InvalidDataException) { refused=true; }
            Check(refused,"reject external image URL on card import");
            string dest=Path.Combine(home,"portability");
            var copyStore=new Store(dest);
            copyStore.SaveRoles(new List<Character>{pic});
            var duplicate=pic.Copy();
            duplicate.Name="副本";
            copyStore.SaveRoles(new List<Character>{pic,duplicate});
            var first=copyStore.LoadReference(pic).DataUrl;
            pic=pic.Copy();
            pic.SetReference(ReferencePhoto.Prepare(Pictures.Read(original,92).Bitmap,true));
            pic.Prompt="";
            pic.Validate();
            copyStore.SaveRoles(new List<Character>{pic,duplicate});
            Check(copyStore.LoadReference(duplicate).DataUrl==first && copyStore.LoadReference(pic).DataUrl!=first,"changing a card never changes its duplicate");
            var extra=new Studio(copyStore,false);
            extra.SelectRole(duplicate);
            extra.SelectRole(pic);
            Check(((BitmapSource)((Image)extra.Main.FindName("RefImage")).Source).PixelWidth==92,"switch to a second image card replaces the first photo");
            copyStore.SaveRoles(new List<Character>{duplicate});
            Check(copyStore.LoadReference(duplicate).DataUrl==first && Directory.GetFiles(Path.Combine(dest,"references")).Length==1,"remove unused copies only");
            var cleaned=duplicate.Copy();
            cleaned.SetReference(null);
            copyStore.SaveRoles(new List<Character>{cleaned});
            Check(!new Store(dest).Roles.Single().HasReference && Directory.GetFiles(Path.Combine(dest,"references")).Length==0,"permanent removal survives reload and frees last copy");
            ui.SelectRole(null);
        }
        const string MixText="1.15::artist:sample_a::,  0.8::artist:sample_b::\n0.7::artist:sample_c::";
        static void ArtistChecks(Fixture server, byte[] png)
        {
            string profile=Path.Combine(home,"profile");
            var store=new Store(profile);
            var ui=new Studio(store,false);
            var lib=store.Artists;
            var prompt=(TextBox)ui.Main.FindName("Prompt");
            prompt.Text="海边的车站，晴天，白色风衣";
            string scene=ui.Message();
            Capture(ui.MakeArtists(),"styles-empty");
            var sea=new ArtistMix {Name="海风与晴空", Tags=MixText, Note="适合夏天、逆光场景"};
            string source=Path.Combine(home,"sample-local.png");
            File.WriteAllBytes(source,png);
            sea.SetExample(ReferencePhoto.Open(source));
            ui.SaveMix(sea,null,false);
            File.Delete(source);
            Check(lib.Picture(sea).Bitmap!=null && ui.Message()==scene,"save independently of the original file, no implicit selection");
            var second=new ArtistMix {Name="柔光水彩", Tags="0.95::artist:watercolour::"};
            lib.Save(second);
            var third=sea.Draft();
            third.Name="复古暖调"; third.Tags="0.9::artist:vintage::";third.Note="金色余晖";
            lib.Save(third);
            var editor=ui.MixEditor(ui.Main,sea.Draft(),sea);
            Capture(editor,"style-editor");
            Click(Descendants<Button>((FrameworkElement)editor.Content).First(x=>x.Content as string=="移除例图"));
            Check(lib.Picture(sea)!=null,"draft image removal leaves original card intact");
            var library=ui.MakeArtists();
            Capture(library,"styles-initial");
            var panel=(FrameworkElement)library.Content;
            var search=Descendants<TextBox>(panel).First(b=>b.Name=="FindMix");
            search.Text="SAMPLE_C";
            panel.UpdateLayout();
            Check(Descendants<Button>(panel).Count(b=>b.Name=="ChooseMix")==1,"find cards by an artist within an unmodified string");
            Click(Descendants<Button>(panel).First(b=>b.Content as string=="☆"));
            search.Text="";
            panel.UpdateLayout();
            Click(Descendants<Button>(panel).First(b=>b.Content as string=="★ 星标"));
            panel.UpdateLayout();
            Check(lib.Find("逆光",true).Count==1 && Descendants<Button>(panel).Count(b=>b.Name=="ChooseMix")==1,"star a card and filter by favorites and notes");
            int start=server.Posts;
            Click(Descendants<Button>(panel).First(b=>b.Name=="ChooseMix"));
            sea=lib.Find("海风",false).Single();
            Check(ui.Message()==MixText+"\n"+scene && prompt.Text==scene && server.Posts==start,"one click prefixes the unmodified string without starting a request");
            ui.ApplyMix(sea);
            Check(ui.Message()==MixText+"\n"+scene,"same selection does not stack");
            ui.ApplyMix(second);
            Check(ui.Message()==second.Tags+"\n"+scene,"switch style replaces the prefix");
            Click((Button)ui.Main.FindName("DropStyle"));
            Check(ui.Message()==scene && lib.Find("",false).Count==3,"remove selection without changing original prompt or collection");
            ui.ApplyMix(sea);
            Capture(ui.MakeArtists(),"styles");
            Capture(ui.Main,"style-selected",1174,780);
            var export=Path.Combine(home,"mix-sample.json");
            var plain=Path.Combine(home,"mix-only.json");
            lib.Export(export,sea,true); lib.Export(plain,sea,false);
            var portable=ArtistLibrary.Import(export);
            Check(portable.NewExample!=null && portable.Tags==MixText && !File.ReadAllText(export).Contains(sea.ExampleId) &&
              ArtistLibrary.Import(plain).NewExample==null,"export and import with or without embedded example");
            Json.Write(plain,new {Name="test",Tags=MixText,Example="https://external.invalid/1.png"});
            bool rejected=false;
            try {ArtistLibrary.Import(plain);} catch(InvalidDataException){rejected=true;}
            Check(rejected,"external URL rejected, no remote picture import");
            var edit=third.Draft();
            edit.SetExample(null);
            ui.SaveMix(edit,third,false);
            ui.DeleteMix(edit);
            Check(lib.Picture(sea).Bitmap!=null,"independent example on duplicated card edit and delete");
            server.Expected=MixText+"\n"+scene;
            server.ExpectedReference=null;
            Pump(Draw(ui));
            Check(server.Error=="" && server.Posts==start+1 && !store.Gallery[0].UsedReference && store.Gallery[0].Prompt==server.Expected,"only style text sent, never the example image or notes");
            var history=new Store(profile).Gallery[0];
            var from=ui.FromGallery(history,"");
            Check(from.Tags==MixText && from.Name==sea.Name && from.NewExample!=null && ui.FromGallery(history,"manual selection").Tags=="manual selection","gallery can reuse exact saved style or user selection with the result as example");
            ui.SelectRole(store.Roles[0]);
            ((TextBox)ui.Main.FindName("Negative")).Text="blur";
            server.Expected=MixText+"\n"+Texts.Compose(prompt.Text,store.Roles[0],"blur","","");
            server.ExpectedReference=store.LoadReference(store.Roles[0]).DataUrl;
            var saved=sea.Draft();
            saved.SetExample(ReferencePhoto.Prepare(Pictures.Read(png,96).Bitmap,true));
            ui.SaveMix(saved,sea,false);
            Check(lib.Picture(saved).DataUrl!=server.ExpectedReference && ui.Message()==server.Expected,"separate example and character reference, negatives at end");
            Pump(Draw(ui));
            Check(server.Error=="" && server.Posts==start+2 && store.Gallery[0].UsedReference,"mock endpoint gets the character photo and correctly ordered text only");
            for(int i=0;i<4;i++) store.Remove(store.Gallery[0],true);
            var unused=second.Draft();
            ui.SaveMix(unused,second,true);
            ui.DeleteMix(unused);
            Check(!ui.Message().Contains(second.Tags) && ui.Message().Contains(store.Roles[0].Prompt),"deleting selected style clears only the active style");
            server.ExpectedReference=null;
            var batch=new Store(Path.Combine(home,"larger-library"));
            var browser=new Studio(batch,false);
            for(int i=0;i<13;i++) batch.Artists.Save(new ArtistMix {Name="测试 "+i,Tags="sample_"+i});
            var many=browser.MakeArtists();
            Capture(many,"styles-small",650,520);
            var manyPanel=(FrameworkElement)many.Content;
            Check(Descendants<Button>(manyPanel).Count(b=>b.Name=="ChooseMix")==12,"12 cards on the first page in a small window");
            Click(Descendants<Button>(manyPanel).First(b=>b.Content as string=="下一页"));
            manyPanel.UpdateLayout();
            Check(Descendants<Button>(manyPanel).Count(b=>b.Name=="ChooseMix")==1,"last page shows remaining card");
            Click(Descendants<Button>(manyPanel).First(b=>b.Name=="ChooseMix"));
            Check(browser.Message()=="sample_0","a saved string can also be used on its own");
        }
        static void SceneChecks(Fixture server)
        {
            string profile=Path.Combine(home,"profile");
            var store=new Store(profile);
            var ui=new Studio(store,false);
            var lib=store.Scenes;
            var style=store.Artists.Find("海风",false).Single();
            var scene=new ArtistMix {Name="窗边看雨",Tags="1.1::rain::, by the window,\nlooking away",Note="仅供本地",Starred=true};
            scene.SetExample(store.Artists.Picture(style));
            ui.SaveMix(scene,null,false,true);
            Check(lib.Picture(scene).Bitmap!=null && scene.ExampleId!=style.ExampleId && store.Artists.Find("窗边",false).Count==0,"independent scene example and library");
            var pack=Path.Combine(home,"scenes.json");
            lib.Export(pack,scene,true);
            var background=Task.Run(()=>ArtistLibrary.ReadCards(pack,true)).GetAwaiter().GetResult();
            Check(background.Single().NewExample.Bitmap.PixelWidth>0 && lib.AddCards(background)==0,"scene export with image, background import and duplicate skipped");
            bool rejected=false;
            try {ArtistLibrary.ReadCards(pack,false);} catch(InvalidDataException){rejected=true;}
            Check(rejected,"a scene pack cannot enter the artist library");
            Json.Write(pack,new {Kind="scene",Cards=new[]{new {Name="走廊",Tags="hallway"},new {Name="舞会",Tags="ballroom"}}});
            Check(lib.AddCards(ArtistLibrary.ReadCards(pack,true))==2 && lib.AddCards(ArtistLibrary.ReadCards(pack,true))==0 && lib.Find("",false).Count==3,"batch import and re-import");
            var library=ui.MakeArtists(true);
            Capture(library,"scenes");
            var prompt=(TextBox)ui.Main.FindName("Prompt");
            int start=server.Posts;
            Click(Descendants<Button>((FrameworkElement)library.Content).First(b=>b.Name=="ChooseMix"));
            Check(ui.Message()==scene.Tags && prompt.Text=="" && server.Posts==start,"click on scene needs no typing or network");
            server.Expected=scene.Tags;
            server.ExpectedReference=null;
            Pump(Draw(ui));
            Check(server.Error=="" && server.Posts==start+1 && !store.Gallery[0].UsedReference,"scene alone draws, example and notes stay local");
            var history=new Store(profile).Gallery[0];
            var from=ui.FromGallery(history,"",true);
            Check(from.Tags==scene.Tags && from.Name==scene.Name && from.NewExample!=null && ui.FromGallery(history,"picked",true).Tags=="picked","image history preserves the raw scene and optional selection");
            ui.ApplyMix(style);
            ui.SelectRole(store.Roles[0]);
            prompt.Text="soft light";
            server.Expected=style.Tags+"\n"+scene.Tags+"\n"+Texts.Compose(prompt.Text,store.Roles[0],"","","");
            server.ExpectedReference=store.LoadReference(store.Roles[0]).DataUrl;
            Check(ui.Message()==server.Expected,"artist, scene, manual details, character, negatives order");
            Capture(ui.Main,"all-selected",1174,786);
            Capture(ui.Main,"all-small",824,522);
            Pump(Draw(ui));
            Check(server.Error=="" && server.Posts==start+2 && store.Gallery[0].UsedReference && store.Gallery[0].SceneTags==scene.Tags && store.Gallery[0].MixTags==style.Tags,"only the character reference sent with both text presets");
            ui.ApplyMix(lib.Find("走廊",false).Single(),true);
            Check(ui.Message().Contains("hallway") && !ui.Message().Contains(scene.Tags) && prompt.Text=="soft light","replacing a scene preserves typed details");
            Click((Button)ui.Main.FindName("DropScene"));
            Check(ui.Message()==style.Tags+"\n"+Texts.Compose(prompt.Text,store.Roles[0],"","","") && lib.Find("",false).Count==3,"remove scene keeps the character, style and all favorites");
            ui.ApplyMix(lib.Find("舞会",false).Single(),true);
            ui.DeleteMix(lib.Find("舞会",false).Single(),true);
            Check(!ui.Message().Contains("ballroom") && lib.Find("",false).Count==2 && store.Artists.Picture(style).Bitmap!=null,"delete selected scene leaves artist intact");
            for(int i=0;i<4;i++) store.Remove(store.Gallery[0],true);
            server.ExpectedReference=null;
        }
        static void InstallerChecks(string file)
        {
            string first=Path.Combine(home,"旧版本");
            string custom=Path.Combine(home,"示例应用","绘图 工作台");
            string desk=Path.Combine(home,"自测桌面");
            string menu=Path.Combine(home,"自测菜单");
            var original=new Package(file,first,desk,menu);
            var install=Setup.Page(original,false,false);
            var root=(FrameworkElement)install.Content;
            Capture(install,"setup-initial");
            var box=Descendants<TextBox>(root).Single(b=>b.Name=="InstallFolder");
            var action=Descendants<Button>(root).Single(b=>b.Name=="InstallAction");
            var reset=Descendants<Button>(root).Single(b=>b.Name=="DefaultFolder");
            Check(Descendants<Button>(root).Any(b=>b.Name=="BrowseFolder") && !box.IsReadOnly,"installer offers editable folder and browse");
            foreach(var bad in new[]{"","folder","..\\relative","C:partial","C:\\abc*","C:\\a:b","\\\\server\\share","C:\\a\\..\\b"})
            {
                box.Text=bad;
                Check(!action.IsEnabled,"reject invalid installation location "+bad);
            }
            box.Text=@"D:\";
            Check(action.IsEnabled && Package.Normalize(box.Text)==@"D:\NAIStudio","drive root uses a dedicated folder");
            Click(reset);
            Check(box.Text==Package.DefaultFolder && action.IsEnabled,"restore default program directory");
            box.Text=@"D:\示例软件\NAIStudio";
            Capture(install,"custom-path");
            Capture(install,"custom-small",474,355);
            box.Text="\""+first+"\\\"";
            Check(Package.Normalize(box.Text)==first && action.IsEnabled,"normalize pasted quoted Explorer path");
            Click(action);
            Check(File.Exists(original.Exe) && File.Exists(original.Uninstaller) && (string)action.Content=="打开工作台","installer action uses the edited folder");
            var other=Path.Combine(first,"保留我的图片.txt");
            File.WriteAllText(other,"user content");
            var existing=new Package(file,first,desk,menu,first);
            var change=Setup.Page(existing,false,false);
            Capture(change,"upgrade-path");
            var changeRoot=(FrameworkElement)change.Content;
            var edit=Descendants<TextBox>(changeRoot).Single(b=>b.Name=="InstallFolder");
            Check(edit.Text==first,"upgrade preselects previous installation");
            var problem=existing.At(Path.Combine(home,"conflict"));
            Directory.CreateDirectory(problem.Folder);
            File.WriteAllText(problem.Uninstaller,"someone else's uninstaller");
            bool rejected=false;
            try { problem.Install(true,false); } catch(IOException){rejected=true;}
            Check(rejected && !File.Exists(problem.Exe) && File.ReadAllText(problem.Uninstaller)=="someone else's uninstaller" && File.Exists(original.Exe),"decline unrelated uninstaller, preserve old copy");
            edit.Text=custom;
            Click(Descendants<Button>(changeRoot).Single(b=>b.Name=="InstallAction"));
            var next=existing.At(custom);
            Check(File.Exists(next.Exe) && File.Exists(next.Uninstaller) && !File.Exists(original.Exe) && !File.Exists(original.Uninstaller),"move program files to a new nested Unicode folder");
            Check(File.ReadAllText(other)=="user content","keep unrelated files in previous location");
            dynamic shell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
            Check(shell.CreateShortcut(next.Menu).TargetPath==next.Exe && shell.CreateShortcut(next.Desktop).TargetPath==next.Exe &&
                  shell.CreateShortcut(next.Desktop).WorkingDirectory==custom && shell.CreateShortcut(next.RemoveLink).TargetPath==next.Uninstaller,"move desktop, menu, working directory and uninstall shortcuts");
            Check(Setup.DifferentDrives(@"D:\应用\Uninstall.exe",@"C:\Temp\") && !Setup.DifferentDrives(@"c:\应用\Uninstall.exe",@"C:\Temp\"),"staging decision for cross-drive uninstallation");
            var updated=new Package(file,custom,desk,menu,custom);
            updated.Install(false,false);
            Check(!File.Exists(updated.Desktop) && File.Exists(updated.Menu),"uncheck desktop link during in-place update");
            updated.Install(true,false);
            var blocked=Path.Combine(home,"blocked-menu");
            File.WriteAllText(blocked,"not a directory");
            var attempt=new Package(file,Path.Combine(home,"rollback"),desk,blocked,custom);
            bool failed=false;
            try { attempt.Install(true,false); } catch(IOException){failed=true;}
            Check(failed && !File.Exists(attempt.Exe) && !File.Exists(attempt.Uninstaller) && File.Exists(updated.Exe) && File.ReadAllText(blocked)=="not a directory","rollback incomplete installation if shortcut folder cannot be created");
            var third=updated.At(Path.Combine(home,"移动后"));
            third.Install(false,false);
            Check(!File.Exists(third.Desktop) && File.Exists(third.Menu) && !File.Exists(next.Exe),"move without leaving stale desktop link");
            var keep=Path.Combine(third.Folder,"keep.txt");
            File.WriteAllText(keep,"hello");
            var remove=Setup.Page(third,true,false);
            Capture(remove,"custom-uninstall");
            Check(Descendants<StackPanel>((FrameworkElement)remove.Content).Single(b=>b.Name=="FolderOptions").Visibility==Visibility.Collapsed,"uninstall shows the registered directory read-only");
            Click(Descendants<Button>((FrameworkElement)remove.Content).Single(b=>b.Name=="InstallAction"));
            Check(!File.Exists(third.Menu) && !File.Exists(third.RemoveLink) && !File.Exists(third.Uninstaller) && !File.Exists(third.Exe) && File.Exists(keep),"uninstall removes app only from chosen folder");
        }
        static byte[] Archive(byte[] picture,int count)
        {
            using(var buffer=new MemoryStream())
            {
                using(var zip=new ZipArchive(buffer,ZipArchiveMode.Create,true))
                {
                    zip.CreateEntry("note.txt");
                    for(int i=0;i<count;i++)
                    {
                        var file=zip.CreateEntry((i==0?"nested/":"../")+"sample"+i+".png");
                        using(var output=file.Open()) output.Write(picture,0,picture.Length);
                    }
                }
                return buffer.ToArray();
            }
        }
        static void NativeChecks(byte[] png)
        {
            var path=Path.Combine(home,"native");
            var store=new Store(path);
            var conf=store.Settings;
            conf.Folder=Path.Combine(path,"图片");
            const string chatKey="another-fixture-chat";
            conf.BaseUrl="https://chat.invalid/v1";
            conf.EncryptedKey=Store.LockKey(chatKey,conf.BaseUrl);
            conf.Selected=Model; conf.Models.Add(Model); conf.Favorites.Add(Model);
            var ui=new Studio(store,false);
            var pic=ReferencePhoto.Restore(png,true);
            ui.Attach(pic);
            var w=ui.MakeSettings(false,false);
            var panel=(FrameworkElement)w.Content;
            Capture(w,"chat-settings");
            var mode=Descendants<ComboBox>(panel).Single(x=>x.Name=="ApiMode");
            var password=Descendants<PasswordBox>(panel).Single();
            var address=Descendants<TextBox>(panel).Single(x=>x.Name=="ApiRoot");
            var proxy=Descendants<CheckBox>(panel).Single(x=>x.Name=="SystemProxy");
            Check(mode.SelectedIndex==0 && !conf.Native && password.Password==chatKey,"chat remains default after upgrade");
            mode.SelectedIndex=1; panel.UpdateLayout();
            Check(password.Password=="" && address.Text=="" && proxy.IsChecked==false,"native profile does not reuse chat settings");
            address.Text="https://provider.invalid";
            Check(address.Text=="https://provider.invalid" && NativeSpec.Root(address.Text+NativeSpec.Route+"/")==address.Text,"custom provider URL and no duplicate path");
            password.Password=token;
            var directory=Descendants<TextBox>(panel).Single(x=>x.Name=="OutputDirectory");
            string savedFolder=directory.Text;
            directory.Text=@"D:\示例画室\作品";
            Capture(w,"native-settings");
            directory.Text=savedFolder;
            Click(Descendants<Button>(panel).Single(x=>(string)x.Content=="填入官方站"));
            Check(password.Password=="" && address.Text==NativeSpec.OfficialSite,"changing native site clears even newly entered key");
            using(var server=new Fixture(png))
            {
                address.Text=server.Url+NativeSpec.Route;
                password.Password="Bearer "+token;
                Check(Descendants<TextBlock>(panel).Single(x=>x.Name=="LocalKeyState").Text.Contains("Bearer"),"detect pasted Bearer locally");
                var save=Descendants<Button>(panel).Single(x=>(string)x.Content=="保存设置");
                Click(Descendants<Button>(panel).Single(x=>(string)x.Content=="测试网络"));
                for(int n=0;n<200 && !save.IsEnabled;n++) Pump(Task.Delay(20).ContinueWith(t=>true));
                var status=Descendants<TextBlock>(panel).Single(x=>x.Name=="ConnectionStatus");
                Check(status.Text.Contains("网络可达") && status.Text.Contains("匿名检查") && status.Text.Contains("登录页") &&
                      !status.Text.Contains("要求登录") && !status.Text.Contains(token),"identify anonymous login redirect without requiring a session");
                password.Password=token;
                Check(Descendants<TextBlock>(panel).Single(x=>x.Name=="LocalKeyState").Text.Contains("不会发送或验证"),"filled key is not authenticated by the network test");
                directory.Text=@"D:\NAI工作台";
                Check(!Descendants<TextBlock>(panel).Any(x=>x.Text.StartsWith("地址已变化")),"no obsolete key warning after refilling");
                Capture(w,"network-302");
                directory.Text=savedFolder;
                proxy.IsChecked=true;
                Check(!status.Text.Contains("302"),"changing network settings clears stale result");
                proxy.IsChecked=false;
                password.Password="Authorization: Bearer "+token;
                Check(Api.CleanKey(password.Password)==token,"avoid duplicate authorization prefix");
                bool blocked=false;
                try { NativeSpec.Root("https://provider.invalid/login"); } catch(ServiceException){ blocked=true; }
                Check(blocked,"reject the website login URL as native base");
                Check(Api.ProbeResult(405,false,true).Contains("不支持 HEAD") && Api.ProbeResult(401,false,false).Contains("匿名访问") && Api.ProbeResult(503,false,false).Contains("暂时出错"),"other HEAD statuses are distinct from POST failures");
                Check(server.Heads==1 && server.Posts==0 && server.Error=="" && server.Unexpected==0 && save.IsEnabled,"native network probe is anonymous HEAD, no generation or redirect");
                Click(save);
                Check(conf.Native && conf.Active.BaseUrl==server.Url && conf.Active.Models.Count==4 && store.Key()==token &&
                    conf.Active.Selected=="nai-diffusion-5-full" && !conf.Active.UseProxy,"native preset selection and route without /models");
                Check(((Image)ui.Main.FindName("RefImage")).Source==null,"host and protocol change clears pending image");
                var reloaded=new Store(path);
                string disk=File.ReadAllText(Path.Combine(path,"settings.json"));
                Check(reloaded.Settings.Native && reloaded.Key()==token && Store.Unlock(reloaded.Settings)==chatKey && !disk.Contains(token) && !disk.Contains(chatKey),"two separately protected keys survive reload");
                ((TextBox)ui.Main.FindName("Prompt")).Text="sunset";
                ((TextBox)ui.Main.FindName("Negative")).Text="text";
                ((TextBox)ui.Main.FindName("Seed")).Text="4294967295";
                ((ComboBox)ui.Main.FindName("Size")).SelectedIndex=2;
                var style=new ArtistMix{Name="水彩",Tags="1.12::watercolor::",Note="never upload this"};
                var scene=new ArtistMix{Name="河畔",Tags="riverbank"};
                style.SetExample(pic); scene.SetExample(pic);
                ui.ApplyMix(style); ui.ApplyMix(scene,true);
                var hero=new Character{Name="画中人",Prompt="silver hair",Negative="hat"};
                ui.SelectRole(hero);
                server.NativeReply=Archive(png,2);
                server.Code=201;
                Pump(Draw(ui));
                if(server.NativeBody==null) throw new Exception("Native draw: "+((TextBlock)ui.Main.FindName("Status")).Text+" / "+server.Error);
                var main=server.NativeBody;
                var param=(Dictionary<string,object>)main["parameters"];
                string expected="1.12::watercolor::, riverbank, sunset, silver hair";
                Check(server.Posts==1 && server.Error=="" && store.Gallery.Count==2 && store.Gallery.All(x=>x.Prompt==expected && File.Exists(x.FilePath) && x.NativeDetails.Contains("4294967295")),"one native request, ZIP entries persisted under generated filenames");
                Check(!File.Exists(Path.Combine(path,"sample1.png")) && !Directory.Exists(Path.Combine(conf.Folder,"nested")),"ZIP paths never control local destinations");
                Check((string)main["action"]=="generate" && (string)main["input"]==expected && !main.ContainsKey("messages") && !param.ContainsKey("director_reference_images") && !param.ContainsKey("image"),"native positive text only, no examples or chat envelope");
                Check((int)param["params_version"]==4 && Convert.ToUInt32(param["seed"])==UInt32.MaxValue && (int)param["width"]==1024 && (int)param["height"]==1024 &&
                    (string)param["negative_prompt"]=="hat, text" && Json.Encode(param["v4_negative_prompt"]).Contains("hat, text") && Json.Encode(param["v4_prompt"]).Contains(expected),"V5 structured prompts, full seed and real dimensions");
                hero.SetReference(pic);
                ui.SelectRole(hero);
                Check(ui.NativeRequest().Reference!=null && ui.NativeRequest().Mode==0,"character card supplies default precise reference");
                Capture(ui.Main,"native-main",1174,814);
                Capture(ui.MakePreview(),"native-preview");
                var local=ui.NativeRequest();
                Check(local.Width==1024 && local.Height==1024 && local.Steps==23 && local.Scale==5 && local.Strength==1,"native defaults and preview settings");
                server.NativeReply=Archive(png,1);
                Pump(Draw(ui));
                param=(Dictionary<string,object>)server.NativeBody["parameters"];
                if(!param.ContainsKey("director_reference_images")) throw new Exception("Attachment: "+((TextBlock)ui.Main.FindName("Status")).Text+" / "+server.Error);
                var images=(System.Collections.IList)param["director_reference_images"];
                byte[] raw=Convert.FromBase64String((string)images[0]);
                var sample=Pictures.Read(raw,40);
                Check(images.Count==1 && sample.OriginalWidth==1472 && sample.OriginalHeight==1472 && store.Gallery[0].UsedReference &&
                    store.Gallery[0].NativeDetails.Contains("精准参考") && server.Posts==2 && !param.ContainsKey("image"),"one padded PNG in reference array, local history only keeps mode and parameters");
                Check(Json.Encode(param["director_reference_descriptions"]).Contains("character") && Convert.ToDouble(((System.Collections.IList)param["director_reference_secondary_strength_values"])[0])==0,"V5 character reference structure");
                var selector=(ComboBox)ui.Main.FindName("NativeMode");
                conf.Active.Selected="nai-diffusion-4-5-full";
                selector.SelectedIndex=1;
                Pump(Draw(ui));
                param=(Dictionary<string,object>)server.NativeBody["parameters"];
                var desc=(Dictionary<string,object>)((System.Collections.IList)param["director_reference_descriptions"])[0];
                Check((int)param["params_version"]==3 && (string)((Dictionary<string,object>)desc["caption"])["base_caption"]=="character&style" &&
                      Convert.ToDouble(((System.Collections.IList)param["director_reference_secondary_strength_values"])[0])==0.3,"V4.5 character plus style parameters");
                selector.SelectedIndex=2;
                Check(ui.NativeRequest().Payload().Contains("\"base_caption\":\"style\""),"style-only reference");
                selector.SelectedIndex=3;
                ((ComboBox)ui.Main.FindName("Size")).SelectedIndex=1;
                Pump(Draw(ui));
                param=(Dictionary<string,object>)server.NativeBody["parameters"];
                sample=Pictures.Read(Convert.FromBase64String((string)param["image"]),40);
                Check((string)server.NativeBody["action"]=="img2img" && !param.ContainsKey("director_reference_images") &&
                    sample.OriginalWidth==832 && sample.OriginalHeight==1216 && Convert.ToDouble(param["strength"])==0.65,"redraw uses image field and selected canvas, no precise arrays");
                int before=server.Posts;
                server.Code=422;
                Pump(Draw(ui));
                Check(server.Posts==before+1 && ((TextBlock)ui.Main.FindName("Status")).Text.Contains("422"),"no silent retry or switch when native reference rejected");
                server.Code=200;
                server.NativeReply=Encoding.UTF8.GetBytes("<html>login</html>");
                Pump(Draw(ui));
                Check(server.Posts==before+2 && ((TextBlock)ui.Main.FindName("Status")).Text.Contains("ZIP"),"login HTML is not treated as an image");
                ui.Attach(null);
                server.NativeReply=Archive(png,1);
                var statusLine=(TextBlock)ui.Main.FindName("Status");
                var copy=(Button)ui.Main.FindName("CopyApiHelp");
                int preRedirect=server.Posts;
                int prior=store.Gallery.Count;
                server.Code=302;
                server.NativeLocation="/login?next="+token;
                Pump(Draw(ui));
                Check(server.Posts==preRedirect+1 && server.Unexpected==0 && server.Error=="" && store.Gallery.Count==prior &&
                    statusLine.Text.Contains("POST") && statusLine.Text.Contains("HTTP 302") && statusLine.Text.Contains("登录页") &&
                    !statusLine.Text.Contains(token) && copy.Visibility==Visibility.Visible,"POST login redirect is actionable, never followed and no fallback");
                Capture(ui.Main,"generate-302",1174,798);
                var problem=(NativeRequestException)Api.NativeRedirect(302,new Uri(server.Url),new Uri(server.NativeLocation,UriKind.Relative));
                Check(problem.Report.Contains("POST /ai/generate-image") && problem.Report.Contains("302") && !problem.Report.Contains(token) &&
                    !problem.Report.Contains(server.Url) && !problem.Report.Contains("next=") && !problem.Report.Contains("sunset"),"support text excludes secrets, prompt, site and redirect target");
                server.Code=307;
                server.NativeLocation="/new-route?next="+token;
                Pump(Draw(ui));
                Check(server.Posts==preRedirect+2 && server.Unexpected==0 && statusLine.Text.Contains("307") &&
                    !statusLine.Text.Contains("登录页") && !statusLine.Text.Contains(token),"route changes are distinct from login redirects");
                foreach(int code in new[]{401,403})
                {
                    server.Code=code;
                    Pump(Draw(ui));
                    Check(statusLine.Text.Contains("POST") && statusLine.Text.Contains(code.ToString()) && copy.Visibility==Visibility.Visible,"authenticated native HTTP "+code+" guidance");
                }
                server.Code=200;
                server.NativeMime="text/html";
                server.NativeReply=Encoding.UTF8.GetBytes("<html>"+token+"</html>");
                Pump(Draw(ui));
                Check(statusLine.Text.Contains("网页") && !statusLine.Text.Contains(token) && copy.Visibility==Visibility.Visible,"HTML login page is not printed or saved");
                server.NativeMime="application/zip";
                server.NativeReply=Archive(png,1);
                server.Code=201;
                Pump(Draw(ui));
                Check(server.Posts==preRedirect+6 && server.Unexpected==0 && store.Gallery.Count==prior+1 && copy.Visibility==Visibility.Collapsed && statusLine.Text.Contains("画好了"),"new successful generation clears prior support action");
                foreach(var bad in new[]{Archive(png,0),Archive(png,17),new byte[]{80,75,3,4,1}})
                {
                    bool rejected=false;
                    try { Api.NativeImages(bad,CancellationToken.None); } catch(ServiceException) { rejected=true; }
                    Check(rejected,"refuse empty, excessive or broken archives");
                }
                Check(Api.NativeImages(png,CancellationToken.None).Single().SequenceEqual(png),"direct native PNG fallback without another request");
                var returnDialog=ui.MakeSettings(false,false);
                Capture(returnDialog,"native-saved");
                var view=(FrameworkElement)returnDialog.Content;
                var optIn=Descendants<CheckBox>(view).Single(x=>x.Name=="SystemProxy");
                optIn.IsChecked=true;
                Click(Descendants<Button>(view).Single(x=>(string)x.Content=="保存设置"));
                Check(new Store(path).Settings.NativeSite.UseProxy && !conf.UseProxy,"system proxy opt-in isolated to native profile");
                var returnToChat=ui.MakeSettings(false,false);
                Capture(returnToChat,"native-proxy");
                view=(FrameworkElement)returnToChat.Content;
                Descendants<ComboBox>(view).Single(x=>x.Name=="ApiMode").SelectedIndex=0;
                Click(Descendants<Button>(view).Single(x=>(string)x.Content=="保存设置"));
                Check(!conf.Native && store.Key()==chatKey && conf.Active.Selected==Model && conf.Active.Favorites.Contains(Model) &&
                    Store.Unlock(conf.NativeSite)==token && ((Image)ui.Main.FindName("RefImage")).Source==null,"switch back restores chat favorites, model and key without retaining reference");
            }
        }
        static void CopyChecks()
        {
            // Never touch the interactive Windows clipboard in the test suite.
            var store=new Store(Path.Combine(home,"copy"));
            var ui=new Studio(store,false);
            const string tags="1.2::artist sample::,  雪景，星空 ✨\r\n  second line, 0.7::水彩::  ";
            string wrote="",feedback="";
            int calls=0;
            Window fallback=null;
            ui.ShowCopyWindow=w=>fallback=w;
            ui.WriteText=(w,text)=>{
                if(++calls==1) throw new System.Runtime.InteropServices.ExternalException();
                if(calls<4) return false;
                wrote=text; return true;
            };
            var pending=ui.CopyAsync(ui.Main,tags,t=>feedback=t);
            Check(!pending.IsCompleted && feedback.Contains("重试"),"busy clipboard yields without blocking the UI");
            Check(Pump(pending) && calls==4 && wrote==tags && fallback==null && feedback.Contains("已复制"),"recover from clipboard contention, preserving all Unicode and whitespace");
            ui.WriteText=(w,text)=>{if(text=="older")return false; wrote=text;return true;};
            var earlier=ui.CopyAsync(ui.Main,"older",t=>feedback=t);
            Check(Pump(ui.CopyAsync(ui.Main,"latest",t=>feedback=t)) && !Pump(earlier) && wrote=="latest" && fallback==null,"latest click supersedes an older queued copy");
            var owner=ui.MakeArtists();
            calls=0;
            ui.WriteText=(w,text)=>{ ++calls; return false; };
            var closing=ui.CopyAsync(owner,"leave",t=>feedback=t);
            owner.Close();
            Check(!Pump(closing) && calls==1 && fallback==null,"closing a window cancels its pending copy");
            calls=0;
            Check(!Pump(ui.CopyAsync(ui.Main,tags,t=>feedback=t)) && calls==8 && fallback!=null && !feedback.Contains("已复制"),"persistent clipboard failure gets one selectable text window after bounded retries");
            Capture(fallback,"copy-manual");
            var root=(FrameworkElement)fallback.Content;
            var textBox=Descendants<TextBox>(root).Single(b=>b.Name=="CopySource");
            Check(textBox.IsReadOnly && textBox.SelectedText==tags && Descendants<Button>(root).Any(b=>b.Content as string=="另存为 TXT"),"read-only fallback selects the full text and offers TXT export");
            ui.WriteText=(w,text)=>{wrote=text;return true;};
            Click(Descendants<Button>(root).Single(b=>b.Name=="RetryCopy"));
            Check(wrote==tags && (fallback.Tag as string)=="copied","manual retry copies exact original string");
            string txt=Path.Combine(home,"手动复制.txt");
            Studio.SaveCopyText(txt,tags);
            Check(File.ReadAllBytes(txt).SequenceEqual(Encoding.UTF8.GetBytes(tags)),"TXT fallback preserves raw UTF-8 content");
            var style=new ArtistMix{Name="示例画风",Tags=tags,Note="private note"};
            var scene=new ArtistMix{Name="示例场景",Tags="sky, ocean",Note="private note"};
            store.Artists.Save(style);store.Scenes.Save(scene);
            foreach(bool isScene in new[]{false,true})
            {
                wrote="";
                var library=ui.MakeArtists(isScene);
                Capture(library,isScene?"copy-scenes":"copy-artists");
                var body=(FrameworkElement)library.Content;
                Click(Descendants<Button>(body).First(b=>b.Content as string==(isScene?"复制词":"复制串")));
                Check(wrote==(isScene?scene.Tags:tags) && ui.Message()=="" && Descendants<TextBlock>(body).Any(t=>t.Text.Contains("已复制到剪贴板")),"copy card text without notes, applying it or generating");
            }
            ui.ApplyMix(style);
            var preview=ui.MakePreview();
            Capture(preview,"copy-preview");
            wrote="";
            Click(Descendants<Button>((FrameworkElement)preview.Content).First(b=>b.Content as string=="复制文字"));
            Check(wrote==tags,"preview copies exact weights and line breaks");
            string longText=new string('海',49998)+"🐟";
            Check(Pump(ui.CopyAsync(ui.Main,longText,t=>feedback=t)) && wrote==longText,"long Unicode artist string is not truncated");
        }
        static void Run(Store db,Studio ui)
        {
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
            string file=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"NAIStudio-Setup-x64.exe");
            CopyChecks();
            InstallerChecks(file);
            var pack=new Package(file,Path.Combine(home,"installation"),Path.Combine(home,"desktop"),Path.Combine(home,"start"));
            Capture(Setup.Page(pack,false),"install");
            Capture(Setup.Page(pack,true),"uninstall");
            pack.Install(true,false);
            Check(File.ReadAllBytes(pack.Exe).SequenceEqual(File.ReadAllBytes(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"NAIStudio.exe"))),"installed binary equals compiled app");
            Check(File.Exists(pack.Menu)&&File.Exists(pack.RemoveLink)&&File.Exists(pack.Desktop)&&File.Exists(pack.Uninstaller),"start menu, desktop shortcuts and uninstaller");
            dynamic shell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
            Check(shell.CreateShortcut(pack.Desktop).TargetPath==pack.Exe && shell.CreateShortcut(pack.RemoveLink).TargetPath==pack.Uninstaller,"shortcut targets");
            pack.Install(true,false);
            pack.Remove(false);
            Check(!File.Exists(pack.Menu)&&!File.Exists(pack.Desktop)&&!File.Exists(pack.Exe)&&!File.Exists(pack.Uninstaller),"upgrade and remove test copy");
            var encoder=new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create((BitmapSource)ui.Main.Icon));
            byte[] png;
            using(var memory=new MemoryStream()) {encoder.Save(memory); png=memory.ToArray();}
            NativeChecks(png);
            var c=db.Settings;
            c.Folder=Path.Combine(home,"图片");
            Store.CheckFolder(c.Folder);
            var card=new Character {Name="测试角色",Prompt="teal eyes, 1.2::hat::",Negative="gloves",Note="仅在本地",Avatar=Pictures.Avatar(png)};
            var export=Path.Combine(home,"角色.json");
            Json.Write(export,card);
            var imported=Store.Import(export);
            Check(imported.Name==card.Name && imported.Prompt==card.Prompt && !String.IsNullOrEmpty(imported.Avatar),"avatar card export and import");
            db.SaveRoles(new List<Character>{imported});
            Capture(ui.MakeRoles(),"roles");
            CardTests(db,ui,png);
            Check(Texts.Compose(Prompt,card,"blur","832×1216","123")==Prompt+"\n"+card.Prompt+"\n尺寸：832×1216\n种子：123\n不要出现：gloves，blur","role, size, seed, combined negatives");
            Check(Texts.Compose(Prompt,null,"","","")==Prompt,"unaltered plain text");
            Check(Reply.Links(Fixture.Chat("intro ![x](https://example.invalid/a(1).png?x=2&y=4) ![](https://example.invalid/fetch)")).Count==2,"two Markdown links with query and parentheses");
            var samples=Json.Encode(new {choices=new [] {new {message=new {
                content=new object[]{new {type="text",text="![image](https://example.invalid/1.png)"},new {type="image_url",image_url=new {url="https://example.invalid/2"}}},
                images=new object[]{"https://example.invalid/3",new {image_url=new {url="https://example.invalid/4"}},new {url="https://example.invalid/3"}}
            }}}});
            Check(Reply.Links(samples).Count==4,"array content + message.images + deduplication");
            bool rejected=false;
            try { Api.Normalize("http://example.invalid/v1"); } catch(ServiceException) { rejected=true; }
            Check(rejected,"reject insecure non-loopback API");
            using(var server=new Fixture(png))
            {
                SettingsTest(ui,db,server.Url+"/v1");
                c.Selected="";
                Check(db.Key()==token,"DPAPI round trip");
                using(var api=new Api(c.BaseUrl,db.Key()))
                {
                    c.Models=Pump(api.Models(CancellationToken.None));
                    Check(c.Models.Count==4 && c.Models[0]==Model && c.Models.Last()=="text","Bearer GET /v1/models and ordering");
                    ModelTest(ui,c);
                    Check(c.Selected==Model && Texts.Find(c,"NAI-5",2).Single()==Model,"search, image filter, favorites");
                    db.Save();
                    Check(!File.ReadAllText(Path.Combine(home,"profile","settings.json")).Contains(token),"no plaintext token in settings");
                    var prompt=(TextBox)ui.Main.FindName("Prompt");
                    prompt.Text=Prompt;
                    server.Expected=ui.Message();
                    Pump(Draw(ui));
                    var status=(TextBlock)ui.Main.FindName("Status");
                    Console.WriteLine("Draw: "+status.Text);
                    Check(server.Error=="" && server.Posts==1 && server.Gets==2 && db.Gallery.Count==2,"one chat POST, two anonymous image downloads");
                    Check(((Image)ui.Main.FindName("Photo")).Source!=null && File.ReadAllBytes(db.Gallery[0].FilePath).SequenceEqual(png),"image persisted and displayed");
                    ((ComboBox)ui.Main.FindName("Amount")).SelectedIndex=3;
                    Pump(Draw(ui));
                    Check(server.Posts==3 && db.Gallery.Count==6 && server.Error=="","target 4 with two responses of two");
                    Check(Pump(api.Download("data:image/png;base64,"+Convert.ToBase64String(png),null,CancellationToken.None)).SequenceEqual(png),"inline PNG");
                    bool denied=false;
                    try { Pump(api.Download("https://external.invalid/file.png",origin=>{denied=origin=="https://external.invalid"; return false;},CancellationToken.None)); }
                    catch(ServiceException) {}
                    Check(denied && server.Gets==6,"external host requires consent");
                    foreach(int code in new int[]{401,429,503})
                    {
                        server.Code=code;
                        bool friendly=false;
                        try { Pump(api.Models(CancellationToken.None)); }
                        catch(ServiceException e) { friendly=e.Message.Contains(code.ToString()) && !e.Message.Contains(token); }
                        Check(friendly,"HTTP "+code+" safe feedback");
                    }
                    server.Code=200;
                    ReferenceTest(server,db,png);
                    var cloned=new Store(Path.Combine(home,"profile"));
                    var checkCard=new Studio(cloned,false);
                    checkCard.SelectRole(cloned.Roles[0]);
                    server.Expected=checkCard.Message();
                    server.ExpectedReference=cloned.LoadReference(cloned.Roles[0]).DataUrl;
                    int requests=server.Posts;
                    Pump(Draw(checkCard));
                    Check(server.Posts==requests+1 && server.Error=="" && cloned.Gallery[0].UsedReference,"auto-attached image reaches mock chat endpoint");
                    cloned.Remove(cloned.Gallery[0],true);
                    cloned.Remove(cloned.Gallery[0],true);
                    server.ExpectedReference=null;
                    ArtistChecks(server,png);
                    SceneChecks(server);
                    server.Delay=true;
                    bool canceled=false;
                    using(var ct=new CancellationTokenSource(150))
                    {
                        try { Pump(api.Models(ct.Token)); }
                        catch(OperationCanceledException) { canceled=true; }
                    }
                    Check(canceled,"cancel network wait");
                    using(var fast=new Api(c.BaseUrl,token,1))
                    {
                        bool elapsed=false;
                        try { Pump(fast.Models(CancellationToken.None)); }
                        catch(TimeoutException) { elapsed=true; }
                        Check(elapsed,"shortened timeout branch");
                    }
                }
            }
            using(var process=System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Assembly.GetExecutingAssembly().Location,"--reopen \""+home+"\""){UseShellExecute=false}))
                Check(process.WaitForExit(20000) && process.ExitCode==0,"restart in separate process");
            var reloaded=new Store(Path.Combine(home,"profile"));
            Check(reloaded.Settings.Folder==c.Folder && reloaded.Settings.Selected==Model && reloaded.Settings.Favorites.Single()==Model && reloaded.Key()==token && reloaded.Roles.Single().Prompt==card.Prompt && reloaded.Gallery.Count==6 && reloaded.Gallery.All(i=>File.Exists(i.FilePath)&&i.Model==Model && i.Prompt==ui.Message()),"fresh store reload, all metadata and images");
            var restart=new Studio(reloaded,false);
            Check(((Image)restart.Main.FindName("Photo")).Source!=null && ((TextBlock)restart.Main.FindName("ModelLabel")).Text.Contains(Model),"window restored model and image");
            Capture(restart.Main,"restored",1174,780);
            ((Expander)restart.Main.FindName("Params")).IsExpanded=true;
            ((Expander)restart.Main.FindName("NegativeBlock")).IsExpanded=true;
            ((TextBox)restart.Main.FindName("Prompt")).Text=Prompt;
            ((TextBox)restart.Main.FindName("Negative")).Text="blur";
            ((ComboBox)restart.Main.FindName("Size")).SelectedIndex=1;
            Capture(restart.Main,"params",1150,1020);
            Capture(restart.MakeSettings(false,false),"filled");
            Capture(restart.MakeGallery(),"gallery");
            var toDrop=reloaded.Gallery[0];
            reloaded.Remove(toDrop,false);
            Check(File.Exists(toDrop.FilePath),"remove history only");
            toDrop=reloaded.Gallery[0];
            reloaded.Remove(toDrop,true);
            Check(!File.Exists(toDrop.FilePath)&&new Store(Path.Combine(home,"profile")).Gallery.Count==4,"delete original and record");
        }
        sealed class Fixture:IDisposable
        {
            readonly TcpListener listener=new TcpListener(IPAddress.Loopback,0);
            readonly byte[] picture;
            public string Url,Expected,ExpectedReference;
            public volatile string Error="";
            public volatile bool Delay;
            public volatile int Code=200;
            public int Gets,Posts,Heads,Unexpected;
            public string NativeLocation="/login",NativeMime="application/zip";
            public byte[] NativeReply;
            public Dictionary<string,object> NativeBody;
            public Fixture(byte[] data)
            {
                picture=data; listener.Start();
                Url="http://127.0.0.1:"+((IPEndPoint)listener.LocalEndpoint).Port;
                Task.Run((Action)Loop);
            }
            public static string Chat(string content) { return Json.Encode(new {choices=new [] { new {message=new {content=content}}}}); }
            void Loop()
            {
                try
                {
                    while(true)
                    {
                        var client=listener.AcceptTcpClient();
                        Task.Run(()=>Handle(client));
                    }
                }
                catch(SocketException) {} catch(ObjectDisposedException) {} catch(InvalidOperationException) {}
            }
            static string Line(Stream input)
            {
                var line=new StringBuilder();
                int ch;
                while((ch=input.ReadByte())>=0 && ch!=10) if(ch!=13) line.Append((char)ch);
                return line.ToString();
            }
            void Handle(TcpClient client)
            {
                try
                {
                    using(client)
                    using(var stream=client.GetStream())
                    {
                        stream.ReadTimeout=5000;
                        string start=Line(stream);
                        int length=0; bool auth=false,header=false;
                        string line;
                        while((line=Line(stream))!="")
                        {
                            if(line.StartsWith("Content-Length:",StringComparison.OrdinalIgnoreCase)) length=Int32.Parse(line.Split(':')[1]);
                            if(line.StartsWith("Authorization:",StringComparison.OrdinalIgnoreCase)) {header=true;auth=line.Substring(14).Trim()=="Bearer "+token;}
                            if(line.StartsWith("Expect: 100-continue",StringComparison.OrdinalIgnoreCase)) Write(stream,"HTTP/1.1 100 Continue\r\n\r\n");
                        }
                        if(Delay) { Thread.Sleep(2500); return; }
                        string body="";
                        if(start.StartsWith("HEAD /ai/generate-image "))
                        {
                            if(header || length>0) Error="probe supplied a credential or payload";
                            Interlocked.Increment(ref Heads);
                            Write(stream,"HTTP/1.1 302 Found\r\nLocation: /login\r\nContent-Length: 0\r\nConnection: close\r\n\r\n");
                            return;
                        }
                        if(start.StartsWith("POST /ai/generate-image "))
                        {
                            if(!auth) Error="native auth";
                            var request=new BinaryReader(stream).ReadBytes(length);
                            NativeBody=Json.Parse<Dictionary<string,object>>(Encoding.UTF8.GetString(request));
                            Interlocked.Increment(ref Posts);
                            var zip=NativeReply;
                            if(Code>=300 && Code<400)
                            {
                                Write(stream,"HTTP/1.1 "+Code+" Redirect\r\nLocation: "+NativeLocation+"\r\nContent-Length: 0\r\nConnection: close\r\n\r\n");
                                return;
                            }
                            Write(stream,"HTTP/1.1 "+Code+" Reply\r\nContent-Type: "+NativeMime+"\r\nContent-Length: "+zip.Length+"\r\nConnection: close\r\n\r\n");
                            stream.Write(zip,0,zip.Length); return;
                        }
                        if(start.Contains("/login") || start.Contains("/new-route")) Interlocked.Increment(ref Unexpected);
                        bool image=start.StartsWith("GET /picture");
                        if(image)
                        {
                            if(header) Error="image auth leak";
                            Interlocked.Increment(ref Gets);
                        }
                        else if(!auth) Error="auth";
                        else if(start.StartsWith("GET /v1/models "))
                            body=Json.Encode(new {data=new [] {new {id="text"}, new {id=Model},new {id="nai-4.5-full"},new {id="生图-abc"}}});
                        else if(start.StartsWith("POST /v1/chat/completions "))
                        {
                            byte[] data=new BinaryReader(stream).ReadBytes(length);
                            var fields=Json.Parse<Dictionary<string,object>>(Encoding.UTF8.GetString(data));
                            var msgs=(System.Collections.IList)fields["messages"];
                            var msg=(Dictionary<string,object>)msgs[0];
                            if(fields.Count!=3 || (string)fields["model"]!=Model || (bool)fields["stream"] || msgs.Count!=1 ||
                                (string)msg["role"]!="user" || msg.Count!=2) Error="payload";
                            if(ExpectedReference==null)
                            {
                                if((string)msg["content"]!=Expected) Error="plain text";
                            }
                            else
                            {
                                var parts=(System.Collections.IList)msg["content"];
                                var text=(Dictionary<string,object>)parts[0];
                                var photo=(Dictionary<string,object>)parts[1];
                                var url=(Dictionary<string,object>)photo["image_url"];
                                if(parts.Count!=2 || (string)text["type"]!="text" || (string)text["text"]!=Expected ||
                                    (string)photo["type"]!="image_url" || (string)url["url"]!=ExpectedReference) Error="photo payload";
                            }
                            Interlocked.Increment(ref Posts);
                            body=Chat("已经画好！\n![image]("+Url+"/picture1.png)\n![image]("+Url+"/picture2.png?x=3&y=4)");
                        }
                        else Error="route";
                        byte[] response=image?picture:Encoding.UTF8.GetBytes(body);
                        Write(stream,"HTTP/1.1 "+Code+" Reply\r\nContent-Type: "+(image?"image/png":"application/json")+" \r\nContent-Length: "+response.Length+"\r\nConnection: close\r\n\r\n");
                        stream.Write(response,0,response.Length);
                    }
                }
                catch(Exception e) { Error=e.GetType().Name; }
            }
            static void Write(Stream stream,string data)
            {
                var bytes=Encoding.ASCII.GetBytes(data);stream.Write(bytes,0,bytes.Length);
            }
            public void Dispose() { listener.Stop(); }
        }
    }
}
