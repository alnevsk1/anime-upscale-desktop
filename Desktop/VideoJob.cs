using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;

internal static class VideoJob
{
    private static readonly string Tools = Path.Combine(AppContext.BaseDirectory, "tools");
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;


    private sealed class Child : IDisposable
    {
        public Process Process { get; }
        private readonly CancellationTokenRegistration registration;
        private readonly StringBuilder errors = new();

        public Child(string tool, IEnumerable<string> args, CancellationToken token, bool input = false, bool output = false)
        {
            token.ThrowIfCancellationRequested();
            var info = new ProcessStartInfo(Path.Combine(Tools, tool + ".exe")) {
                WorkingDirectory = Tools, UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardError = true, RedirectStandardInput = input, RedirectStandardOutput = output
            };
            foreach (var arg in args) info.ArgumentList.Add(arg);
            Process = new Process { StartInfo = info };
            Process.ErrorDataReceived += (_, e) => {
                if (string.IsNullOrWhiteSpace(e.Data) || e.Data.EndsWith('%')) return;
                lock (errors) { if (errors.Length > 8192) errors.Clear(); errors.AppendLine(e.Data); }
            };
            Process.Start();
            Process.BeginErrorReadLine();
            registration = token.Register(Kill);
        }

        private void Kill()
        {
            try { if (!Process.HasExited) Process.Kill(true); } catch (InvalidOperationException) { }
        }

        public async Task Check(CancellationToken token)
        {
            await Process.WaitForExitAsync(token);
            Process.WaitForExit();
            token.ThrowIfCancellationRequested();
            if (Process.ExitCode != 0) throw new IOException($"{Path.GetFileName(Process.StartInfo.FileName)}: {errors}");
        }

        public void Dispose()
        {
            registration.Dispose();
            Kill();
            Process.WaitForExit();
            Process.Dispose();
        }
    }

    private static double Number(JsonElement obj, string key, double fallback = 0) =>
        obj.TryGetProperty(key, out var item) && double.TryParse(item.ToString(), NumberStyles.Float, Inv, out var n) && double.IsFinite(n) ? n : fallback;

