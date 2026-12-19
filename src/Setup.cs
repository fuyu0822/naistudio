using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using Forms=System.Windows.Forms;
using System.Collections.Generic;

namespace NAIStudio
{
    internal class Package
    {
        public const string Title="NAI 傻瓜工作台";
        const string Key=@"Software\Microsoft\Windows\CurrentVersion\Uninstall\NAIStudio_8F76B983";
        public readonly string Folder, Exe, Uninstaller, Desktop, Menu, RemoveLink;
        readonly string installer,desktopRoot,programsRoot;
        public readonly string Previous;
        public static string DefaultFolder
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Programs","NAIStudio"); }
        }
        internal static bool Same(string a,string b) { return String.Equals(a,b,StringComparison.OrdinalIgnoreCase); }
        public static string Normalize(string input)
        {
            string path=(input??"").Trim().Replace('/','\\');
            if(path.Length>1 && path[0]=='"' && path[path.Length-1]=='"') path=path.Substring(1,path.Length-2);
            if(path.Length==2 && path[1]==':') path+="\\";
            if(path.Length<3 || !Char.IsLetter(path[0]) || path[1]!=':' || path[2]!='\\' ||
                path.IndexOf(':',2)>=0 || path.IndexOfAny(Path.GetInvalidPathChars())>=0 || path.IndexOfAny(new[]{'*','?'})>=0)
                throw new IOException(@"请输入本机的完整安装路径，例如 D:\NAIStudio。");
            foreach(string part in path.Substring(3).Split('\\'))
                if(part.EndsWith(".") || part.EndsWith(" ")) throw new IOException("文件夹名称不能以空格或句点结尾。");
            path=Path.GetFullPath(path);
            if(path.Length==3) path=Path.Combine(path,"NAIStudio");
            path=path.TrimEnd('\\');
            if(path.Length>205) throw new IOException("安装路径过长，请选一个层级较少的文件夹。");
            return path;
        }
        static string RegisteredFolder()
        {
            try
            {
                using(var k=Registry.CurrentUser.OpenSubKey(Key))
                {
                    if(k==null || !Same(k.GetValue("DisplayName") as string,Title)) return null;
                    string folder=Normalize(k.GetValue("InstallLocation") as string);
                    if(Same((k.GetValue("UninstallString") as string??"").Trim('"'), Path.Combine(folder,"Uninstall.exe")))
                        return folder;
                }
            }
            catch(Exception) { /* Missing or unusable registration. Fall back to the per-user location. */ }
            return null;
        }
        public Package(string file,string target,string desktop,string programs,string previous=null)
        {
            installer=file;
            desktopRoot=desktop;
            programsRoot=programs;
            Previous=previous;
            Folder=target;
            Exe=Path.Combine(target,"NAIStudio.exe");
            Uninstaller=Path.Combine(target,"Uninstall.exe");
            Desktop=Path.Combine(desktop,Title+".lnk");
            Menu=Path.Combine(programs,Title,Title+".lnk");
            RemoveLink=Path.Combine(programs,Title,"卸载 "+Title+".lnk");
        }
        public static Package Current()
        {
            string previous=RegisteredFolder();
            return new Package(Assembly.GetExecutingAssembly().Location,previous??DefaultFolder,
                Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
                Environment.GetFolderPath(Environment.SpecialFolder.Programs),previous);
        }
        public Package At(string path)
        {
            return new Package(installer,Normalize(path),desktopRoot,programsRoot,Previous);
        }
        public bool Moving { get { return Previous!=null && !Same(Previous,Folder); } }
        static bool Ours(string path,string name)
        {
            try
            {
                return File.Exists(path) && (File.GetAttributes(path)&FileAttributes.ReparsePoint)==0 &&
                    Same(AssemblyName.GetAssemblyName(path).Name,name);
            }
            catch(Exception) { return false; }
        }
        void CheckFiles(bool removing=false)
        {
            if((File.Exists(Exe) && !Ours(Exe,"NAIStudio")) ||
               (File.Exists(Uninstaller) && !Ours(Uninstaller,"NAIStudio-Setup-x64")) ||
               Directory.Exists(Exe) || Directory.Exists(Uninstaller))
                throw new IOException("此目录有其他程序的同名文件。请新建一个单独的文件夹。");
            if(!removing && (Same(installer,Exe) || Same(installer,Uninstaller)))
                throw new IOException("请先把安装包放到安装目录外，再双击安装。");
        }
        static void Shortcut(string path, string target,bool remove,string oldTarget=null,bool verifyOnly=false)
        {
            if(remove && !File.Exists(path)) return;
            if(verifyOnly && !File.Exists(path)) return;
            if(!remove && !verifyOnly) Directory.CreateDirectory(Path.GetDirectoryName(path));
            dynamic shell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell",true));
            dynamic link=shell.CreateShortcut(path);
            if(File.Exists(path) && !Same((string)link.TargetPath,target) && (oldTarget==null || !Same((string)link.TargetPath,oldTarget)))
            {
                if(remove) return;
                throw new IOException("同名快捷方式已存在。");
            }
            if(verifyOnly) return;
            if(remove) File.Delete(path);
            else
            {
                link.TargetPath=target;
                link.WorkingDirectory=Path.GetDirectoryName(target);
                link.Description=Title;
                link.IconLocation=target+",0";
                link.Save();
            }
        }
        static void Place(string path,Stream contents)
        {
            string tmp=Path.Combine(Path.GetDirectoryName(path),".nai-"+Guid.NewGuid().ToString("N")+".new");
            try
            {
                using(var output=new FileStream(tmp,FileMode.CreateNew,FileAccess.Write)) contents.CopyTo(output);
                if(File.Exists(path)) File.Replace(tmp,path,null);
                else File.Move(tmp,path);
            }
            finally { if(File.Exists(tmp)) File.Delete(tmp); }
        }
        void Register()
        {
            using(var k=Registry.CurrentUser.CreateSubKey(Key))
            {
                k.SetValue("DisplayName",Title);
                k.SetValue("DisplayVersion","1.4.0");
                k.SetValue("InstallLocation",Folder);
                k.SetValue("DisplayIcon",Exe+",0");
                k.SetValue("UninstallString","\""+Uninstaller+"\"");
                k.SetValue("NoModify",1);
                k.SetValue("NoRepair",1);
                k.SetValue("EstimatedSize",(int)((new FileInfo(Exe).Length+new FileInfo(Uninstaller).Length)/1024));
            }
        }
        static void CheckLocal(string folder)
        {
            if(!Same(Normalize(folder),folder)) throw new IOException("请检查安装路径。");
            var drive=new DriveInfo(Path.GetPathRoot(folder));
            if(drive.DriveType==DriveType.Network || !drive.IsReady)
                throw new IOException("请选一个可用的本机磁盘。");
            if(File.Exists(folder)) throw new IOException("这个路径指向文件，请选择文件夹。");
        }
        static bool HasRedirect(string folder)
        {
            for(var dir=new DirectoryInfo(folder);dir!=null;dir=dir.Parent)
                if((dir.Attributes&FileAttributes.ReparsePoint)!=0) return true;
            return false;
        }
        public string Install(bool useDesktop,bool register)
        {
            CheckLocal(Folder);
            CheckFiles();
            var old=Moving?At(Previous):null;
            string oldExe=old==null?null:old.Exe;
            string oldRemove=old==null?null:old.Uninstaller;
            Shortcut(Menu,Exe,false,oldExe,true);
            Shortcut(RemoveLink,Uninstaller,false,oldRemove,true);
            Shortcut(Desktop,Exe,!useDesktop,oldExe,true);
            var payload=Assembly.Load(File.ReadAllBytes(installer));
            Directory.CreateDirectory(Folder);
            var saved=new Dictionary<string,byte[]>(StringComparer.OrdinalIgnoreCase);
            Action<string> remember=path=>saved[path]=File.Exists(path)?File.ReadAllBytes(path):null;
            try
            {
                remember(Exe);
                using(var data=payload.GetManifestResourceStream("NAIStudio.exe")) Place(Exe,data);
                remember(Uninstaller);
                using(var data=File.OpenRead(installer)) Place(Uninstaller,data);
                remember(Menu);
                Shortcut(Menu,Exe,false,oldExe);
                remember(RemoveLink);
                Shortcut(RemoveLink,Uninstaller,false,oldRemove);
                if(useDesktop || (Previous!=null && File.Exists(Desktop)))
                {
                    remember(Desktop);
                    Shortcut(Desktop,Exe,!useDesktop,oldExe);
                }
                if(register) Register();
            }
            catch
            {
                foreach(var pair in saved)
                {
                    try
                    {
                        if(pair.Value==null) File.Delete(pair.Key);
                        else using(var data=new MemoryStream(pair.Value)) Place(pair.Key,data);
                    }
                    catch(Exception) { /* A locked file may already be the original. */ }
                }
                throw;
            }
            if(old!=null && Directory.Exists(old.Folder))
            {
                const string keep="新位置已启用。旧目录中可能还留有程序文件。";
                try
                {
                    CheckLocal(old.Folder);
                    if(HasRedirect(old.Folder) || HasRedirect(Folder)) return keep;
                    if(!Ours(old.Uninstaller,"NAIStudio-Setup-x64") || !Ours(old.Exe,"NAIStudio")) return keep;
                    // An alternate drive letter or short name can still refer to the new files.
                    using(var protectApp=File.Open(Exe,FileMode.Open,FileAccess.Read,FileShare.Read))
                    using(var protectSetup=File.Open(Uninstaller,FileMode.Open,FileAccess.Read,FileShare.Read))
                    {
                        File.Delete(old.Exe);
                        File.Delete(old.Uninstaller);
                    }
                    DeleteIfEmpty(old.Folder);
                }
                catch(Exception) { return keep; }
            }
            return "";
        }
        static void DeleteIfEmpty(string folder)
        {
            try { if(Directory.Exists(folder) && Directory.GetFileSystemEntries(folder).Length==0) Directory.Delete(folder,false); }
            catch(IOException) {}
            catch(UnauthorizedAccessException) {}
        }
        public void Remove(bool registered)
        {
            if(registered && !Same(RegisteredFolder(),Folder)) throw new IOException("安装位置已更改，请重新打开卸载程序。");
            CheckLocal(Folder);
            CheckFiles(true);
            Shortcut(Desktop,Exe,true);
            Shortcut(Menu,Exe,true);
            Shortcut(RemoveLink,Uninstaller,true);
            DeleteIfEmpty(Path.GetDirectoryName(Menu));
            if(File.Exists(Exe)) File.Delete(Exe);
            if(File.Exists(Uninstaller))
            {
                if(registered && String.Equals(Uninstaller,Assembly.GetExecutingAssembly().Location,StringComparison.OrdinalIgnoreCase))
                {
                    // Windows locks a running image. Park that file in the user's temporary directory.
                    string temp=Path.Combine(Path.GetTempPath(),"NAIStudio-removed-"+Guid.NewGuid().ToString("N")+".tmp");
                    File.Move(Uninstaller,temp);
                }
                else File.Delete(Uninstaller);
            }
            if(registered) Registry.CurrentUser.DeleteSubKey(Key,false);
            DeleteIfEmpty(Folder);
        }
    }

    internal class Setup
    {
        static readonly Brush Ink=new SolidColorBrush(Color.FromRgb(25,59,61));
        static readonly Brush Sea=new SolidColorBrush(Color.FromRgb(8,120,107));
        static TextBlock Text(string s, double size, bool bold=false)
        {
            return new TextBlock { Text=s, FontSize=size, FontWeight=bold?FontWeights.SemiBold:FontWeights.Normal,
                TextWrapping=TextWrapping.Wrap, Margin=new Thickness(0,0,0,12),Foreground=Ink };
        }
        static bool Running()
        {
            Mutex mutex;
            if(!Mutex.TryOpenExisting(@"Local\NAIStudio_8F76B983_Desktop",out mutex)) return false;
            mutex.Dispose(); return true;
        }
        public static Window Page(Package package,bool remove,bool register=true)
        {
            var mode=remove?"卸载":"安装";
            var w=new Window { Width=604, Height=remove?420:458, MinWidth=488, MinHeight=385, Title=mode+" "+Package.Title, Background=Brushes.White,
                WindowStartupLocation=WindowStartupLocation.CenterScreen, FontFamily=new FontFamily("Microsoft YaHei UI"), FontSize=15,
                UseLayoutRounding=true };
            using(var source=Assembly.GetExecutingAssembly().GetManifestResourceStream("Logo.ico"))
                w.Icon=new IconBitmapDecoder(source,BitmapCreateOptions.PreservePixelFormat,BitmapCacheOption.OnLoad).Frames[0];
            var panel=new DockPanel { Margin=new Thickness(30,27,30,28) };
            w.Content=panel;
            var actions=new StackPanel {Orientation=Orientation.Horizontal, HorizontalAlignment=HorizontalAlignment.Right};
            DockPanel.SetDock(actions,Dock.Bottom); panel.Children.Add(actions);
            var cancel=new Button {Content="取消", Width=88,Height=42,Background=Brushes.White,Foreground=Ink,BorderBrush=Brushes.LightGray,Margin=new Thickness(0,0,12,0),IsCancel=true};
            cancel.Click+=(s,e)=>w.Close();
            var go=new Button {Name="InstallAction",Content=remove?"确认卸载":"立即安装", Width=145,Height=42,Background=Sea,Foreground=Brushes.White,BorderBrush=Sea,FontWeight=FontWeights.SemiBold};
            actions.Children.Add(cancel); actions.Children.Add(go);
            var top=new StackPanel();
            panel.Children.Add(new ScrollViewer { Content=top,Focusable=false,VerticalScrollBarVisibility=ScrollBarVisibility.Auto });
            var head=new StackPanel { Orientation=Orientation.Horizontal, Margin=new Thickness(0,0,0,19) };
            head.Children.Add(new Image {Source=w.Icon,Width=56,Height=56,Margin=new Thickness(0,0,15,0)});
            var title=Text(Package.Title,23,true); title.VerticalAlignment=VerticalAlignment.Center; title.Margin=new Thickness(0);
            head.Children.Add(title); top.Children.Add(head);
            var label=Text(remove?"要从这台电脑卸载工作台吗？":"选择安装位置",18,true);
            label.Margin=new Thickness(0,0,0,6);
            top.Children.Add(label);
            var info=Text(remove?"将移除程序和快捷方式。图片、设置、角色卡和收藏都会保留。":
                "为当前账户安装。已有收藏和图片的保存位置不变。",14);
            info.Foreground=new SolidColorBrush(Color.FromRgb(82,105,105));
            info.Margin=new Thickness(0,0,0,20);
            top.Children.Add(info);
            var path=Text(package.Folder,14);
            path.Visibility=remove?Visibility.Visible:Visibility.Collapsed;
            top.Children.Add(path);
            var options=new StackPanel {Name="FolderOptions",Visibility=remove?Visibility.Collapsed:Visibility.Visible};
            top.Children.Add(options);
            var caption=new DockPanel {Margin=new Thickness(0,0,0,7)};
            var restore=new Button { Name="DefaultFolder", Content="恢复默认",FontSize=13,Foreground=Sea,
                Background=Brushes.Transparent,BorderThickness=new Thickness(0),Padding=new Thickness(6,3,2,3) };
            DockPanel.SetDock(restore,Dock.Right);
            caption.Children.Add(restore);
            var folderLabel=Text("安装路径",14,true);
            folderLabel.VerticalAlignment=VerticalAlignment.Center;
            folderLabel.Margin=new Thickness(0);
            caption.Children.Add(folderLabel);
            options.Children.Add(caption);
            var row=new DockPanel();
            var browse=new Button { Name="BrowseFolder",Content="浏览…",Width=88, Height=40,Foreground=Sea,FontWeight=FontWeights.SemiBold,
                Background=new SolidColorBrush(Color.FromRgb(232,246,242)),BorderBrush=new SolidColorBrush(Color.FromRgb(183,215,208)),Margin=new Thickness(9,0,0,0) };
            DockPanel.SetDock(browse,Dock.Right);
            row.Children.Add(browse);
            var folder=new TextBox {Name="InstallFolder",Text=package.Folder, Height=40, FontSize=14,Foreground=Ink,Padding=new Thickness(9,0,9,0),
                VerticalContentAlignment=VerticalAlignment.Center,BorderBrush=new SolidColorBrush(Color.FromRgb(169,191,187))};
            System.Windows.Automation.AutomationProperties.SetName(folder,"安装路径");
            row.Children.Add(folder);
            options.Children.Add(row);
            var help=Text("",13);
            help.Name="FolderHint";
            help.Margin=new Thickness(1,7,0,16);
            options.Children.Add(help);
            var desktop=new CheckBox {Content="在桌面创建快捷方式",Foreground=Ink,FontSize=14,
                IsChecked=package.Previous==null || File.Exists(package.Desktop),Margin=new Thickness(0,3,0,6)};
            options.Children.Add(desktop);
            Action validate=()=>{
                if(remove) return;
                try
                {
                    var target=package.At(folder.Text);
                    folder.ToolTip=target.Folder;
                    bool expanded=!Package.Same(target.Folder,folder.Text.Trim().TrimEnd('\\'));
                    help.Text=expanded?"将安装到 "+target.Folder:
                        target.Moving?"将更新快捷方式，并移除旧目录中的工作台程序。":
                        target.Previous!=null?"已找到上次安装的位置。可改到其他文件夹。":
                        "可直接输入路径。文件夹不存在时会自动创建。";
                    help.Foreground=target.Moving?Brushes.DarkGoldenrod:info.Foreground;
                    go.IsEnabled=true;
                }
                catch(Exception ex)
                {
                    go.IsEnabled=false;
                    folder.ToolTip=null;
                    help.Foreground=Brushes.Firebrick;
                    help.Text=String.IsNullOrWhiteSpace(folder.Text)?"请填写安装路径，或点「浏览」选择文件夹。":ex.Message;
                }
            };
            folder.TextChanged+=(s,e)=>validate();
            validate();
            restore.Click+=(s,e)=>folder.Text=Package.DefaultFolder;
            browse.Click+=(s,e)=>{
                try
                {
                    using(var dialog=new Forms.FolderBrowserDialog {Description="选择工作台的安装文件夹，或新建一个专用文件夹",ShowNewFolderButton=true})
                    {
                        string initial=folder.ToolTip as string;
                        if(initial!=null && Directory.Exists(initial)) dialog.SelectedPath=initial;
                        if(dialog.ShowDialog()==Forms.DialogResult.OK) folder.Text=Package.Normalize(dialog.SelectedPath);
                    }
                }
                catch(Exception ex){ MessageBox.Show(w,"请选择本机的文件夹，或直接填写路径。\n\n"+ex.Message,Package.Title); }
            };
            bool done=false;
            go.Click+=(s,e)=>{
                if(done)
                {
                    if(!remove)
                    {
                        try { Process.Start(new ProcessStartInfo(package.Exe){WorkingDirectory=package.Folder,UseShellExecute=false}); }
                        catch { MessageBox.Show(w,"未能启动，请从开始菜单打开工作台。"); }
                    }
                    w.Close(); return;
                }
                if(register && Running()) { MessageBox.Show(w,"请先关闭正在运行的工作台，再继续。"); return; }
                try
                {
                    string note="";
                    if(remove)
                    {
                        if(register) Directory.SetCurrentDirectory(Path.GetTempPath());
                        package.Remove(register);
                    }
                    else
                    {
                        var selected=package.At(folder.Text);
                        if(selected.Moving && register && MessageBox.Show(w,"将程序安装到\n"+selected.Folder+
                            "\n\n安装成功后将更新快捷方式，移除以下目录中的旧版程序文件\n"+selected.Previous+
                            "\n\n图片、设置和收藏都会保留。继续安装吗？",Package.Title,MessageBoxButton.YesNo,MessageBoxImage.Question)!=MessageBoxResult.Yes) return;
                        note=selected.Install(desktop.IsChecked==true,register);
                        package=selected;
                    }
                    done=true;
                    options.Visibility=Visibility.Collapsed;
                    path.Visibility=Visibility.Visible;
                    path.Text=package.Folder;
                    label.Text=mode+"完成";
                    info.Text=remove?"作品和本地数据已保留。":note!=""?note:"工作台已安装到以下位置。";
                    if(remove) path.Text=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"NAIStudio");
                    cancel.Content="关闭";
                    if(remove) cancel.Visibility=Visibility.Collapsed;
                    go.Content=remove?"完成":"打开工作台";
                }
                catch(Exception ex)
                {
                    string reason=ex is UnauthorizedAccessException?"此目录没有写入权限，请选择其他文件夹。":ex.Message;
                    MessageBox.Show(w,mode+"未完成。\n\n"+reason,Package.Title);
                }
            };
            return w;
        }
        internal static bool DifferentDrives(string file,string temp)
        {
            return !Package.Same(Path.GetPathRoot(file),Path.GetPathRoot(temp));
        }
        [STAThread]
        public static void Main(string[] args)
        {
            var package=Package.Current();
            string self=Assembly.GetExecutingAssembly().Location;
            var temp=Path.GetFullPath(Path.GetTempPath());
            bool helper=args.Length==1 && args[0]=="--uninstall-copy";
            if(helper && (package.Previous==null || !Package.Same(Path.GetDirectoryName(self),temp.TrimEnd('\\')) ||
                !Path.GetFileName(self).StartsWith("NAIStudio-remove-",StringComparison.OrdinalIgnoreCase))) return;
            bool remove=helper || Package.Same(self,package.Uninstaller);
            // A running Windows image cannot be renamed across volumes. Start the
            // confirmation UI in a temporary copy so the installed file is unlocked.
            if(!helper && remove && DifferentDrives(self,temp))
            {
                try
                {
                    string copy=Path.Combine(temp,"NAIStudio-remove-"+Guid.NewGuid().ToString("N")+".exe");
                    File.Copy(self,copy,false);
                    Process.Start(new ProcessStartInfo(copy,"--uninstall-copy"){WorkingDirectory=temp,UseShellExecute=false});
                }
                catch(Exception ex){ MessageBox.Show("无法启动卸载程序。\n\n"+ex.Message,Package.Title); }
                return;
            }
            bool first;
            using(var guard=new Mutex(true,@"Local\NAIStudio_Setup_8F76B983",out first))
            {
                if(!first) { MessageBox.Show("安装程序已经打开。"); return; }
                var app=new Application();
                app.Run(Page(package,remove));
                if(helper)
                {
                    try { File.Move(self,Path.ChangeExtension(self,".tmp")); }
                    catch(IOException) { }
                    catch(UnauthorizedAccessException) { }
                }
            }
        }
    }
}
