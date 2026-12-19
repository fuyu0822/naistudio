using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using Microsoft.Win32;

namespace NAIStudio
{
    // Write Unicode text directly. A busy clipboard never blocks the dispatcher in a sleep loop.
    internal static class TextClipboard
    {
        const uint UnicodeText=13, Moveable=0x0002;
        [DllImport("user32.dll")] static extern bool OpenClipboard(IntPtr owner);
        [DllImport("user32.dll")] static extern bool EmptyClipboard();
        [DllImport("user32.dll")] static extern bool CloseClipboard();
        [DllImport("user32.dll")] static extern IntPtr SetClipboardData(uint format,IntPtr handle);
        [DllImport("kernel32.dll")] static extern IntPtr GlobalAlloc(uint flags,UIntPtr size);
        [DllImport("kernel32.dll")] static extern IntPtr GlobalLock(IntPtr handle);
        [DllImport("kernel32.dll")] static extern bool GlobalUnlock(IntPtr handle);
        [DllImport("kernel32.dll")] static extern IntPtr GlobalFree(IntPtr handle);

        internal static bool TryWrite(Window owner,string value)
        {
            IntPtr hwnd=new WindowInteropHelper(owner).Handle;
            if(hwnd==IntPtr.Zero || value.IndexOf('\0')>=0) return false;
            var bytes=Encoding.Unicode.GetBytes(value+'\0');
            var memory=GlobalAlloc(Moveable,(UIntPtr)bytes.Length);
            if(memory==IntPtr.Zero) return false;
            try
            {
                var ptr=GlobalLock(memory);
                if(ptr==IntPtr.Zero) return false;
                try { Marshal.Copy(bytes,0,ptr,bytes.Length); }
                finally { GlobalUnlock(memory); }
                if(!OpenClipboard(hwnd)) return false;
                try
                {
                    if(!EmptyClipboard() || SetClipboardData(UnicodeText,memory)==IntPtr.Zero) return false;
                    memory=IntPtr.Zero; // Windows owns the block after a successful SetClipboardData.
                    return true;
                }
                finally { CloseClipboard(); }
            }
            finally { if(memory!=IntPtr.Zero) GlobalFree(memory); }
        }
    }

    internal partial class Studio
    {
        internal Func<Window,string,bool> WriteText=TextClipboard.TryWrite;
        internal Action<Window> ShowCopyWindow=w=>w.ShowDialog();
        int copySerial;
        static readonly int[] CopyWait={0,35,60,100,150,225,330,400};

        async void CopyText(Window owner,string text,TextBlock feedback)
        {
            await CopyAsync(owner,text,s=>feedback.Text=s);
        }
        internal async Task<bool> CopyAsync(Window owner,string value,Action<string> feedback,bool offerManual=true)
        {
            int serial=++copySerial;
            if(String.IsNullOrEmpty(value)) { feedback("没有可复制的文字。"); return false; }
            bool closed=false;
            EventHandler stop=(s,e)=>closed=true;
            owner.Closed+=stop;
            try
            {
                foreach(int wait in CopyWait)
                {
                    if(wait>0) await Task.Delay(wait);
                    if(closed || serial!=copySerial) return false;
                    bool success=false;
                    try { success=WriteText(owner,value); }
                    catch(ExternalException) {}
                    catch(InvalidOperationException) {}
                    catch(System.Security.SecurityException) { break; }
                    if(closed || serial!=copySerial) return false;
                    if(success)
                    {
                        feedback("已复制到剪贴板。");
                        return true;
                    }
                    if(wait==0) feedback("正在重试复制…");
                }
                if(closed || serial!=copySerial) return false;
                feedback(offerManual?"未复制，可手动复制或另存为 TXT。":"仍无法写入剪贴板，可以另存为 TXT。");
                if(offerManual)
                {
                    var view=MakeCopyWindow(owner,value,true);
                    ShowCopyWindow(view);
                    if(!closed && (view.Tag as string)=="copied") { feedback("已复制到剪贴板。"); return true; }
                }
                return false;
            }
            finally { owner.Closed-=stop; }
        }

        internal Window MakeCopyWindow(Window owner,string value,bool failed=false)
        {
            var w=Dialog(owner,"复制原文",636,454);
            var shell=Shell(w);
            DockAt(shell,Text(failed?"暂时没能复制，原文在这里":"查看与复制原文",21,"Ink",true),Dock.Top);
            var tip=Text(failed?"剪贴板暂时无法写入。可以重试，或把全文保存为 TXT。":"可以选取一段按 Ctrl+C，也可以复制或保存全文。",14,"Sub");
            tip.Margin=new Thickness(0,7,0,14);
            DockAt(shell,tip,Dock.Top);
            var source=Input(value,160);
            source.Name="CopySource";
            source.IsReadOnly=true;
            source.IsReadOnlyCaretVisible=true;
            source.IsInactiveSelectionHighlightEnabled=true;
            source.Height=Double.NaN;
            var status=Text("",13,"Sea");
            status.Margin=new Thickness(0,10,0,0);
            var copy=ActionButton(failed?"重试复制":"复制全文",null,"Primary");
            copy.Name="RetryCopy";
            copy.Click+=async (s,e)=>{
                if(await CopyAsync(w,value,t=>status.Text=t,false)) { w.Tag="copied"; copy.Content="再复制一次"; }
            };
            source.PreviewKeyDown+=async (s,e)=>{
                if(e.Key!=Key.C || Keyboard.Modifiers!=ModifierKeys.Control) return;
                e.Handled=true;
                var text=source.SelectionLength==0 || source.SelectionLength==source.Text.Length?value:source.SelectedText;
                if(await CopyAsync(w,text,t=>status.Text=t,false)) w.Tag="copied";
            };
            var save=ActionButton("另存为 TXT",()=>{
                var f=new SaveFileDialog { FileName="提示词.txt",Title="保存原文",DefaultExt=".txt",Filter="文本文档|*.txt",OverwritePrompt=true };
                if(f.ShowDialog(w)!=true) return;
                try { SaveCopyText(f.FileName,value); status.Text="已保存全文。"; }
                catch(Exception ex) { status.Text=Friendly.Error(ex); }
            },"Soft");
            var row=Row(copy,save,ActionButton("关闭",w.Close));
            row.Margin=new Thickness(0,12,0,0);
            DockAt(shell,row,Dock.Bottom);
            DockAt(shell,status,Dock.Bottom);
            shell.Children.Add(source);
            source.SelectAll();
            w.ContentRendered+=(s,e)=>{ source.Focus(); source.SelectAll(); source.ScrollToHome(); };
            return w;
        }

        internal static void SaveCopyText(string path,string value)
        {
            File.WriteAllText(path,value,new UTF8Encoding(false));
        }
    }
}
