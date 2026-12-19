using System.Buffers.Binary;
using System.Text.Json;
namespace CtxDrop.Core;

// The registry uses these values without requiring the Windows drawing assembly.
public enum RotateFlipType { RotateNoneFlipNone, Rotate90FlipNone, Rotate180FlipNone, Rotate270FlipNone, RotateNoneFlipX, RotateNoneFlipY }

/// <summary>Portable codec boundary. Shared geometry and output naming live in ImageGeometry.cs.</summary>
public static partial class ImageOps
{
    public const long MaxPixels = 100_000_000;
    public static int ReadOrientation(string path)
    {
        // Bounded JPEG APP1/TIFF IFD0 orientation; no decoder or external executable is loaded.
        try
        {
            using var input=File.OpenRead(path);if(input.ReadByte()!=255||input.ReadByte()!=216)return 1;
            for(int segment=0;segment<256&&input.Position<input.Length;segment++)
            {
                if(input.ReadByte()!=255)return 1;
                int marker;do{marker=input.ReadByte();}while(marker==255);
                if(marker<0||marker is 0xDA or 0xD9)return 1;
                if(marker is >=0xD0 and <=0xD7 or 0x01)continue;
                int high=input.ReadByte(),low=input.ReadByte();if(high<0||low<0)return 1;
                int length=(high<<8|low)-2;if(length<0||input.Position+length>input.Length)return 1;
                if(marker!=0xE1||length<14){input.Seek(length,SeekOrigin.Current);continue;}
                byte[] data=new byte[length];input.ReadExactly(data);
                if(!data.AsSpan(0,6).SequenceEqual("Exif\0\0"u8))continue;
                var tiff=data.AsSpan(6);bool le=tiff[0]=='I'&&tiff[1]=='I';if(!le&&!(tiff[0]=='M'&&tiff[1]=='M'))return 1;
                uint offset=le?BinaryPrimitives.ReadUInt32LittleEndian(tiff[4..8]):BinaryPrimitives.ReadUInt32BigEndian(tiff[4..8]);
                if(offset>tiff.Length-2)return 1;
                int at=(int)offset;int count=le?BinaryPrimitives.ReadUInt16LittleEndian(tiff[at..]):BinaryPrimitives.ReadUInt16BigEndian(tiff[at..]);
                for(int n=0;n<count;n++)
                {
                    int p=at+2+n*12;if(p>tiff.Length-12)return 1;
                    int tag=le?BinaryPrimitives.ReadUInt16LittleEndian(tiff[p..]):BinaryPrimitives.ReadUInt16BigEndian(tiff[p..]);if(tag!=0x0112)continue;
                    int value=le?BinaryPrimitives.ReadUInt16LittleEndian(tiff[(p+8)..]):BinaryPrimitives.ReadUInt16BigEndian(tiff[(p+8)..]);return value is >=1 and <=8?value:1;
                }
            }
        }
        catch(Exception e)when(e is IOException or UnauthorizedAccessException or ArgumentOutOfRangeException){}
        return 1;
    }
    public static (int W, int H)? TryProbeSize(string path)
    {
        // PNG header probing keeps output verification independent of an installed external tool.
        try
        {
            using var file = File.OpenRead(path); Span<byte> b = stackalloc byte[32]; int count = file.Read(b);
            if (count >= 24 && b[..8].SequenceEqual(new byte[] {137,80,78,71,13,10,26,10}))
            {
                int w = BinaryPrimitives.ReadInt32BigEndian(b[16..20]), h = BinaryPrimitives.ReadInt32BigEndian(b[20..24]);
                return w > 0 && h > 0 && (long)w * h <= MaxPixels ? (w,h) : null;
            }
            return PortableImages.ProbeAsync(path, new Settings(), CancellationToken.None).GetAwaiter().GetResult();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ToolException or JsonException) { return null; }
    }
    public static Task<(int W,int H)?> ProbeSizeAsync(JobContext c, InputItem item, CancellationToken ct) => PortableImages.ProbeAsync(item.Path,c.Settings,ct);
    public static string TempFile(string ext) { Directory.CreateDirectory(AppPaths.TempDir); return Path.Combine(AppPaths.TempDir, Guid.NewGuid().ToString("N") + ext); }
    public static void TryDelete(string path) { try { File.Delete(path); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } }
}

