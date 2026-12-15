using System.Drawing.Drawing2D;
using System.ComponentModel;

namespace CtxDrop.UI;

internal sealed partial class SettingsForm
{
    sealed class SettingsNavigationList : ListBox
    {
        static readonly string[] Glyphs = ["\uE790", "\uE7C3", "\uE765", "\uE90F", "\uE8A5", "\uE895"];
        Font? _iconFont;
        bool _remeasuring;
        Theme.Palette _palette = Theme.CurrentPalette;
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        internal Theme.Palette Palette { set { _palette = value; Invalidate(); } }
        internal SettingsNavigationList()
        { DrawMode = DrawMode.OwnerDrawVariable; IntegralHeight = false; BorderStyle = BorderStyle.None; }
        int Scale(int value) => Math.Max(1, value * DeviceDpi / 96);
        bool Compact => ClientSize.Width < Scale(160);
        protected override void OnMeasureItem(MeasureItemEventArgs e)
        {
            if (e.Index < 0 || e.Index >= Items.Count) return;
            int width = NavigationTextWidth(ClientSize.Width);
            int textHeight = TextRenderer.MeasureText(Items[e.Index]?.ToString() ?? "", Font,
                new Size(width, int.MaxValue), TextFormatFlags.WordBreak | TextFormatFlags.NoPadding).Height;
            e.ItemHeight = Math.Max(Scale(42), Math.Max(textHeight + Scale(12), Scale(Compact ? 28 : 34)));
            e.ItemWidth = ClientSize.Width;
            base.OnMeasureItem(e);
        }
        protected override void OnDrawItem(DrawItemEventArgs e)
        {
            if (e.Index < 0 || e.Index >= Items.Count) return;
            bool selected = (e.State & DrawItemState.Selected) != 0;
            bool contrast = SystemInformation.HighContrast;
            var background = contrast ? SystemColors.Window : Theme.RgbOf(_palette.Surface);
            var accent = contrast ? SystemColors.Highlight : Theme.AccentFor(_palette);
            var foreground = contrast ? (selected ? SystemColors.HighlightText : SystemColors.WindowText)
                : selected ? Theme.OnAccentFor(_palette) : Theme.RgbOf(_palette.Text);
            using (var brush = new SolidBrush(background)) e.Graphics.FillRectangle(brush, e.Bounds);
            if (selected)
            {
                using var brush = new SolidBrush(accent);
                if (contrast) e.Graphics.FillRectangle(brush, e.Bounds);
                else
                {
                    int arrow = Scale(10); var r = e.Bounds;
                    using var path = new GraphicsPath();
                    path.AddPolygon(new Point[] { new(r.Left, r.Top), new(r.Right - arrow, r.Top), new(r.Right, r.Top + r.Height / 2),
                        new(r.Right - arrow, r.Bottom), new(r.Left, r.Bottom) });
                    e.Graphics.FillPath(brush, path);
                }
            }
            int iconSize = Scale(Compact ? 16 : 22), left = Scale(8);
            _iconFont ??= new Font(Theme.IconFont, iconSize, GraphicsUnit.Pixel);
            TextRenderer.DrawText(e.Graphics, Glyphs[e.Index % Glyphs.Length], _iconFont,
                new Rectangle(e.Bounds.Left + left, e.Bounds.Top, iconSize + Scale(2), e.Bounds.Height), foreground,
                TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPadding);
            var text = new Rectangle(e.Bounds.Left + left + iconSize + Scale(8), e.Bounds.Top + Scale(6),
                NavigationTextWidth(e.Bounds.Width), Math.Max(1, e.Bounds.Height - Scale(12)));
            TextRenderer.DrawText(e.Graphics, Items[e.Index]?.ToString() ?? "", Font, text, foreground,
                TextFormatFlags.WordBreak | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            if ((e.State & DrawItemState.Focus) != 0)
                ControlPaint.DrawFocusRectangle(e.Graphics, Rectangle.Inflate(e.Bounds, -Scale(3), -Scale(3)), foreground, selected ? accent : background);
        }
        int NavigationTextWidth(int width) => Math.Max(1, width - Scale(8) - Scale(Compact ? 16 : 22) - Scale(24));
        void Remeasure()
        {
            _iconFont?.Dispose(); _iconFont = null;
            if (!IsHandleCreated || _remeasuring) return;
            _remeasuring = true;
            try { RefreshItems(); Invalidate(); }
            finally { _remeasuring = false; }
        }
        protected override void OnSizeChanged(EventArgs e) { base.OnSizeChanged(e); Remeasure(); }
        protected override void OnSelectedIndexChanged(EventArgs e) { if (!_remeasuring) base.OnSelectedIndexChanged(e); }
        protected override void OnFontChanged(EventArgs e) { base.OnFontChanged(e); Remeasure(); }
        protected override void OnDpiChangedAfterParent(EventArgs e) { base.OnDpiChangedAfterParent(e); Remeasure(); }
        protected override void Dispose(bool disposing) { if (disposing) _iconFont?.Dispose(); base.Dispose(disposing); }
    }