    public static async Task Run(string source, string destination, int height, Action<double,string> update, CancellationToken token)
    {
        if (File.Exists(destination)) throw new IOException("The output file already exists. Choose a different name.");
        using var probe = new Child("ffprobe", ["-v","error","-show_format","-show_streams","-of","json",source], token, output:true);
        string json = await probe.Process.StandardOutput.ReadToEndAsync(token);
        await probe.Check(token);
        using var meta = JsonDocument.Parse(json);
        var streams = meta.RootElement.GetProperty("streams").EnumerateArray().ToArray();
        var video = streams.FirstOrDefault(s => s.GetProperty("codec_type").GetString()=="video" &&
            (!s.TryGetProperty("disposition", out var d) || Number(d,"attached_pic")==0));
        if (video.ValueKind == JsonValueKind.Undefined) throw new IOException("The file contains no video track.");
        if (streams.Any(s => s.GetProperty("codec_type").GetString() is "subtitle" or "attachment"))
            throw new IOException("This file contains subtitles or attachments. Choose a file with only video and audio tracks.");
        if (video.TryGetProperty("field_order",out var field) && field.GetString() is not ("unknown" or "progressive"))
            throw new IOException("Deinterlace this video before upscaling it.");
        if (video.TryGetProperty("color_transfer",out var transfer) && transfer.GetString() is "smpte2084" or "arib-std-b67")
            throw new IOException("HDR video is not supported.");
        if (video.TryGetProperty("side_data_list",out var side) && side.EnumerateArray().Any(s => Number(s,"rotation") != 0))
            throw new IOException("Videos with rotation metadata are not supported.");
        string pix = video.GetProperty("pix_fmt").GetString() ?? "";
        if (pix is not ("yuv420p" or "yuvj420p" or "yuv422p" or "yuv444p" or "nv12" or "rgb24" or "bgr24"))
            throw new IOException($"Unsupported pixel format ({pix}). Choose an 8-bit SDR video.");
        int h=(int)Number(video,"height"), w=(int)Number(video,"width");
        if (h<=0 || w<=0 || height<=h || height>4*h) throw new IOException("Choose an output height greater than the input height and no more than four times as large.");
        string rate = video.GetProperty("avg_frame_rate").GetString() ?? "";
        var parts = rate.Split('/');
        if (parts.Length!=2 || !double.TryParse(parts[0],Inv,out var num) || !double.TryParse(parts[1],Inv,out var den) || den<=0 || num/den is <=0 or >120)
            throw new IOException("Could not determine the video frame rate.");
        double fps=num/den, sar=1;
        if (video.TryGetProperty("sample_aspect_ratio",out var aspect)) {
            var a=aspect.ToString().Split(':');
            if (a.Length==2 && double.TryParse(a[0],Inv,out var x) && double.TryParse(a[1],Inv,out var y) && x>0 && y>0) sar=x/y;
        }
        int width=checked(2*(int)Math.Round(w*sar*height/h/2));
        if(width<2 || width>8192) throw new IOException("The output width is outside the supported range.");
        int scale=Math.Clamp((int)Math.Ceiling((double)height/h),2,4);
        var format=meta.RootElement.GetProperty("format");
        double duration=Number(format,"duration");
        double offset=Math.Max(0,Number(video,"start_time",Number(format,"start_time"))-Number(format,"start_time"));
        string id=Guid.NewGuid().ToString("N");
        string partial=Path.Combine(Path.GetDirectoryName(Path.GetFullPath(destination))!,id+".partial.mp4");
        string track="0:"+video.GetProperty("index").GetInt32();
        try {
            using var decoder = new Child("ffmpeg",["-v","error","-nostdin","-i",source,"-map",track,"-vf","setpts=PTS-STARTPTS,fps="+rate,"-c:v","rawvideo","-threads","2","-pix_fmt","rgb24","-f","rawvideo","pipe:1"], token,output:true);
            string model=Path.Combine(Tools,"models",$"realesr-animevideov3-x{scale}");
            using var engine = new Child("StreamWorker",[w.ToString(Inv),h.ToString(Inv),scale.ToString(Inv),model],token,input:true,output:true);
            using var encoder = new Child("ffmpeg",["-v","error","-n","-itsoffset",offset.ToString("F6",Inv),"-framerate",rate,"-f","rawvideo","-pixel_format","rgb24","-video_size",$"{w*scale}x{h*scale}","-i","pipe:0","-i",source,"-map","0:v:0","-map","1:a?","-vf",$"scale={width}:{height}:flags=lanczos,setsar=1","-fps_mode","passthrough","-c:v","libx264","-preset","veryfast","-crf","17","-pix_fmt","yuv420p","-c:a","aac","-b:a","192k","-movflags","+faststart",partial], token,input:true);
            byte[] frame = new byte[checked(w*h*3)];
            byte[] upscaled = new byte[checked(frame.Length*scale*scale)];
            var videoPipe=decoder.Process.StandardOutput.BaseStream;
            int done=0;
            var timer=Stopwatch.StartNew();
            while(true) {
                int n=await videoPipe.ReadAsync(frame,token);
                if(n==0) break;
                await videoPipe.ReadExactlyAsync(frame.AsMemory(n),token);
                try {
                    await engine.Process.StandardInput.BaseStream.WriteAsync(frame,token);
                    await engine.Process.StandardOutput.BaseStream.ReadExactlyAsync(upscaled,token);
                } catch(IOException) {
                    engine.Process.StandardInput.Close();
                    await engine.Check(token);
                    throw;
                }
                await encoder.Process.StandardInput.BaseStream.WriteAsync(upscaled,token);
                done++;
                double speed=done/timer.Elapsed.TotalSeconds;
                update(duration>0?Math.Min(99,100*done/(fps*duration)):0,$"{width} × {height}   ·   {speed:F1} fps   ·   Frames: {done}");
            }
            engine.Process.StandardInput.Close();
            await engine.Check(token);
            await decoder.Check(token);
            if(done==0) throw new IOException("Could not read any video frames.");
            encoder.Process.StandardInput.Close();
            await encoder.Check(token);
            token.ThrowIfCancellationRequested();
            File.Move(partial,destination);
        } finally {
            File.Delete(partial);
        }
    }
}