internal static class PortableImages
{
    internal static readonly HashSet<string> ImageExtensions=new(StringComparer.OrdinalIgnoreCase){".png",".jpg",".jpeg",".gif",".webp",".bmp",".tif",".tiff",".ico",".avif"};
    internal static async Task<string?> VerifyOutputAsync(string path,Tools tools,CancellationToken ct)
    {
        if(tools.Ffmpeg is not {} ffmpeg)
            return Path.GetExtension(path).Equals(".png",StringComparison.OrdinalIgnoreCase)&&ImageOps.TryProbeSize(path) is not null
                ? null : "The image output cannot be verified without FFmpeg. Configure its executable path.";
        try
        {
            var result=await ProcessRunner.RunAsync(ffmpeg,["-v","error","-nostdin","-i",path,"-frames:v","1","-f","null","-"],null,null,null,ct,
                limits:new ProcessLimits(TimeSpan.FromSeconds(30),MaxOutputCharacters:64*1024,MaxLineCharacters:8192));
            return result.ExitCode==0 ? null : "The image decoder rejected the output: "+string.Join(" ",result.StderrTail.TakeLast(2));
        }
        catch(ToolException ex){return "The image output could not be verified: "+ex.Message;}
    }
    internal static string ResolveFfmpeg(Settings settings) => FfmpegLocator.Find(settings) ?? throw new ToolException("Portable image actions need FFmpeg. Set its path in Settings or install it with your system package manager.");
    internal static async Task<(int W,int H)?> ProbeAsync(string path, Settings settings, CancellationToken ct)
    {
        var probe = FfmpegLocator.FindProbe(settings) ?? throw new ToolException("Portable image inspection needs ffprobe. Install FFmpeg with ffprobe or set its path.");
        var text = new System.Text.StringBuilder();
        var result = await ProcessRunner.RunAsync(probe,["-v","error","-select_streams","v:0","-show_entries","stream=width,height","-of","json",path],
            l => text.AppendLine(l),null,TimeSpan.FromSeconds(10),ct,
            limits:new ProcessLimits(TimeSpan.FromSeconds(15),MaxOutputCharacters:64*1024,MaxLineCharacters:8192));
        if(result.ExitCode != 0) throw new ToolException("ffprobe cannot read the image dimensions.");
        using var doc = JsonDocument.Parse(text.ToString());
        foreach(var stream in doc.RootElement.GetProperty("streams").EnumerateArray())
        {
            int w=stream.GetProperty("width").GetInt32(), h=stream.GetProperty("height").GetInt32();
            if(w <= 0 || h <= 0 || (long)w*h > ImageOps.MaxPixels) throw new ToolException("The image dimensions exceed the supported pixel limit.");
            return(w,h);
        }
        return null;
    }
    internal static string Describe(string path, Settings settings)
    {
        (int W,int H)? size;
        try {size=ProbeAsync(path,settings,CancellationToken.None).GetAwaiter().GetResult();}
        catch(Exception e)when(e is ToolException or JsonException or IOException){size=ImageOps.TryProbeSize(path);}
        return size is {} s ? $"Size: {s.W} × {s.H} pixels\nSafe photo metadata is not read by the portable image adapter." : "Image size is unavailable. Install FFmpeg with ffprobe for portable image inspection.";
    }
    internal static Task EditAsync(JobContext c, CancellationToken ct, string suffix, string? filter=null, string? format=null, int? quality=null,bool conversion=false)
    {
        string fmt=format??ImageOps.KeepFormat(c.Item);
        var output=conversion?c.NewOutput(ImageOps.ExtFor(fmt),suffix):c.NewSuffixed(suffix,ImageOps.ExtFor(fmt));
        bool webpConversion=conversion && fmt=="webp";
        return EncodeAsync(c,c.Item.Path,output.TempPath,filter,fmt,
            webpConversion ? ImageOps.WebpConversionQuality(c) : quality??c.Settings.JpegQuality,ct,webpConversion);
    }
    internal static async Task EncodeAsync(JobContext c,string input,string output,string? filter,string format,int quality,CancellationToken ct,bool webpConversion=false)
    {
        List<string> args=["-i",input,"-map_metadata","-1","-frames:v","1"];
        if(filter is not null) args.AddRange(["-vf",filter]);
        if(format == "jpeg") args.AddRange(["-q:v",Math.Clamp(31-(quality*29/100),2,31).ToString(CultureInfo.InvariantCulture)]);
        if(format == "webp") args.AddRange(["-quality",Math.Clamp(quality,webpConversion?0:1,100).ToString(CultureInfo.InvariantCulture)]);
        args.Add(output);
        await Ffmpeg.RunAsync(ResolveFfmpeg(c.Settings),args,c.Progress,ct);
    }
    internal static async Task CompareAsync(JobContext c,CancellationToken ct)
    {
        if(CompareHandlers.ExactlyTwo(c.Items) is {} why) throw new ToolException("Compare "+why+".");
        var a=await ProbeAsync(c.Items[0].Path,c.Settings,ct) ?? throw new ToolException("Cannot read first image.");
        var b=await ProbeAsync(c.Items[1].Path,c.Settings,ct) ?? throw new ToolException("Cannot read second image.");
        int w=Math.Min(a.W,b.W),h=Math.Min(a.H,b.H),t=Math.Clamp(c.Int("tolerance",16),0,255);
        var o=c.NewOutputIn(c.Items[0].Dir,$"{c.Items[0].Stem} vs {c.Items[1].Stem}",".png");
        string filters=FormattableString.Invariant($"[0:v]crop={w}:{h},split[a][ad];[1:v]crop={w}:{h},split[b][bd];[ad][bd]blend=all_mode=difference,lutrgb=r='if(gt(val,{t}),255,0)':g='if(gt(val,{t}),255,0)':b='if(gt(val,{t}),255,0)',colorchannelmixer=rr=1:rg=1:rb=1:gr=0:gg=0:gb=0:br=0:bg=0:bb=0[d];[a][d][b]hstack=inputs=3[out]");
        await Ffmpeg.RunAsync(ResolveFfmpeg(c.Settings),["-i",c.Items[0].Path,"-i",c.Items[1].Path,"-filter_complex",filters,"-map","[out]","-frames:v","1",o.TempPath],c.Progress,ct);
        c.Message="Image comparison saved: original, differences above tolerance, original. Only the overlapping dimensions are compared.";
        c.ClipboardText=c.Message;
    }
}