    sealed class SettingsCard : FlowLayoutPanel
    {
        readonly string _title;
        Font? _titleFont;
        bool _decorated = true, _compact;
        int _headingHeight;
        Theme.Palette _palette = Theme.CurrentPalette;
        internal SettingsCard(string title) { _title = PlainItem(title); RefreshInsets(); }
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        internal Theme.Palette Palette { set { _palette = value; Invalidate(); } }
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        internal bool Decorated { get => _decorated; set { if (_decorated == value) return; _decorated = value; RefreshInsets(); } }
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        internal bool Compact { set { if (_compact == value) return; _compact = value; RefreshInsets(); } }
        internal void RefreshInsets(int measuredWidth = 0)
        {
            if (!_decorated) { if (Padding != Padding.Empty) Padding = Padding.Empty; Invalidate(); return; }
            int edge = (_compact ? 8 : 12) * DeviceDpi / 96;
            int width = measuredWidth > 0 ? measuredWidth : MaximumSize.Width > 0 ? MaximumSize.Width : Width;
            _titleFont ??= new Font(Font, FontStyle.Bold);
            _headingHeight = TextRenderer.MeasureText(_title, _titleFont, new Size(Math.Max(1, width - edge * 2), int.MaxValue),
                TextFormatFlags.WordBreak | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix).Height;
            var padding = new Padding(edge, edge + _headingHeight + 4 * DeviceDpi / 96, edge, edge);
            if (Padding != padding) Padding = padding;
            AccessibleName = _title; AccessibleRole = AccessibleRole.Grouping;
            Invalidate();
        }
        public override Size GetPreferredSize(Size proposedSize) { RefreshInsets(proposedSize.Width); return base.GetPreferredSize(proposedSize); }
        protected override void OnSizeChanged(EventArgs e) { base.OnSizeChanged(e); RefreshInsets(Width); }
        protected override void OnPaintBackground(PaintEventArgs e)
        {
            if (SystemInformation.HighContrast) { using var brush = new SolidBrush(SystemColors.Window); e.Graphics.FillRectangle(brush, ClientRectangle); }
            else base.OnPaintBackground(e);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            if (!_decorated) return;
            bool contrast = SystemInformation.HighContrast;
            var border = contrast ? SystemColors.WindowText : Theme.RgbOf(_palette.Border);
            var text = contrast ? SystemColors.WindowText : Theme.RgbOf(_palette.Text);
            int stroke = Math.Max(1, DeviceDpi / 96);
            using (var pen = new Pen(border, stroke)) e.Graphics.DrawRectangle(pen, stroke / 2, stroke / 2,
                Math.Max(0, Width - stroke), Math.Max(0, Height - stroke));
            _titleFont ??= new Font(Font, FontStyle.Bold);
            TextRenderer.DrawText(e.Graphics, _title, _titleFont,
                new Rectangle(Padding.Left, (_compact ? 8 : 12) * DeviceDpi / 96, Math.Max(1, Width - Padding.Horizontal), _headingHeight),
                text, TextFormatFlags.WordBreak | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
        }
        protected override void OnFontChanged(EventArgs e)
        { base.OnFontChanged(e); _titleFont?.Dispose(); _titleFont = null; RefreshInsets(); }
        protected override void OnDpiChangedAfterParent(EventArgs e) { base.OnDpiChangedAfterParent(e); RefreshInsets(); }
        protected override void Dispose(bool disposing) { if (disposing) _titleFont?.Dispose(); base.Dispose(disposing); }
    }

    void PaintSettingsNavigation(Theme.Palette palette)
    {
        _navigation.Palette = palette;
        foreach (var group in _pages.SelectMany(page => page.Groups))
        {
            if (group.Content is SettingsCard card) card.Palette = palette;
            foreach (var part in group.Parts ?? []) if (part is SettingsCard fragment) fragment.Palette = palette;
        }
    }
}
