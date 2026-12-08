using CtxDrop.Core;

namespace CtxDrop.SamplePack;

/// <summary>
/// The smallest useful pack: one FFmpeg row that remuxes any video to MP4 without
/// re-encoding. Everything a pack can do is visible here - declare a pack identity,
/// then return external-CLI descriptors. The loader forces every row's PackId to
/// "sample", validates the rows, and rejects anything that is not an external-CLI row.
/// </summary>
public sealed class SamplePack : ICtxDropPack
{
    public CtxDropPack Info { get; } = new(
        Id: "sample",
        DisplayName: "Sample pack",
        Sections: [Sections.Video],
        Dependencies: [ToolCatalog.Ffmpeg]);

    public IEnumerable<ActionDescriptor> Actions
    {
        get
        {
            yield return new ActionDescriptor(
                Id: "sample.remux.mp4",
                DisplayName: "Remux to MP4 (Sample pack)",
                Category: Sections.Video,
                PackId: "sample",
                InputExtensions: [".mkv", ".webm", ".mov", ".avi", ".wmv", ".flv", ".mpg", ".mpeg", ".m2ts", ".mts"],
                Requires: Capability.Ffmpeg,
                Kind: ActionKind.ExternalCli,
                Argv: ["-i", "{in}", "-c", "copy", "{out}"],
                OutputExtension: "mp4",
                Subcategory: "Convert");
        }
    }
}
