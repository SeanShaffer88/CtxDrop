namespace CtxDrop.Core;

public static partial class ActionRegistry
{
    static ParamDef[] LoudnessParams() => [new("loudness", "Integrated loudness (LUFS)", ParamKind.Choice, "-16", Choices: ["-14", "-16", "-23"])];
    static void AddMediaUtilities(List<DropAction> actions)
    {
        actions.Add(Audio("audio.speech", "Prepare audio for speech tools", "16 kHz mono PCM WAV", Handlers.SpeechAudio,
            planned: (i, _) => PlannedName.FromSuffix(i, "_speech", ".wav")));
        actions.Add(Video("video.crop.aspect", "Crop video to an aspect ratio…", "Centered crop · MP4 copy", (c, ct) => Handlers.FilterVideo(c, ct, "crop"),
            [new("video_aspect", "Video aspect ratio", ParamKind.Choice, "9:16", Choices: ["9:16", "1:1"])], planned: (i, _) => PlannedName.FromSuffix(i, "_crop", ".mp4")));
        actions.Add(Video("video.flip", "Flip video…", "MP4 copy", (c, ct) => Handlers.FilterVideo(c, ct, "flip"),
            [new("video_flip", "Flip direction", ParamKind.Choice, "horizontal", Choices: ["horizontal", "vertical"], ChoiceLabels: ["Horizontal", "Vertical"])],
            planned: (i, _) => PlannedName.FromSuffix(i, "_flip", ".mp4")));
        actions.Add(Video("video.subtitles.burn", "Burn subtitles into video…", "Local UTF-8 SRT · MP4 copy", Handlers.BurnVideoSubtitles,
            [new("subtitle_file", "Local SRT subtitle file", ParamKind.Text, "", Optional: true)], planned: (i, p) => PStr(p, "subtitle_file").Length == 0 ? null : PlannedName.FromSuffix(i, "_subtitled", ".mp4")));
        actions.Add(Video("video.logo", "Add a logo to video…", "Local image · MP4 copy", Handlers.LogoVideo,
            [new("logo", "Local logo image path", ParamKind.Text, "", Optional: true), new("logo_percent", "Logo size percent", ParamKind.Int, "20", 1, 50), new("logo_opacity", "Logo opacity", ParamKind.Number, "0.65", .05, 1)],
            planned: (i, p) => PStr(p, "logo").Length == 0 ? null : PlannedName.FromSuffix(i, "_logo", ".mp4")));
        ParamDef[] Scene() => [new("scene_threshold", "Scene change threshold", ParamKind.Number, "0.3", .01, .99)];
        actions.Add(Video("video.contact", "Make a scene contact sheet…", "First 12 scene key frames · PNG", (c, ct) => Handlers.VideoScenes(c, ct, true), Scene(),
            planned: (i, _) => PlannedName.FromSuffix(i, "_contact", ".png")));
        actions.Add(Video("video.scenes", "List scene changes…", "JSON timestamps · up to 10,000 scenes", (c, ct) => Handlers.VideoScenes(c, ct, false), Scene(),
            planned: (i, _) => PlannedName.FromSuffix(i, "_scenes", ".json")));
    }
}
