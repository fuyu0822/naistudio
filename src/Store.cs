using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows.Media.Imaging;

namespace NAIStudio
{
    internal class Endpoint
    {
        public string BaseUrl = "";
        public string EncryptedKey = "";
        public bool UseProxy;
        public List<string> Models = new List<string>();
        public List<string> Favorites = new List<string>();
        public string Selected = "";
        public void CopyFrom(Endpoint src)
        {
            BaseUrl=src.BaseUrl; EncryptedKey=src.EncryptedKey; UseProxy=src.UseProxy;
            Models=src.Models; Favorites=src.Favorites; Selected=src.Selected;
        }
    }

    // Preserve the old top-level chat settings and store the native connection separately.
    internal class Config : Endpoint
    {
        public string Folder = "";
        public bool Native;
        public Endpoint NativeSite=new Endpoint();
        [ScriptIgnore] public Endpoint Active { get { return Native?NativeSite:this; } }
    }

    internal class Character
    {
        public string Name = "";
        public string Prompt = "";
        public string Negative = "";
        public string Note = "";
        public string Avatar = "";
        public string ReferenceId = "";
        [ScriptIgnore] public ReferencePhoto Pending;
        [ScriptIgnore] public bool HasReference { get { return Pending!=null || !String.IsNullOrEmpty(ReferenceId); } }
        public void SetReference(ReferencePhoto image)
        {
            ReferenceId="";
            Pending=image;
        }
        public Character Copy() { return (Character)MemberwiseClone(); }
        public void Validate()
        {
            Prompt=Prompt??"";
            if (String.IsNullOrWhiteSpace(Name) || (String.IsNullOrWhiteSpace(Prompt) && !HasReference))
                throw new InvalidDataException("请填写角色名字，并提供角色提示词或一张参考图。");
            if (Name.Length > 80 || Prompt.Length > 50000 || (Negative ?? "").Length > 50000 || (Note ?? "").Length > 5000)
                throw new InvalidDataException("角色卡过长。名字最多 80 字，提示词最多 5 万字，备注最多 5000 字。");
            Name = Name.Trim();
            if (!String.IsNullOrEmpty(Avatar))
                Avatar = Pictures.Avatar(Convert.FromBase64String(Avatar));
        }
    }

    internal class Entry
    {
        public string Id;
        public string FilePath;
        public string Prompt;
        public string Model;
        public string When;
        public int Width;
        public int Height;
        public bool UsedReference;
        public string NativeDetails="";
        public string MixName = "";
        public string MixTags = "";
        public string SceneName = "";
        public string SceneTags = "";
    }

    internal static class Texts
    {
        public static string Compose(string prompt, Character role, string negative, string size, string seed)
        {
            var lines = new List<string>();
            if (!String.IsNullOrWhiteSpace(prompt)) lines.Add(prompt);
            if (role != null && !String.IsNullOrWhiteSpace(role.Prompt)) lines.Add(role.Prompt);
            if (!String.IsNullOrEmpty(size)) lines.Add("尺寸：" + size);
            if (!String.IsNullOrWhiteSpace(seed)) lines.Add("种子：" + seed.Trim());
            var negatives = new List<string>();
            if (role != null && !String.IsNullOrWhiteSpace(role.Negative)) negatives.Add(role.Negative);
            if (!String.IsNullOrWhiteSpace(negative)) negatives.Add(negative);
            if (negatives.Count > 0) lines.Add("不要出现：" + String.Join("，", negatives));
            return String.Join("\n", lines);
        }
        public static bool IsImageModel(string id)
        {
            return id.Contains("生图") || id.IndexOf("nai-", StringComparison.OrdinalIgnoreCase) >= 0;
        }
        public static List<string> Find(Endpoint c, string query, int mode)
        {
            var stars = new HashSet<string>(c.Favorites);
            return c.Models.Where(x => (mode == 0 || (mode == 1 ? IsImageModel(x) : stars.Contains(x)))
                && x.IndexOf(query.Trim(), StringComparison.OrdinalIgnoreCase) >= 0)
                .OrderByDescending(x => IsImageModel(x)).ThenByDescending(x => stars.Contains(x)).ToList();
        }
    }

