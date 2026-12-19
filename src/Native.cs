using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace NAIStudio
{
    internal sealed class NativeSpec
    {
        public static readonly string[] Models={"nai-diffusion-5-full","nai-diffusion-5-curated","nai-diffusion-4-5-full","nai-diffusion-4-5-curated"};
        public static readonly string[] Modes={"character","character&style","style","img2img"};
        public static readonly string[] Names={"精准参考 · 角色","精准参考 · 角色和画风","精准参考 · 画风","图生图 · 底图重绘"};
        public const string Route="/ai/generate-image";
        public const string OfficialSite="https://image.novelai.net";
        public static string Root(string input)
        {
            var site=Api.Normalize(input);
            if(site.EndsWith(Route,StringComparison.OrdinalIgnoreCase)) site=site.Substring(0,site.Length-Route.Length).TrimEnd('/');
            if(site.EndsWith("/chat/completions",StringComparison.OrdinalIgnoreCase)) throw new ServiceException("原生模式请填站点根地址，去掉聊天接口路径。");
            var root=Api.Normalize(site);
            var path=new Uri(root).AbsolutePath.TrimEnd('/');
            if(IsLoginPath(path)) throw new ServiceException("这里是网页登录地址。请填写站点提供的 API 根地址。");
            return root;
        }
        internal static bool IsLoginPath(string path)
        {
            var last=path.TrimEnd('/').Split('/').Last().ToLowerInvariant();
            return last=="login" || last=="signin" || last=="sign-in";
        }
        public string Model,Positive,Negative;
        public int Width,Height,Steps,Mode;
        public double Strength,Scale;
        public uint Seed;
        public ReferencePhoto Reference;
        bool V5 { get { return Model.StartsWith("nai-diffusion-5-",StringComparison.Ordinal); } }
        public string ModeName { get { return Reference==null?"文生图":Names[Mode]; } }
        public string Summary(string seed)
        {
            return ModeName+(Reference==null?"":"  ·  强度 "+Strength.ToString("0.##"))+"  ·  "+Width+" × "+Height+
                "  ·  "+Steps+" 步  ·  CFG "+Scale.ToString("0.#")+"  ·  种子 "+seed;
        }
        public string Details()
        {
            return Summary(Seed.ToString())+(Negative.Length==0?"":"\n负面词　"+Negative);
        }
        public static uint RandomSeed()
        {
            return BitConverter.ToUInt32(Guid.NewGuid().ToByteArray(),0);
        }
        // Encode only the source pixels. Fit precise references to a standard canvas;
        // center-crop redraws to the exact requested dimensions without stretching.
        internal static byte[] Frame(BitmapSource source,int w,int h,bool fill)
        {
            double sx=(double)w/source.PixelWidth,sy=(double)h/source.PixelHeight;
            double factor=fill?Math.Max(sx,sy):Math.Min(sx,sy);
            double width=source.PixelWidth*factor,height=source.PixelHeight*factor;
            var visual=new DrawingVisual();
            RenderOptions.SetBitmapScalingMode(visual,BitmapScalingMode.HighQuality);
            using(var g=visual.RenderOpen())
            {
                g.DrawRectangle(Brushes.Black,null,new Rect(0,0,w,h));
                g.DrawImage(source,new Rect((w-width)/2,(h-height)/2,width,height));
            }
            var canvas=new RenderTargetBitmap(w,h,96,96,PixelFormats.Pbgra32);
            canvas.Render(visual);
            var encoder=new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(canvas));
            using(var stream=new MemoryStream()) { encoder.Save(stream); return stream.ToArray(); }
        }
        public byte[] PreparedPhoto()
        {
            bool redraw=Mode==3;
            var src=Reference.Bitmap;
            double ratio=(double)src.PixelWidth/src.PixelHeight;
            int w=ratio>1.2?1536:ratio<0.83?1024:1472;
            int h=ratio>1.2?1024:ratio<0.83?1536:1472;
            return Frame(src,redraw?Width:w,redraw?Height:h,redraw);
        }
        public string Payload()
        {
            if(!Models.Contains(Model)) throw new ServiceException("请选择原生模式的 V4.5 或 V5 模型。");
            if(Steps<1 || Steps>50 || Scale<1 || Scale>10 || Width<64 || Height<64 || Width%64!=0 || Height%64!=0 ||
               (long)Width*Height>3145728 || Mode<0 || Mode>=Modes.Length)
                throw new ServiceException("请检查原生模式的尺寸、步数和引导强度。");
            var p=new Dictionary<string,object> {
                {"params_version",V5?4:3},{"width",Width},{"height",Height},{"seed",Seed},{"steps",Steps},{"scale",Scale},
                {"n_samples",1},{"sampler","k_euler_ancestral"},{"negative_prompt",Negative},
                {"v4_prompt",new {caption=new {base_caption=Positive,char_captions=new object[0]},use_coords=false,use_order=true}},
                {"v4_negative_prompt",new {caption=new {base_caption=Negative,char_captions=new object[0]},legacy_uc=false}}
            };
            if(!V5) p["noise_schedule"]="karras";
            bool redraw=Reference!=null && Mode==3;
            var body=new Dictionary<string,object> {{"model",Model},{"input",Positive},{"action",redraw?"img2img":"generate"},{"parameters",p}};
            if(Reference!=null)
            {
                if(Strength<=0 || Strength>(V5 && !redraw?5:1)) throw new ServiceException("请检查参考图强度。");
                if(redraw)
                {
                    p["image"]=Convert.ToBase64String(PreparedPhoto());
                    p["strength"]=Strength;
                    p["noise"]=0;
                    p["extra_noise_seed"]=Seed;
                    body["color_correct"]=false;
                }
                else
                {
                    p["director_reference_images"]=new[]{Convert.ToBase64String(PreparedPhoto())};
                    p["director_reference_descriptions"]=new[]{new {caption=new {base_caption=Modes[Mode],char_captions=new object[0]}}};
                    p["director_reference_strength_values"]=new[]{Strength};
                    p["director_reference_secondary_strength_values"]=new[]{V5?0.0:0.3};
                    p["director_reference_information_extracted"]=new[]{1};
                }
            }
            return Json.Encode(body);
        }
    }

    internal sealed class NativeRequestException : ServiceException
    {
        public readonly string Report;
        public NativeRequestException(int code,string what,string advice,string summary)
            :base("出图 POST · HTTP "+code+"　"+what+"。"+advice+"未自动重发。")
        {
            Report="你好，我用本站 API Key 通过 Authorization: Bearer 请求 POST /ai/generate-image，"+
                "收到 HTTP "+code+"（"+summary+"）。客户端没有跟随跳转或重试。请问原生接口应填哪个 Base URL，支持 Bearer 认证吗？是否需要单独开通出图权限？谢谢！";
        }
    }

    internal sealed partial class Api
    {
        // Never echo a Location header. Redirect targets may contain cookies or tokens.
        internal static bool LoginRedirect(Uri current,Uri location)
        {
            Uri resolved;
            return location!=null && Uri.TryCreate(current,location,out resolved)
                && (resolved.Scheme=="https" || resolved.Scheme=="http")
                && NativeSpec.IsLoginPath(resolved.AbsolutePath);
        }
        internal static string ProbeResult(int code,bool login,bool useProxy)
        {
            string route=useProxy?"系统代理设置":"直连";
            string note=code>=300 && code<400 ? (login?"匿名检查跳到了登录页。":"站点返回跳转，未跟随。"):
                code==405?"站点不支持 HEAD 检查。":code==404?"未找到此路径，请核对接口地址。":
                code==401 || code==403?"站点限制匿名访问。":code==429?"请求受限，请稍后再试。":
                code>=500?"站点暂时出错，请稍后再试。":"收到了站点响应。";
            return "网络可达 · "+route+" · HTTP "+code+"　"+note+"（仅测 HEAD）";
        }
        internal static ServiceException NativeRedirect(int code,Uri current,Uri location)
        {
            bool login=LoginRedirect(current,location);
            return new NativeRequestException(code,login?"带 Key 的出图请求跳到了登录页":"带 Key 的出图请求收到跳转",
                login?"请核对本站 Key 和接口地址。":"请向站方确认最终接口地址。",
                login?"跳转至登录页":"返回重定向");
        }
        public static async Task<string> NativeProbe(string url,bool useProxy,CancellationToken cancel)
        {
            var uri=new Uri(NativeSpec.Root(url)+NativeSpec.Route);
            using(var client=new HttpClient(new HttpClientHandler{AllowAutoRedirect=false,UseCookies=false,UseProxy=useProxy,UseDefaultCredentials=false}))
            using(var req=new HttpRequestMessage(HttpMethod.Head,uri))
            {
                client.Timeout=TimeSpan.FromSeconds(12);
                try
                {
                    using(var response=await client.SendAsync(req,HttpCompletionOption.ResponseHeadersRead,cancel))
                    {
                        int code=(int)response.StatusCode;
                        return ProbeResult(code,code>=300 && code<400 && LoginRedirect(uri,response.Headers.Location),useProxy);
                    }
                }
                catch(OperationCanceledException)
                {
                    cancel.ThrowIfCancellationRequested();
                    throw new ServiceException("连接超时。请检查网络，或切换「使用系统代理」再测试。");
                }
            }
        }
        public async Task<List<byte[]>> NativeGenerate(NativeSpec spec,CancellationToken cancel)
        {
            var payload=await Task.Run(()=>spec.Payload(),cancel);
            byte[] data;
            try { data=await Request(new Uri(NativeSpec.Root(address)+NativeSpec.Route),payload,true,cancel,null,true); }
            catch(ServiceException e)
            {
                if(e.Message.StartsWith("HTTP 400") || e.Message.StartsWith("HTTP 422"))
                    throw new ServiceException(e.Message.Substring(0,8)+"　请核对该站支持的模型、参数和参考图模式。未自动重发。");
                if(e.Message.StartsWith("HTTP 413")) throw new ServiceException("HTTP 413　站点拒绝了请求大小。请缩短提示词或换一张更简单的参考图。");
                throw;
            }
            return await Task.Run(()=>NativeImages(data,cancel),cancel);
        }
        internal static List<byte[]> NativeImages(byte[] data,CancellationToken cancel)
        {
            cancel.ThrowIfCancellationRequested();
            var result=new List<byte[]>();
            var kinds=new[]{".png",".jpg",".jpeg",".webp"};
            if(data.Length<4 || data[0]!='P' || data[1]!='K')
            {
                try { if(kinds.Contains(Pictures.TypeOf(data))) return new List<byte[]> {data}; }
                catch(InvalidDataException) {}
                throw new ServiceException("没有收到 ZIP 图片包或图片。请检查是否返回了登录页或报错，核对原生接口地址。未自动重发。");
            }
            // Archive paths are never used as local paths. Limit both advertised and actual bytes.
            try
            {
                using(var stream=new MemoryStream(data,false))
                using(var zip=new ZipArchive(stream,ZipArchiveMode.Read))
                {
                    if(zip.Entries.Count>64) throw new ServiceException("ZIP 文件条目过多，已停止读取。");
                    long total=0;
                    byte[] block=new byte[65536];
                    foreach(var file in zip.Entries)
                    {
                        cancel.ThrowIfCancellationRequested();
                        if(!kinds.Any(k=>file.FullName.EndsWith(k,StringComparison.OrdinalIgnoreCase))) continue;
                        if(result.Count>=16 || file.Length>Pictures.Limit || total+file.Length>64L*1024*1024)
                            throw new ServiceException("ZIP 图片数量或解包大小超过上限。");
                        using(var input=file.Open())
                        using(var output=new MemoryStream())
                        {
                            int n;
                            while((n=input.Read(block,0,block.Length))>0)
                            {
                                cancel.ThrowIfCancellationRequested();
                                total+=n;
                                if(output.Length+n>file.Length || total>64L*1024*1024) throw new InvalidDataException();
                                output.Write(block,0,n);
                            }
                            if(output.Length!=file.Length) throw new InvalidDataException();
                            var img=output.ToArray();
                            if(kinds.Contains(Pictures.TypeOf(img))) result.Add(img);
                        }
                    }
                }
            }
            catch(InvalidDataException) { throw new ServiceException("ZIP 图片包损坏或内容无效，未自动重发。"); }
            if(result.Count==0) throw new ServiceException("ZIP 内没有可用的 PNG、JPEG 或 WebP 图片。未自动重发。");
            return result;
        }
    }
}
