namespace CtxDrop.Core;

public static partial class ActionRegistry
{
    internal static bool SupportsMinerInput(InputItem item) => item.Readable && !item.CloudOnly && item.Size > 0 && item.Kind == FileKind.Document &&
        (item.Format == "pdf" || (item.Format switch
        {
            "word" => item.Ext is ".doc" or ".docx" or ".rtf" or ".odt",
            "sheet" => item.Ext is ".xls" or ".xlsx" or ".ods",
            "slides" => item.Ext is ".ppt" or ".pptx" or ".odp",
            _ => false,
        }));
    static void AddOptionalEngines(List<DropAction> actions)
    {
        void Add(string id, string title, string detail, string section, Capability capability, Func<InputItem, bool> accepts,
            Func<JobContext, CancellationToken, Task> run, string suffix, string extension, ParamDef[]? parameters = null, bool folder = false, bool ffmpeg = false,
            Func<InputItem, IReadOnlyDictionary<string, string>, PlannedName?>? planned = null)
        {
            actions.Add(new DropAction { Id = id, Title = title, Detail = detail, Section = section, RequiredCapability = capability,
                Accepts = i => i.Readable && i.Size > 0 && accepts(i), Run = run, Params = parameters ?? [], NeedsFfmpeg = _ => ffmpeg,
                PlannedOutput = planned ?? ((i, _) => folder ? PlannedName.FolderOf(i, suffix) : PlannedName.FromSuffix(i, suffix, extension)) });
        }
        Add("media.speech.subtitles", "Transcribe speech to subtitles…", "Local whisper.cpp and a model; speech stays on this computer", Sections.Audio, Capability.Whisper,
            i => i.Kind is FileKind.Audio or FileKind.Video, Handlers.SpeechSubtitles, "_speech", ".srt",
            [new("model", "Local whisper model path", ParamKind.Text, ""), new("language", "Speech language", ParamKind.Text, "en"),
                new("subtitle_format", "Subtitle format", ParamKind.Choice, "srt", Choices: ["srt", "vtt"])], ffmpeg: true,
            planned: (i, p) => PlannedName.FromSuffix(i, "_speech", p.GetValueOrDefault("subtitle_format") == "vtt" ? ".vtt" : ".srt"));
        Add(LocalWhisper.TranscriptActionId, "Transcribe speech to text.", "Save plain text with local whisper.cpp, FFmpeg, and an existing model", Sections.Audio, Capability.Whisper,
            LocalWhisper.AcceptsTranscript, Handlers.SpeechTranscript, "_transcript", ".txt",
            [new("model", "Local whisper model path", ParamKind.Text, ""), new("language", "Speech language", ParamKind.Text, "en")], ffmpeg: true);
        Add("image.ocr.umi", "Read text with local Umi-OCR", "Uses your already running loopback HTTP service", Sections.Image, Capability.UmiOcr,
            i => i.Kind == FileKind.Image, Handlers.UmiOcr, "_umi_ocr", ".txt");
        Add("text.grammar.local", "Check grammar with local LanguageTool…", "JSON suggestions; does not change the source", Sections.Text, Capability.LanguageTool,
            i => i.Kind == FileKind.Text, Handlers.GrammarReport, "_grammar", ".json",
            [new("grammar_language", "Grammar language", ParamKind.Text, "en-US")]);
        Add("image.upscale.local", "Upscale with local Real-ESRGAN…", "Explicit local model files; output limited to 20 million pixels", Sections.Image, Capability.RealEsrgan,
            i => i.Kind == FileKind.Image, Handlers.UpscaleLocal, "_upscaled", ".png",
            [new("esrgan_models", "Real-ESRGAN model directory", ParamKind.Text, ""), new("esrgan_model", "Real-ESRGAN model name", ParamKind.Text, "realesrgan-x4plus"),
                new("upscale", "Upscale factor", ParamKind.Choice, "4", Choices: ["2", "3", "4"])], ffmpeg: true);
        Add("image.background.local", "Remove background with a local model…", "Separate ONNX module; explicit model path and SHA-256", Sections.Image, Capability.BackgroundRemoval,
            i => i.Kind == FileKind.Image, Handlers.RemoveBackgroundLocal, "_transparent", ".png",
            [new("onnx_model", "Local U2-Net ONNX model", ParamKind.Text, ""), new("onnx_sha256", "Expected model SHA-256", ParamKind.Text, "")], ffmpeg: true);
        Add("doc.layout.local", "Read layout with local MinerU…", "MinerU 4 basic tier, local models only; saves a folder", Sections.Document, Capability.MinerU,
            SupportsMinerInput, Handlers.MinerLayoutLocal, "_layout", "",
            [new("mineru_models", "MinerU local model directory", ParamKind.Text, ""),
                new("mineru_tier", "Local parsing tier", ParamKind.Choice, "basic", Choices: ["basic", "flash"],
                    ChoiceLabels: ["Basic layout (local models)", "Flash native text (lower detail)"])], folder: true);
        Add("audio.stems.local", "Separate stems with local Demucs…", "CPU operation with an explicit local model repository", Sections.Audio, Capability.Demucs,
            i => i.Kind == FileKind.Audio, Handlers.SeparateStemsLocal, "_stems", "",
            [new("demucs_repo", "Demucs local model repository", ParamKind.Text, ""), new("demucs_model", "Demucs local model name", ParamKind.Text, ""),
                new("demucs_sha256", "Expected Demucs model SHA-256", ParamKind.Text, ""),
                new("trust_demucs_model", "I trust this local model to run code", ParamKind.Bool, "false")], folder: true, ffmpeg: true);
    }
}
