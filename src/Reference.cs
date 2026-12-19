using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace NAIStudio
{
    // Only explicit card saves persist a processed photo. A session override stays in memory.
    internal sealed class ReferencePhoto
    {
        const int Maximum=1536;
        public string DataUrl;
        public BitmapSource Bitmap;
        public string Description;
        public byte[] Bytes()
        {
            return Convert.FromBase64String(DataUrl.Substring(DataUrl.IndexOf(',')+1));
        }
        public static ReferencePhoto Restore(byte[] data,bool fromImport)
        {
            string kind=Pictures.TypeOf(data);
            if(data.Length>12*1024*1024 || (kind!=".png" && kind!=".jpg"))
                throw new InvalidDataException("角色参考图格式不正确，或超过 12 MB。");
            var pixels=Pictures.Read(data,Maximum);
            if(fromImport) return Prepare(pixels.Bitmap,kind==".jpg");
            if(Math.Max(pixels.OriginalWidth,pixels.OriginalHeight)>Maximum)
                throw new InvalidDataException("本地参考图尺寸异常，请重新选图。");
            return new ReferencePhoto {
                Bitmap=pixels.Bitmap,
                Description=pixels.OriginalWidth+" × "+pixels.OriginalHeight+"  ·  "+Math.Max(1,data.Length/1024)+" KB",
                DataUrl=(kind==".jpg"?"data:image/jpeg;base64,":"data:image/png;base64,")+Convert.ToBase64String(data)
            };
        }
        public static ReferencePhoto Open(string file)
        {
            if(!Store.LocalPath(file)) throw new InvalidDataException("请选择本机中的参考图。");
            if(new FileInfo(file).Length>Pictures.Limit) throw new InvalidDataException("参考图不能超过 48 MB。");
            byte[] raw=File.ReadAllBytes(file);
            BitmapSource pixels=Pictures.Read(raw,Maximum).Bitmap;
            bool jpeg=Pictures.TypeOf(raw)==".jpg";
            if(jpeg)
            {
                int orientation=1;
                using(var stream=new MemoryStream(raw,false))
                {
                    try
                    {
                        var meta=BitmapDecoder.Create(stream,BitmapCreateOptions.DelayCreation,BitmapCacheOption.None).Frames[0].Metadata as BitmapMetadata;
                        if(meta!=null) orientation=Convert.ToInt32(meta.GetQuery("/app1/ifd/{ushort=274}"));
                    }
                    catch { orientation=1; }
                }
                var t=new TransformGroup();
                if(orientation==2 || orientation==5 || orientation==7) t.Children.Add(new ScaleTransform(-1,1));
                if(orientation==4) t.Children.Add(new ScaleTransform(1,-1));
                if(orientation==3) t.Children.Add(new RotateTransform(180));
                if(orientation==5 || orientation==8) t.Children.Add(new RotateTransform(270));
                if(orientation==6 || orientation==7) t.Children.Add(new RotateTransform(90));
                if(t.Children.Count>0) pixels=new TransformedBitmap(pixels,t);
            }
            return Prepare(pixels,jpeg);
        }
        public static ReferencePhoto Prepare(BitmapSource source,bool jpeg)
        {
            int longest=Math.Max(source.PixelWidth,source.PixelHeight);
            if((long)source.PixelWidth*source.PixelHeight>64000000) throw new InvalidDataException("图片尺寸过大，请先缩小参考图。");
            if(longest>Maximum)
            {
                double k=(double)Maximum/longest;
                source=new TransformedBitmap(source,new ScaleTransform(k,k));
            }
            var pixels=new FormatConvertedBitmap(source,jpeg?PixelFormats.Bgr24:PixelFormats.Bgra32,null,0);
            int w=pixels.PixelWidth,h=pixels.PixelHeight;
            int stride=w*(jpeg?3:4);
            byte[] raw=new byte[h*stride];
            pixels.CopyPixels(raw,stride,0);
            // Only pixel data is carried forward. In particular, do not forward GPS, EXIF or the filename.
            var clean=BitmapSource.Create(w,h,96,96,pixels.Format,null,raw,stride);
            clean.Freeze();
            BitmapEncoder encoder=jpeg?(BitmapEncoder)new JpegBitmapEncoder { QualityLevel=92 }:new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(clean));
            using(var stream=new MemoryStream())
            {
                encoder.Save(stream);
                var data=stream.ToArray();
                return new ReferencePhoto {
                    Bitmap=Pictures.Read(data,Maximum).Bitmap,
                    Description=w+" × "+h+"  ·  "+Math.Max(1,data.Length/1024)+" KB",
                    DataUrl=(jpeg?"data:image/jpeg;base64,":"data:image/png;base64,")+Convert.ToBase64String(data)
                };
            }
        }
    }

    internal partial class Studio
    {
        ReferencePhoto photo;
        bool readingPhoto;
        void WireReference()
        {
            Btn("AddPhoto").Click+=async (s,e)=>{
                var file=new OpenFileDialog { Title="选择一张角色参考图", Filter="图片|*.png;*.jpg;*.jpeg;*.webp;*.bmp;*.gif;*.tiff;*.tif", Multiselect=false };
                if(file.ShowDialog(Main)==true) await ReadReference(file.FileName);
            };
            Btn("ClearPhoto").Click+=(s,e)=>{
                Attach(null);
                if(role!=null && role.HasReference) Status("仅本次移除。下次选中角色时会重新带上参考图。");
            };
            Btn("PinPhoto").Click+=(s,e)=>{
                if(role==null || photo==null || readingPhoto || job!=null) return;
                if(role.HasReference && !Confirm(Main,"用现在的参考图替换「"+role.Name+"」卡里的原图吗？")) return;
                try { PinReference(); }
                catch(Exception ex) { Status("保存参考图失败。"+Friendly.Error(ex),true); }
            };
            Get<Image>("RefImage").MouseLeftButtonUp+=(s,e)=>Preview();
            Main.AllowDrop=true;
            Main.PreviewDragOver+=(s,e)=>{
                if(!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
                e.Effects=job==null && !readingPhoto ? DragDropEffects.Copy : DragDropEffects.None;
                e.Handled=true;
            };
            Main.PreviewDrop+=async (s,e)=>{
                if(!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
                e.Handled=true;
                if(job!=null || readingPhoto) return;
                var files=e.Data.GetData(DataFormats.FileDrop) as string[];
                if(files==null || files.Length!=1) { Status("一次请拖入一张角色参考图。",true); return; }
                await ReadReference(files[0]);
            };
            Main.PreviewKeyDown+=async (s,e)=>{
                if(job!=null || readingPhoto || e.Key!=Key.V || Keyboard.Modifiers!=ModifierKeys.Control) return;
                if(!Clipboard.ContainsImage() || Clipboard.ContainsText()) return;
                var source=Clipboard.GetImage();
                if(source==null) return;
                e.Handled=true;
                source.Freeze();
                await ReadReference(null,source);
            };
        }
        internal async Task<bool> ReadReference(string file, BitmapSource source=null)
        {
            if(readingPhoto || job!=null) return false;
            readingPhoto=true;
            Btn("Go").IsEnabled=Get<StackPanel>("Form").IsEnabled=Get<StackPanel>("Toolbar").IsEnabled=false;
            Status("正在本机准备参考图…");
            try
            {
                var result=await Task.Run(()=>source==null?ReferencePhoto.Open(file):ReferencePhoto.Prepare(source,false));
                Attach(result);
                return true;
            }
            catch(Exception ex) { Status("参考图加载失败。"+Friendly.Error(ex)+(photo!=null?" 已保留上一张。":""),true); return false; }
            finally
            {
                readingPhoto=false;
                Btn("Go").IsEnabled=Get<StackPanel>("Form").IsEnabled=Get<StackPanel>("Toolbar").IsEnabled=true;
            }
        }
        internal void PinReference()
        {
            if(role==null || photo==null) return;
            var changed=role.Copy();
            changed.SetReference(photo);
            var updated=new System.Collections.Generic.List<Character>(db.Roles);
            updated[updated.IndexOf(role)]=changed;
            db.SaveRoles(updated);
            role=changed;
            Attach(photo,true);
            Status("参考图已存进「"+role.Name+"」，下次选角色会自动带上。");
        }
        internal void Attach(ReferencePhoto value,bool fromCard=false)
        {
            photo=value;
            RefreshNative();
            Get<Border>("RefChip").Visibility=Visible(photo!=null);
            Get<Image>("RefImage").Source=photo==null?null:photo.Bitmap;
            Btn("PinPhoto").Visibility=Visible(photo!=null && role!=null && !fromCard);
            Btn("PinPhoto").Content=role!=null && role.HasReference?"替换卡内参考图":"存进角色卡";
            Label("RefName").Text=photo==null?"":(fromCard?"来自角色卡":"本次参考图")+"  ·  "+photo.Description;
            Label("RefName").ToolTip=Label("RefName").Text;
            Btn("AddPhoto").Content=photo==null?"＋ 参考图":"换参考图";
            UpdateHint();
            Get<ScrollViewer>("FormScroll").ScrollToTop();
            Status(photo==null?"已移除参考图。":"已在本机准备参考图。请写下希望保留的角色特征和新场景。");
            ParamLabel();
        }
    }
}