internal static partial class Handlers
{
    public static Task ConvertImage(JobContext c,CancellationToken ct,string fmt) => PortableImages.EditAsync(c,ct,"_converted",fmt=="ico"?"scale=256:256:force_original_aspect_ratio=decrease,pad=256:256:(ow-iw)/2:(oh-ih)/2:color=0x00000000":null,format:fmt,conversion:true);
    public static async Task Resize(JobContext c,CancellationToken ct,Func<int,int,(int W,int H)> size)
    {
        var src=await PortableImages.ProbeAsync(c.Item.Path,c.Settings,ct) ?? throw new ToolException("Cannot read image dimensions.");
        var (w,h)=size(src.W,src.H);
        if((w,h)==src) { c.Skip("Already the requested size, nothing to do"); return; }
        if(w<=0||h<=0||(long)w*h>ImageOps.MaxPixels) throw new ToolException("The requested image dimensions exceed the pixel limit.");
        await PortableImages.EditAsync(c,ct,$"_{w}x{h}",$"scale={w}:{h}:flags=lanczos");
    }
    public static Task ResizeCustom(JobContext c,CancellationToken ct)=>Resize(c,ct,(w,h)=>c.Int("maxw",0)>0||c.Int("maxh",0)>0?ImageOps.FitWithin(w,h,c.Int("maxw",0),c.Int("maxh",0)):ImageOps.ScalePercent(w,h,c.Num("percent",100)));
    public static Task CompressImage(JobContext c,CancellationToken ct)=>PortableImages.EditAsync(c,ct,"_compressed",format:c.Item.Format is "jpeg" or "webp"?c.Item.Format:"png",quality:c.Int("quality",80));
    public static async Task FitImage(JobContext c,CancellationToken ct)
    {
        var src=await PortableImages.ProbeAsync(c.Item.Path,c.Settings,ct) ?? throw new ToolException("Cannot read image dimensions.");
        string fmt=c.Str("fitformat") is "jpeg" or "webp" ? c.Str("fitformat") : c.Item.Format is "jpeg" or "png" ? c.Item.Format:"jpeg";
        long limit=(long)(c.Int("maxkb",500)*1024);
        if(limit<=0) throw new ToolException("Use a positive size limit.");
        var o=c.NewSuffixed("_fitted",ImageOps.ExtFor(fmt));
        var found=await ImageFit.FitAsync(src.W,src.H,limit,fmt!="png",async(w,h,q)=> { await PortableImages.EncodeAsync(c,c.Item.Path,o.TempPath,$"scale={w}:{h}:flags=lanczos",fmt,q,ct); return new FileInfo(o.TempPath).Length; },ct);
        if(found is null) throw new ToolException("The image cannot fit under the requested size.");
        await PortableImages.EncodeAsync(c,c.Item.Path,o.TempPath,$"scale={found.Width}:{found.Height}:flags=lanczos",fmt,found.Quality,ct);
        long written=new FileInfo(o.TempPath).Length;
        if(written>limit) throw new ToolException("The image exceeds the requested size after encoding.");
        c.Message=FitOutput.SizeMessage(written,limit);
    }
    public static async Task StripMetadata(JobContext c,CancellationToken ct)
    {
        if(c.Item.Format=="png"||c.Item.Format=="jpeg"&&ImageOps.ReadOrientation(c.Item.Path)<=1)
        {
            if(new FileInfo(c.Item.Path).Length>128L*1024*1024)throw new ToolException("Lossless metadata stripping accepts at most 128 MiB.");
            byte[] input=await File.ReadAllBytesAsync(c.Item.Path,ct);
            byte[] output=c.Item.Format=="png"?MetadataStripper.StripPng(input):MetadataStripper.StripJpeg(input);
            await File.WriteAllBytesAsync(c.NewSuffixed("_clean",c.Item.Ext).TempPath,output,ct);return;
        }
        await PortableImages.EditAsync(c,ct,"_clean",quality:95);
        if(c.Item.Format=="jpeg")c.Message="Re-encoded (quality 95) to keep the photo upright";
    }
    public static Task Rotate(JobContext c,CancellationToken ct,RotateFlipType how,string suffix)=>PortableImages.EditAsync(c,ct,suffix,how switch {RotateFlipType.Rotate90FlipNone=>"transpose=1",RotateFlipType.Rotate270FlipNone=>"transpose=2",RotateFlipType.Rotate180FlipNone=>"hflip,vflip",RotateFlipType.RotateNoneFlipX=>"hflip",RotateFlipType.RotateNoneFlipY=>"vflip",_=>null});
    public static async Task Thumbnail(JobContext c,CancellationToken ct)
    {
        var src=await PortableImages.ProbeAsync(c.Item.Path,c.Settings,ct)??throw new ToolException("Cannot read image dimensions.");
        var size=ImageOps.FitWithin(src.W,src.H,256,256);
        string format=c.Item.Format is "png" or "gif" or "ico" or "webp" or "tiff"?"png":"jpeg";
        await PortableImages.EditAsync(c,ct,"_thumb",$"scale={size.W}:{size.H}:flags=lanczos",format);
    }
    public static Task GifToMp4(JobContext c,CancellationToken ct) {var o=c.NewOutput(".mp4","_converted"); return Ffmpeg.RunAsync(PortableImages.ResolveFfmpeg(c.Settings),["-i",c.Item.Path,"-movflags","+faststart","-pix_fmt","yuv420p",o.TempPath],c.Progress,ct);}
    public static async Task Watermark(JobContext c,CancellationToken ct)
    {
        string text=c.Str("text").Trim();
        if(text.Length==0) { c.Skip("Enter the watermark text."); return; }
        if(text.Length>4096) throw new ToolException("Use at most 4096 watermark characters.");
        string file=ImageOps.TempFile(".txt");
        try
        {
            await File.WriteAllTextAsync(file,text,new System.Text.UTF8Encoding(false),ct);
            string escaped="'"+file.Replace("\\","/").Replace(":","\\:").Replace("'","'\\''")+"'";
            await PortableImages.EditAsync(c,ct,"_watermarked",$"drawtext=textfile={escaped}:fontsize=h*0.035:fontcolor=white@0.8:shadowcolor=black:shadowx=1:shadowy=1:x=w-tw-16:y=h-th-16");
        }
        finally { ImageOps.TryDelete(file); }
    }
    public static async Task ImagesToPdf(JobContext c,CancellationToken ct)
    {
        var output=c.Items.Count==1?c.NewOutput(".pdf","_images"):c.NewOutputIn(c.Item.Dir,c.Item.Stem+"_combined",".pdf");
        await using var stream=new FileStream(output.TempPath,FileMode.CreateNew,FileAccess.Write);
        using var pdf=new PdfPageWriter(stream,c.Items.Count);
        foreach(var item in c.Items)
        {
            ct.ThrowIfCancellationRequested();
            var size=await PortableImages.ProbeAsync(item.Path,c.Settings,ct)??throw new ToolException("Cannot read image dimensions.");
            string jpeg=ImageOps.TempFile(".jpg");
            try
            {
                await PortableImages.EncodeAsync(c,item.Path,jpeg,"format=rgb24","jpeg",c.Settings.JpegQuality,ct);
                if(new FileInfo(jpeg).Length>128L*1024*1024) throw new ToolException("The JPEG page exceeds 128 MiB.");
                pdf.AddPage(new PdfWriter.Page(await File.ReadAllBytesAsync(jpeg,ct),size.W,size.H,96,96));
            }
            finally { ImageOps.TryDelete(jpeg); }
        }
        pdf.Finish();
    }
}
internal static partial class MediaHandlers
{
    public static Task Grayscale(JobContext c,CancellationToken ct)=>PortableImages.EditAsync(c,ct,"_bw","hue=s=0");
    public static Task Invert(JobContext c,CancellationToken ct)=>PortableImages.EditAsync(c,ct,"_inverted","negate");
    public static async Task TrimBorders(JobContext c,CancellationToken ct)
    {
        var s=await PortableImages.ProbeAsync(c.Item.Path,c.Settings,ct)??throw new ToolException("Cannot read image dimensions.");
        string raw=ImageOps.TempFile(".rgba");
        try
        {
            await Ffmpeg.RunAsync(PortableImages.ResolveFfmpeg(c.Settings),["-i",c.Item.Path,"-frames:v","1","-pix_fmt","rgba","-f","rawvideo",raw],c.Progress,ct);
            long length=checked((long)s.W*s.H*4);
            if(new FileInfo(raw).Length!=length) throw new ToolException("The decoded image does not match its dimensions.");
            byte[] pixels=await File.ReadAllBytesAsync(raw,ct);
            int left=s.W,top=s.H,right=-1,bottom=-1;
            for(int y=0;y<s.H;y++)
            {
                ct.ThrowIfCancellationRequested();
                for(int x=0;x<s.W;x++)
                {
                    int i=(y*s.W+x)*4;
                    bool same=pixels[i+3]==0&&pixels[3]==0;
                    if(!same) { same=true; for(int k=0;k<4;k++) if(Math.Abs(pixels[i+k]-pixels[k])>12) {same=false;break;} }
                    if(same) continue;
                    left=Math.Min(left,x);top=Math.Min(top,y);right=Math.Max(right,x);bottom=Math.Max(bottom,y);
                }
            }
            if(right<0 || left==0&&top==0&&right==s.W-1&&bottom==s.H-1) {c.Skip("No border to trim");return;}
            await PortableImages.EditAsync(c,ct,"_trimmed",$"crop={right-left+1}:{bottom-top+1}:{left}:{top}");
        }
        finally {ImageOps.TryDelete(raw);}
    }
    public static Task Square(JobContext c,CancellationToken ct)=>PortableImages.EditAsync(c,ct,"_square","pad=max(iw\\,ih):max(iw\\,ih):(ow-iw)/2:(oh-ih)/2:color=white");
    public static async Task Combine(JobContext c,CancellationToken ct)
    {
        if(c.Items.Count>256) throw new ToolException("Combine accepts at most 256 images.");
        var sizes=new List<(int W,int H)>();
        foreach(var item in c.Items) sizes.Add(await PortableImages.ProbeAsync(item.Path,c.Settings,ct)??throw new ToolException("Cannot read image dimensions."));
        string layout=c.Str("layout") is {Length:>0} v?v:"grid";
        var plan=PixelOps.PlanCombine(sizes,layout,layout=="grid"?8:0);
        List<string> args=[]; foreach(var item in c.Items) args.AddRange(["-i",item.Path]);
        var filters=new List<string>();
        for(int n=0;n<c.Items.Count;n++) {var d=plan.Dests[n];filters.Add($"[{n}:v]scale={d.Width}:{d.Height}:flags=lanczos[i{n}]");}
        if(c.Items.Count==1) filters.Add($"[i0]pad={plan.Width}:{plan.Height}:{plan.Dests[0].X}:{plan.Dests[0].Y}:white[out]");
        else filters.Add(string.Concat(Enumerable.Range(0,c.Items.Count).Select(n=>$"[i{n}]"))+$"xstack=inputs={c.Items.Count}:layout="+string.Join('|',plan.Dests.Select(d=>$"{d.X}_{d.Y}"))+":fill=white[out]");
        args.AddRange(["-filter_complex",string.Join(';',filters),"-map","[out]","-frames:v","1"]);
        var output=c.NewOutputIn(c.Item.Dir,Handlers.BatchStem(c)+(layout=="grid"?" contact sheet":" combined"),".png");args.Add(output.TempPath);
        await Ffmpeg.RunAsync(PortableImages.ResolveFfmpeg(c.Settings),args,c.Progress,ct);
        c.Message=$"{plan.Width}×{plan.Height}";
    }
}
