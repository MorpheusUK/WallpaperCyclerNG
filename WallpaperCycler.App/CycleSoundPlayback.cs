using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using WallpaperCycler.Core;
using Windows.Media.Core;
using Windows.Media.Playback;
using Windows.Storage;

namespace WallpaperCycler.App;

internal static class CycleSoundPlayback
{
    public static async Task<MediaPlayer> CreatePlayerAsync(CycleSoundType sound, string? customPath)
    {
        string path = ResolveWave(sound, customPath);
        var file = await StorageFile.GetFileFromPathAsync(path);
        return new MediaPlayer { Source = MediaSource.CreateFromStorageFile(file) };
    }

    private static string ResolveWave(CycleSoundType sound, string? customPath)
    {
        if (sound == CycleSoundType.CustomWave)
            return File.Exists(customPath) ? customPath! : throw new FileNotFoundException("Choose an existing WAV file in Settings.");

        string[] candidates = sound switch
        {
            CycleSoundType.Beep => ["Windows Default.wav", "notify.wav"],
            CycleSoundType.Exclamation => ["Windows Exclamation.wav", "chimes.wav"],
            CycleSoundType.Hand => ["Windows Critical Stop.wav", "chord.wav"],
            CycleSoundType.Question => ["Windows Ding.wav", "ding.wav"],
            _ => ["Windows Background.wav", "Windows Notify.wav"]
        };
        string media = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Media");
        return candidates.Select(name => Path.Combine(media, name)).FirstOrDefault(File.Exists)
            ?? throw new FileNotFoundException("Windows could not find the selected sound file.");
    }
}
