namespace CtxDrop.Core;

public static partial class ActionRegistry
{
    static void AddImageUtilities(List<DropAction> actions)
    {
        void Filter(string id, string title, string operation, ParamDef[]? parameters = null) =>
            actions.Add(Image(id, title, "PNG copy · needs FFmpeg", (c, ct) => Handlers.FilterImage(c, ct, operation),
                ps: parameters, ffmpeg: Always, planned: (i, _) => PlannedName.FromSuffix(i, "_" + operation, ".png")));
        Filter("image.crop.aspect", "Crop to an aspect ratio…", "crop",
            [new("aspect", "Aspect ratio", ParamKind.Choice, "16:9", Choices: ["16:9", "9:16", "4:3", "1:1"])]);
        Filter("image.rotate180", "Rotate 180°", "rotate180");
        Filter("image.flip.vertical", "Flip vertically", "vertical");
        Filter("image.sepia", "Sepia", "sepia");
        Filter("image.blur", "Blur…", "blur", [new("blur_strength", "Blur strength", ParamKind.Number, "2", .1, 20)]);
        Filter("image.sharpen", "Sharpen…", "sharpen", [new("sharpen_strength", "Sharpen strength", ParamKind.Number, "1", .1, 3)]);
        Filter("image.adjust", "Adjust colors…", "adjust",
            [new("brightness", "Brightness", ParamKind.Number, "0", -1, 1), new("contrast", "Contrast", ParamKind.Number, "1", 0, 3),
             new("saturation", "Saturation", ParamKind.Number, "1", 0, 3)]);
        actions.Add(Image("image.logo", "Add a logo watermark…", "PNG copy · needs FFmpeg", Handlers.LogoImage,
            ps: [new("logo", "Local logo image path", ParamKind.Text, "", Optional: true),
                 new("logo_percent", "Logo size percent", ParamKind.Int, "20", 1, 50),
                 new("logo_opacity", "Logo opacity", ParamKind.Number, "0.65", .05, 1)],
            ffmpeg: Always, planned: (i, p) => PStr(p, "logo").Length == 0 ? null : PlannedName.FromSuffix(i, "_logo", ".png")));
        actions.Add(Image("image.colors", "Read main colors…", "Hex colors from a 64×64 sample · needs FFmpeg", Handlers.ImagePalette,
            ps: [new("palette_colors", "Number of main colors", ParamKind.Int, "8", 1, 16)], ffmpeg: Always,
            planned: (i, _) => PlannedName.FromSuffix(i, "_colors", ".json")));
        actions.Add(Image("image.photo", "Read photo details", "Camera, lens and date only · no location", Handlers.ImagePhotoFacts,
            ffmpeg: _ => ImageOps.RequiresExternalCodec, planned: (i, _) => PlannedName.FromSuffix(i, "_photo", ".json")));
        actions.Add(Image("image.code.read", "Read a QR code or barcode", "Writes text only; never opens the content", Handlers.ReadBarcode,
            ffmpeg: Always, planned: (i, _) => PlannedName.FromSuffix(i, "_code", ".txt")));
        actions.Add(new DropAction
        {
            Id = "text.code.make", Title = "Make a QR code or barcode…", Detail = "Text file to PNG · needs FFmpeg", Section = Sections.Text,
            Run = Handlers.MakeBarcode, Accepts = i => Usable(i) && i.Kind == FileKind.Text, NeedsFfmpeg = Always,
            Params = [new("code_format", "Code format", ParamKind.Choice, "qr", Choices: ["qr", "code128", "ean13"], ChoiceLabels: ["QR code", "Code 128", "EAN-13"]),
                new("code_size", "Code image width", ParamKind.Int, "512", 128, 2048)],
            PlannedOutput = (i, _) => PlannedName.FromSuffix(i, "_code", ".png"),
        });
    }
}
