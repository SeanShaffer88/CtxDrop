using System.Drawing;
using System.Drawing.Drawing2D;
using CtxDrop.Core;
using CtxDrop.UI;
using Xunit;

namespace CtxDrop.Tests;

public sealed class ThemeDesignTests
{
    [Fact]
    public void Offers_six_surface_designs_with_readable_palette_text()
    {
        var ids = new[] { "skeuomorphism", "flat", "neumorphism", "material", "polymorphism", "neubrutalism" };
        Assert.Equal(ids, Theme.Names.Skip(1).Select(n => n.Id));
        var designs = new HashSet<SurfaceDesign>();
        foreach (var id in ids)
        {
            var p = Theme.For(id, highContrast: false);
            Assert.True(designs.Add(p.Design));
            var t = Theme.RgbOf(p.Text);
            Assert.True(Theme.Contrast(t, Theme.RgbOf(p.Bg)) >= 4.5, id + " background");
            Assert.True(Theme.Contrast(t, Theme.RgbOf(p.Surface)) >= 4.5, id + " surface");
            var accent = Theme.RgbOf(p.Accent!.Value);
            var ready = DropTargetForm.FaceColorsFor(DropBoxStyle.Tile, p, accent, TileState.Ready, elevated: false);
            Assert.Equal(p.Design, ready.Design);
            Assert.True(Theme.Contrast(ready.Label, ready.Fill) >= 4.5, id + " ready label");
            Assert.True(Theme.Contrast(ready.Glyph, ready.Fill) >= 3, id + " ready icon");
        }
        Assert.Equal(6, designs.Count);
        Assert.Equal("system", Theme.Names[0].Id);
    }

    [Theory]
    [InlineData("graphite", "skeuomorphism")]
    [InlineData("industrial", "skeuomorphism")]
    [InlineData("light", "flat")]
    [InlineData("dark", "material")]
    [InlineData("amoled", "polymorphism")]
    [InlineData("neon", "polymorphism")]
    [InlineData("contrast", "flat")]
    public void Old_picks_keep_their_saved_id_and_receive_a_design(string old, string picker)
    {
        var settings = new Settings { Theme = old, TileTheme = old };
        settings.Normalize();
        Assert.Equal(old, settings.Theme);
        Assert.Equal(old, settings.TileTheme);
        Assert.Equal(picker, Theme.PickerId(old));
        Assert.Equal(Theme.For(picker, false).Design, Theme.For(old, false).Design);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(1.5)]
    [InlineData(2)]
    public void Same_colors_have_six_distinct_surfaces_without_painting_outside_bounds(double scale)
    {
        var appearances = new HashSet<string>();
        foreach (var design in Enum.GetValues<SurfaceDesign>())
        {
            int size = (int)(48 * scale);
            using var bitmap = new Bitmap(size + 16, size + 16);
            using (var g = Graphics.FromImage(bitmap))
            {
                g.Clear(Color.Fuchsia);
                var rect = new Rectangle(8, 8, size, size);
                using var path = new GraphicsPath();
                path.AddRectangle(rect);
                SurfacePainter.Paint(g, path, rect, design, Color.SlateGray, Color.Black, Color.Turquoise, scale);
            }
            Assert.Equal(Color.Fuchsia.ToArgb(), bitmap.GetPixel(0, 0).ToArgb());
            using var serialized = new MemoryStream();
            bitmap.Save(serialized, System.Drawing.Imaging.ImageFormat.Png);
            Assert.True(appearances.Add(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(serialized.ToArray()))),
                "Surface did not look distinct: " + design);
        }
        Assert.Equal(6, appearances.Count);
    }
    [Fact]
    public void Labels_are_off_for_new_settings_without_resetting_saved_choices()
    {
        Assert.False(new Settings().DropTarget.ShowLabel);
        var saved = System.Text.Json.JsonSerializer.Deserialize<Settings>(
            """{"DropTarget":{"ShowLabel":true}}""")!;
        saved.Normalize();
        Assert.True(saved.DropTarget.ShowLabel);
    }

    [Fact]
    public void Idle_and_ready_labels_stay_readable_with_very_light_or_dark_custom_accents()
    {
        foreach (var (id, _) in Theme.Names.Skip(1))
        {
            var palette = Theme.For(id, highContrast: false);
            var accents = new[] { Theme.RgbOf(palette.Accent!.Value), Color.White, Color.Black, Color.Gray };
            foreach (var accent in accents)
            foreach (var state in Enum.GetValues<TileState>())
            {
                var colors = DropTargetForm.FaceColorsFor(DropBoxStyle.Tile, palette, accent, state, elevated: false);
                Assert.True(Theme.Contrast(colors.Label, colors.Fill) >= 4.5, $"{id} {state} label");
                Assert.True(Theme.Contrast(colors.Glyph, colors.Fill) >= 3, $"{id} {state} glyph");
            }
        }
    }

}
