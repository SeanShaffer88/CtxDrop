namespace CtxDrop.Core;

/// <summary>Locate-only offline engines. A configured file or endpoint is not proof that the engine is operational.</summary>
public static class OptionalEngineCatalog
{
    public static PackDependency Whisper { get; } = new("whisper", "whisper.cpp (local model required)", false, 0, null, null, null, "whisper-cli.exe");
    public static PackDependency UmiOcr { get; } = new("umi-ocr", "Umi-OCR (configured loopback HTTP service)", false, 0, null, null, null, "Umi-OCR.exe");
    public static PackDependency MinerU { get; } = new("mineru", "MinerU 4 (local model directory required)", false, 0, null, null, null, "mineru-kit.exe");
    public static PackDependency RealEsrgan { get; } = new("realesrgan", "Real-ESRGAN (local model directory required)", false, 0, null, null, null, "realesrgan-ncnn-vulkan.exe");
    public static PackDependency LanguageTool { get; } = new("languagetool", "LanguageTool command-line JAR (Java required)", false, 0, null, null, null, "languagetool-commandline.jar");
    public static PackDependency Demucs { get; } = new("demucs", "Demucs (local model repository required)", false, 0, null, null, null, "demucs.exe");
    public static PackDependency BackgroundRemoval { get; } = new("background-removal", "CtxDrop optional background removal module (model required)", false, 0, null, null, null, "CtxDrop.BackgroundRemoval.exe");
    public static IReadOnlyList<PackDependency> All { get; } = [Whisper, UmiOcr, MinerU, RealEsrgan, LanguageTool, Demucs, BackgroundRemoval];
}
