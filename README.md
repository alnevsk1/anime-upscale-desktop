# Anime Upscale

Приложение для Windows x64, которое увеличивает разрешение аниме до 1440p или 2160p (4K UHD). Видео обрабатывается локально на видеокарте через Vulkan. Для запуска нужны совместимая видеокарта и драйвер. Python, CUDA и .NET SDK устанавливать не требуется.

## Запуск

1. Скачайте **AnimeUpscale-v0.1.0-beta.1-win-x64.zip** из [GitHub Releases](https://github.com/alnevsk1/anime-upscale-desktop/releases/tag/v0.1.0-beta.1).
2. Распакуйте архив целиком и запустите `AnimeUpscale.exe`.
3. Перетащите видео в окно, выберите разрешение и нажмите **Улучшить видео**. Укажите новое имя файла. Можно наблюдать за скоростью и отменить обработку.

Пропорции кадра сохраняются. Результат записывается в MP4 с видео H.264 и аудиодорожками AAC. На вход подходят обычные 8-битные SDR-видео, в том числе в MP4, MKV и TS. Максимальное увеличение по высоте — ×4. HDR, чересстрочное видео, дорожки субтитров и вложения в этой бете не поддерживаются. Видео с переменной частотой кадров приводится к постоянной частоте.

## Обработка

Интерфейс написан на C# и WPF. FFmpeg декодирует кадры в RGB24. Отдельный C++-процесс загружает модель `realesr-animevideov3` один раз, обрабатывает перекрывающиеся участки кадра через ncnn/Vulkan и передаёт результат кодировщику через память. Временный MP4 переименовывается после успешного экспорта.

На RTX 4060 тестовый фрагмент 1280×720 длительностью 20 секунд (473 кадра) был экспортирован в 2560×1440 за 126 секунд. Потоковый билд также был опробован пользователем на ноутбуке с AMD Radeon Graphics. Скорость зависит от видео, GPU и CPU.

## Сборка из исходников

Понадобятся Windows x64, .NET 10 SDK с Windows Desktop Runtime и Visual Studio 2022 Build Tools с MSVC x64, Windows SDK и распространяемыми библиотеками CRT/OpenMP. Для проверенной сборки использовались SDK 10.0.404 и MSVC 14.44.

Подготовьте три каталога:

| Переменная | Содержимое |
| --- | --- |
| `$ncnn` | Каталог `x64` с `include`, `lib` и `bin` из [ncnn 20261020 для VS 2022, shared](https://github.com/Tencent/ncnn/releases/download/20261020/ncnn-20261020-windows-vs2022-shared.zip). |
| `$models` | Каталог, содержащий папку `models` из [архива Real-ESRGAN для Windows](https://github.com/xinntao/Real-ESRGAN/releases/download/v0.2.5.0/realesrgan-ncnn-vulkan-20220424-windows.zip). Нужны пары `.param` и `.bin` для ×2, ×3 и ×4. |
| `$ffmpeg` | Папка `bin` из [FFmpeg для Windows от Gyan](https://github.com/GyanD/codexffmpeg/releases/tag/8.0) с `ffmpeg.exe` и `ffprobe.exe`. Для беты использовался 8.0 full build. Сохраните соседние файлы LICENSE и README.txt. |

Пример для PowerShell из корня репозитория. Подставьте свои пути:

```powershell
$ncnn = (Resolve-Path '.\deps\ncnn-20261020-windows-vs2022-shared\x64').Path
$models = (Resolve-Path '.\deps\realesrgan-ncnn-vulkan').Path
$ffmpeg = (Resolve-Path '.\deps\ffmpeg-8.0-full_build\bin').Path

dotnet publish Desktop/AnimeUpscale.csproj -c Release -o build/AnimeUpscale `
  "-p:NcnnSdk=$ncnn" "-p:VulkanDir=$models" "-p:FfmpegDir=$ffmpeg"
.\build\AnimeUpscale\AnimeUpscale.exe
```

По умолчанию проект ищет VS 2022 Build Tools в стандартном каталоге и VC Redist версии 14.44.35112. Если они отличаются, передайте `-p:VsBuildTools=...` и `-p:VCRedistVersion=...`. Версию redist можно посмотреть в `VC\Redist\MSVC` внутри установки Visual Studio.

Исходный код приложения распространяется по [MIT](LICENSE). Условия распространения движка, моделей и видеокомпонентов перечислены в [THIRD_PARTY.md](THIRD_PARTY.md).