    internal static class Json
    {
        static JavaScriptSerializer Serializer()
        {
            return new JavaScriptSerializer { MaxJsonLength = 64 * 1024 * 1024, RecursionLimit = 48 };
        }
        public static T Parse<T>(string text) { return Serializer().Deserialize<T>(text); }
        public static string Encode(object value) { return Serializer().Serialize(value); }
        public static void Write(string path, object obj)
        {
            string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(temp, Encode(obj), new UTF8Encoding(false));
                if (File.Exists(path)) File.Replace(temp, path, null);
                else File.Move(temp, path);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }
    }

    internal class Store
    {
        readonly string configFile, rolesFile, history, references;
        public readonly ArtistLibrary Artists, Scenes;
        public readonly Config Settings;
        public readonly List<Character> Roles;
        public readonly List<Entry> Gallery = new List<Entry>();
        public int DamagedRecords;

        public Store(string home)
        {
            history = Path.Combine(home, "history");
            Directory.CreateDirectory(history);
            configFile = Path.Combine(home, "settings.json");
            rolesFile = Path.Combine(home, "characters.json");
            references = Path.Combine(home, "references");
            Artists = new ArtistLibrary(home);
            Scenes = new ArtistLibrary(home,true);
            Settings = File.Exists(configFile) ? Json.Parse<Config>(File.ReadAllText(configFile)) : new Config();
            Roles = File.Exists(rolesFile) ? Json.Parse<List<Character>>(File.ReadAllText(rolesFile)) : new List<Character>();
            if (Settings == null || Roles == null || Settings.Models == null || Settings.Favorites == null)
                throw new InvalidDataException("本地设置或角色文件损坏，请先备份工作台数据。");
            Settings.Models = Settings.Models.Where(x => !String.IsNullOrWhiteSpace(x)).Distinct().ToList();
            if(Settings.NativeSite==null) Settings.NativeSite=new Endpoint();
            var native=Settings.NativeSite;
            native.Models=NativeSpec.Models.ToList();
            if(!native.Models.Contains(native.Selected)) native.Selected=native.Models[0];
            if(native.Favorites==null) native.Favorites=new List<string>();
            foreach (string path in Directory.GetFiles(history, "*.json").OrderByDescending(x => x))
            {
                try
                {
                    var e = Json.Parse<Entry>(File.ReadAllText(path));
                    if (e.Id == Path.GetFileNameWithoutExtension(path) && ValidImage(e)) Gallery.Add(e);
                    else DamagedRecords++;
                }
                catch { DamagedRecords++; }
            }
        }
        static bool ValidImage(Entry e)
        {
            return LocalPath(e.FilePath) && Path.GetFileNameWithoutExtension(e.FilePath) == "NAI_" + e.Id
                && new [] { ".png",".jpg",".gif",".bmp",".tif",".webp" }.Contains(Path.GetExtension(e.FilePath));
        }
        public static bool LocalPath(string path)
        {
            if (String.IsNullOrEmpty(path) || path.Length < 3 || !Char.IsLetter(path[0]) ||
                path[1] != ':' || path[2] != '\\' || path.IndexOf(':',2) >= 0) return false;
            return new DriveInfo(path.Substring(0,3)).DriveType != DriveType.Network;
        }
        public static void CheckFolder(string folder)
        {
            if (!LocalPath(folder)) throw new IOException("请选择本机磁盘中的文件夹。");
            Directory.CreateDirectory(folder);
            string probe = Path.Combine(folder, ".nai-" + Guid.NewGuid().ToString("N"));
            using (var f = new FileStream(probe, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose)) f.WriteByte(1);
        }
        public static string LockKey(string key, string site)
        {
            if (String.IsNullOrEmpty(key)) return "";
            byte[] raw = Encoding.UTF8.GetBytes(key);
            try { return Convert.ToBase64String(ProtectedData.Protect(raw, Encoding.UTF8.GetBytes(site), DataProtectionScope.CurrentUser)); }
            finally { Array.Clear(raw, 0, raw.Length); }
        }
        public string Key() { return Unlock(Settings.Active); }
        public static string Unlock(Endpoint profile)
        {
            if (String.IsNullOrEmpty(profile.EncryptedKey)) return "";
            byte[] raw = ProtectedData.Unprotect(Convert.FromBase64String(profile.EncryptedKey),
                Encoding.UTF8.GetBytes(profile.BaseUrl), DataProtectionScope.CurrentUser);
            try { return Encoding.UTF8.GetString(raw); }
            finally { Array.Clear(raw, 0, raw.Length); }
        }
        public void Save() { Json.Write(configFile, Settings); }
        string ReferencePath(string id)
        {
            Guid value;
            if(!Guid.TryParseExact(id,"N",out value) || id!=value.ToString("N"))
                throw new InvalidDataException("角色参考图编号无效，请重新选图。");
            return Path.Combine(references,id+".img");
        }
        public ReferencePhoto LoadReference(Character card)
        {
            if(card==null || !card.HasReference) return null;
            if(card.Pending!=null) return card.Pending;
            var path=ReferencePath(card.ReferenceId);
            if(!File.Exists(path) || new FileInfo(path).Length>12*1024*1024)
                throw new InvalidDataException("找不到有效的角色参考图，请编辑角色重新选图。");
            return ReferencePhoto.Restore(File.ReadAllBytes(path),false);
        }
        // Picture files are immutable. A duplicate can share its picture until either card changes.
        void DiscardReference(string id)
        {
            try { File.Delete(ReferencePath(id)); }
            catch(IOException) {}
            catch(UnauthorizedAccessException) {}
            catch(InvalidDataException) {}
        }
        public void SaveRoles(List<Character> list)
        {
            var before=Roles.Select(x=>x.ReferenceId).Where(x=>!String.IsNullOrEmpty(x)).Distinct().ToList();
            var staged=new List<Character>();
            try
            {
                foreach(var card in list)
                {
                    if(card.Pending==null) continue;
                    Directory.CreateDirectory(references);
                    var id=Guid.NewGuid().ToString("N");
                    var bytes=card.Pending.Bytes();
                    using(var f=new FileStream(ReferencePath(id),FileMode.CreateNew,FileAccess.Write))
                    {
                        card.ReferenceId=id;
                        staged.Add(card);
                        f.Write(bytes,0,bytes.Length);
                    }
                }
                Json.Write(rolesFile,list);
            }
            catch
            {
                foreach(var item in staged) { DiscardReference(item.ReferenceId); item.ReferenceId=""; }
                throw;
            }
            foreach(var item in staged) item.Pending=null;
            Roles.Clear();
            Roles.AddRange(list);
            foreach(var id in before.Except(list.Select(x=>x.ReferenceId))) DiscardReference(id);
        }
        public void Export(string file, Character card, bool includeReference)
        {
            var picture=includeReference?LoadReference(card):null;
            Json.Write(file,new {card.Name,card.Prompt,card.Negative,card.Note,card.Avatar,
                ReferenceImage=picture==null?"":picture.DataUrl});
        }
        sealed class PortableCard : Character
        {
            public string ReferenceImage="";
        }
        public static Character Import(string file)
        {
            if (new FileInfo(file).Length > 20 * 1024 * 1024) throw new InvalidDataException("角色卡不能超过 20 MB。");
            var data=Json.Parse<PortableCard>(File.ReadAllText(file));
            if(data==null) throw new InvalidDataException("角色卡为空。");
            // Imported cards may contain pixels, never a path or an existing local reference ID.
            var c=new Character {Name=data.Name,Prompt=data.Prompt,Negative=data.Negative,Note=data.Note,Avatar=data.Avatar};
            if(!String.IsNullOrEmpty(data.ReferenceImage))
            {
                string url=data.ReferenceImage;
                if(!url.StartsWith("data:image/png;base64,",StringComparison.Ordinal) &&
                   !url.StartsWith("data:image/jpeg;base64,",StringComparison.Ordinal))
                    throw new InvalidDataException("仅支持内嵌的 PNG 或 JPEG 参考图。");
                c.SetReference(ReferencePhoto.Restore(Convert.FromBase64String(url.Substring(url.IndexOf(',')+1)),true));
            }
            c.Validate();
            return c;
        }
        public static Entry SaveImage(string folder, byte[] data, string prompt, string model, string historyDir, bool usedReference, ArtistMix mix, ArtistMix scene, string manual,string nativeDetails="")
        {
            string ext = Pictures.TypeOf(data);
            var image = Pictures.Read(data, 48);
            DateTime now = DateTime.Now;
            string id = now.ToString("yyyyMMdd_HHmmss_fffffff") + "_" + Guid.NewGuid().ToString("N").Substring(0,8);
            string path = Path.Combine(folder, "NAI_" + id + ext);
            var item = new Entry { Id = id, FilePath = path, Prompt = prompt, Model = model, NativeDetails=nativeDetails,
                SceneName=scene==null?"":scene.Name, SceneTags=scene==null?manual:scene.Tags,
                MixName=mix==null?"":mix.Name, MixTags=mix==null?"":mix.Tags,
                When = now.ToString("yyyy-MM-dd HH:mm:ss"), Width = image.OriginalWidth, Height = image.OriginalHeight, UsedReference=usedReference };
            using (var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write)) file.Write(data, 0, data.Length);
            try { Json.Write(Path.Combine(historyDir, id + ".json"), item); }
            catch { throw new IOException("原图已保存，但写入图库记录失败，请检查本机可用空间。"); }
            return item;
        }
        public Entry Record(byte[] data, string prompt, string model, bool usedReference=false, ArtistMix mix=null, ArtistMix scene=null, string manual="",string nativeDetails="")
        {
            return SaveImage(Settings.Folder, data, prompt, model, history, usedReference, mix, scene, manual,nativeDetails);
        }
        public void Remove(Entry item, bool deleteFile)
        {
            if (!Gallery.Contains(item) || !ValidImage(item)) throw new InvalidDataException("无法确认图片路径。");
            if (deleteFile && File.Exists(item.FilePath)) File.Delete(item.FilePath);
            File.Delete(Path.Combine(history, item.Id + ".json"));
            Gallery.Remove(item);
        }
    }

    internal static class Pictures
    {
        public const int Limit = 48 * 1024 * 1024;
        public class Photo
        {
            public int OriginalWidth, OriginalHeight;
            public BitmapSource Bitmap;
        }
        public static string TypeOf(byte[] data)
        {
            if (data.Length >= 12 && data.Length <= Limit)
            {
                if (data[0] == 137 && data[1] == 80 && data[2] == 78 && data[3] == 71) return ".png";
                if (data[0] == 255 && data[1] == 216) return ".jpg";
                if (data[0] == 71 && data[1] == 73 && data[2] == 70) return ".gif";
                if (data[0] == 66 && data[1] == 77) return ".bmp";
                if ((data[0] == 73 && data[1] == 73) || (data[0] == 77 && data[1] == 77)) return ".tif";
                if (Encoding.ASCII.GetString(data,0,4) == "RIFF" && Encoding.ASCII.GetString(data,8,4) == "WEBP") return ".webp";
            }
            throw new InvalidDataException("返回的内容不是支持的图片，链接可能已失效。");
        }
        public static Photo Read(byte[] data, int max)
        {
            TypeOf(data);
            using (var stream = new MemoryStream(data, false))
            {
                var frame = BitmapDecoder.Create(stream, BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None).Frames[0];
                var p = new Photo { OriginalWidth = frame.PixelWidth, OriginalHeight = frame.PixelHeight };
                if ((long)p.OriginalWidth * p.OriginalHeight > 64000000 || Math.Max(p.OriginalWidth, p.OriginalHeight) > 20000)
                    throw new InvalidDataException("图片尺寸过大，已跳过。");
                using (var input = new MemoryStream(data, false))
                {
                    var b = new BitmapImage();
                    b.BeginInit();
                    b.CacheOption = BitmapCacheOption.OnLoad;
                    b.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
                    if (Math.Max(p.OriginalWidth,p.OriginalHeight) > max)
                    {
                        if (p.OriginalWidth >= p.OriginalHeight) b.DecodePixelWidth = max;
                        else b.DecodePixelHeight = max;
                    }
                    b.StreamSource = input;
                    b.EndInit();
                    b.Freeze();
                    p.Bitmap = b;
                }
                return p;
            }
        }
        public static BitmapSource Load(string path, int max)
        {
            if (new FileInfo(path).Length > Limit) throw new InvalidDataException("图片过大，单张上限为 48 MB。");
            return Read(File.ReadAllBytes(path), max).Bitmap;
        }
        public static string Avatar(byte[] data)
        {
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(Read(data, 192).Bitmap));
            using (var buffer = new MemoryStream())
            {
                encoder.Save(buffer);
                return Convert.ToBase64String(buffer.ToArray());
            }
        }
    }
}
