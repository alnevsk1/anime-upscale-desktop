# Anime Upscale

Upscale anime videos to 1440p or 2160p (4K UHD) on a Windows x64 PC. Video processing runs locally on your GPU using Vulkan. You need a Vulkan-compatible GPU and driver. The portable download includes the application runtime, model and video tools.

## Getting started

1. Download **AnimeUpscale-v0.1.0-beta.2-win-x64.zip** from [GitHub Releases](https://github.com/alnevsk1/anime-upscale-desktop/releases/tag/v0.1.0-beta.2).
2. Extract the entire archive and open `AnimeUpscale.exe`.
3. Drop a video into the window, choose an output resolution and click **Upscale video**. Choose a new filename for the result. The window shows processing speed and lets you cancel the export.

Anime Upscale accepts common 8-bit SDR videos, including MP4, MKV and TS files. It preserves the aspect ratio and exports an MP4 with H.264 video and AAC audio. The maximum output height is four times the input height. HDR, interlaced video, subtitle tracks and attachments are unsupported in this beta. Variable-frame-rate input is converted to a constant frame rate.

## How it works

The desktop interface uses C# and WPF. FFmpeg decodes frames to RGB24. A C++ worker loads the `realesr-animevideov3` model once per video, upscales frames through ncnn and Vulkan, and sends the results to the encoder through memory. The application renames the temporary MP4 when the export succeeds.

The worker normally processes overlapping tiles. On desktop GeForce RTX 4060 GPUs with at least 3 GiB of available GPU memory, it can process an entire 720p frame at once. In two local runs, a 473-frame clip took 74–84 seconds to export from 1280×720 to 2560×1440, compared with 112–118 seconds in beta.1. The earlier streaming build was also tested on a laptop with AMD Radeon Graphics. Export times depend on the input, GPU and CPU.

## Building from source

Use Windows x64, the .NET 10 SDK with the Windows Desktop Runtime, and Visual Studio 2022 Build Tools with the MSVC x64 compiler, Windows SDK and redistributable CRT/OpenMP libraries. The release build used .NET SDK 10.0.404 and MSVC 14.44.

| Variable | Directory |
| --- | --- |
| `$ncnn` | The `x64` directory containing `include`, `lib` and `bin` from [ncnn 20261020 for VS 2022, shared](https://github.com/Tencent/ncnn/releases/download/20261020/ncnn-20261020-windows-vs2022-shared.zip). |
| `$models` | The directory containing the `models` folder from the [Real-ESRGAN Windows archive](https://github.com/xinntao/Real-ESRGAN/releases/download/v0.2.5.0/realesrgan-ncnn-vulkan-20220424-windows.zip). Keep the ×2, ×3 and ×4 pairs of `.param` and `.bin` files. |
| `$ffmpeg` | The `bin` directory containing `ffmpeg.exe` and `ffprobe.exe` from [Gyan's FFmpeg 8.0 full Windows build](https://github.com/GyanD/codexffmpeg/releases/tag/8.0). Keep the `LICENSE` and `README.txt` files in its parent directory. |

Run these commands from the repository root in PowerShell, adjusting the dependency paths to match your installation.

```powershell
$ncnn = (Resolve-Path '.\deps\ncnn-20261020-windows-vs2022-shared\x64').Path
$models = (Resolve-Path '.\deps\realesrgan-ncnn-vulkan').Path
$ffmpeg = (Resolve-Path '.\deps\ffmpeg-8.0-full_build\bin').Path

dotnet publish Desktop/AnimeUpscale.csproj -c Release -o build/AnimeUpscale `
  "-p:NcnnSdk=$ncnn" "-p:VulkanDir=$models" "-p:FfmpegDir=$ffmpeg"
.\build\AnimeUpscale\AnimeUpscale.exe
```

By default, the project uses the standard VS 2022 Build Tools location and VC Redist version 14.44.35112. Override them with `-p:VsBuildTools=...` and `-p:VCRedistVersion=...` if needed. Installed redistributable versions are listed under `VC\Redist\MSVC` in your Visual Studio installation.

The application source code is available under the [MIT license](LICENSE). See [third-party notices](THIRD_PARTY.md) for the engine, models and video tools.
