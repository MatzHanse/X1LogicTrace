using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace X1LogicTrace.Ui
{
    /// <summary>Farben, Schriften und kleine Bausteine der Oberfläche (dunkles Design in Blautönen; „true“ bleibt grün).</summary>
    internal static class Pal
    {
        public static readonly Color Page = Color.FromArgb(0x11, 0x16, 0x1F);
        public static readonly Color CardBack = Color.FromArgb(0x19, 0x20, 0x2B);
        public static readonly Color MapBack = Color.FromArgb(0x14, 0x1A, 0x24);
        public static readonly Color MapDots = Color.FromArgb(0x25, 0x2E, 0x3C);
        public static readonly Color Border = Color.FromArgb(0x31, 0x3D, 0x4E);
        public static readonly Color Text = Color.FromArgb(0xE6, 0xEA, 0xF0);
        public static readonly Color Muted = Color.FromArgb(0x9A, 0xA6, 0xB2);
        public static readonly Color Accent = Color.FromArgb(0x2F, 0x81, 0xE0);   // Blau (Knöpfe, Auswahl, Akzente)
        public static readonly Color Value = Color.FromArgb(0x5E, 0xD3, 0xF3);    // Zahlen/Text-Werte (hell-cyan, hebt sich vom Akzent-Blau ab)
        public static readonly Color Ok = Color.FromArgb(0x9C, 0xD8, 0x5A);      // „true“ bleibt grün (Signalbedeutung wie im GPA/TIA)
        public static readonly Color Warn = Color.FromArgb(0xF0, 0x8A, 0x1E);
        public static readonly Color Bad = Color.FromArgb(0xE0, 0x4B, 0x4B);
        public static readonly Color Input = Color.FromArgb(0x1F, 0x27, 0x33);
        public static readonly Color Header = Color.FromArgb(0x1B, 0x2C, 0x44);

        public static readonly Font Font = new Font("Segoe UI", 9f);
        public static readonly Font FontBold = new Font("Segoe UI", 9f, FontStyle.Bold);
        public static readonly Font Small = new Font("Segoe UI", 8f);
        public static readonly Font Title = new Font("Segoe UI", 10f, FontStyle.Bold);
        public static readonly Font Big = new Font("Segoe UI", 15f, FontStyle.Bold);

        public static GraphicsPath Round(RectangleF r, float radius)
        {
            var p = new GraphicsPath();
            var d = Math.Max(0.1f, Math.Min(radius * 2, Math.Min(r.Width, r.Height)));
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        public static Color Mix(Color a, Color b, float t)
        {
            t = Math.Max(0, Math.Min(1, t));
            return Color.FromArgb((int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));
        }

        public static Label Caption(string text)
        {
            return new Label { Text = text, AutoSize = true, ForeColor = Muted, Font = Font, Margin = new Padding(6, 8, 2, 3) };
        }

        public static Label Hint(string text)
        {
            return new Label { Text = text, AutoSize = true, ForeColor = Muted, Font = Font, Margin = new Padding(6, 8, 6, 3) };
        }

        public static TextBox TextBox(int width)
        {
            return new TextBox { Width = width, BackColor = Input, ForeColor = Text, BorderStyle = BorderStyle.FixedSingle, Font = Font, Margin = new Padding(3, 5, 8, 3) };
        }

        public static CheckBox Check(string text, bool on)
        {
            return new CheckBox { Text = text, Checked = on, AutoSize = true, ForeColor = Text, Font = Font, Margin = new Padding(6, 7, 6, 3) };
        }

        public static FlowLayoutPanel Row(params Control[] controls)
        {
            var row = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, WrapContents = false, BackColor = Color.Transparent, Padding = new Padding(0), Margin = new Padding(0) };
            row.Controls.AddRange(controls);
            return row;
        }

        public static Panel Gap(int height)
        {
            return new Panel { Dock = DockStyle.Top, Height = height, BackColor = Color.Transparent };
        }

        public static void StyleGrid(DataGridView g)
        {
            g.BackgroundColor = CardBack;
            g.BorderStyle = BorderStyle.None;
            g.GridColor = Border;
            g.EnableHeadersVisualStyles = false;
            g.RowHeadersVisible = false;
            g.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
            g.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.None;
            g.ColumnHeadersDefaultCellStyle.BackColor = Header;
            g.ColumnHeadersDefaultCellStyle.ForeColor = Text;
            g.ColumnHeadersDefaultCellStyle.Font = FontBold;
            g.ColumnHeadersDefaultCellStyle.SelectionBackColor = Header;
            g.ColumnHeadersHeight = 26;
            g.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
            g.DefaultCellStyle.BackColor = CardBack;
            g.DefaultCellStyle.ForeColor = Text;
            g.DefaultCellStyle.Font = Font;
            g.DefaultCellStyle.SelectionBackColor = Mix(CardBack, Accent, 0.45f);
            g.DefaultCellStyle.SelectionForeColor = Color.White;
            g.AlternatingRowsDefaultCellStyle.BackColor = Mix(CardBack, Color.Black, 0.18f);
            g.RowTemplate.Height = 22;
        }
    }

    /// <summary>Flacher Knopf mit runden Ecken; <see cref="Primary"/> = hervorgehoben.</summary>
    internal sealed class FlatButton : Button
    {
        private bool _hover, _down, _primary;

        public FlatButton(string text, bool primary = false)
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Text = text;
            _primary = primary;
            AutoSize = true;
            MinimumSize = new Size(0, 28);
            Padding = new Padding(8, 0, 8, 0);
            Margin = new Padding(3, 3, 5, 3);
            Font = Pal.Font;
            Cursor = Cursors.Hand;
        }

        public bool Primary
        {
            get { return _primary; }
            set { if (_primary == value) return; _primary = value; Invalidate(); }
        }

        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); _hover = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _hover = false; _down = false; Invalidate(); }
        protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); _down = true; Invalidate(); }
        protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); _down = false; Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent != null ? Parent.BackColor : Pal.CardBack);
            Color fill, border, text;
            if (!Enabled) { fill = Pal.Input; border = Pal.Border; text = Pal.Muted; }
            else if (_primary) { fill = Pal.Accent; border = Pal.Accent; text = Color.White; }
            else { fill = Pal.Mix(Pal.CardBack, Pal.Accent, 0.18f); border = Pal.Mix(Pal.Border, Pal.Accent, 0.4f); text = Pal.Text; }
            if (Enabled && _hover) fill = Pal.Mix(fill, Color.White, 0.08f);
            if (Enabled && _down) fill = Pal.Mix(fill, Color.Black, 0.15f);
            using (var path = Pal.Round(new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f), 4))
            using (var b = new SolidBrush(fill))
            using (var p = new Pen(border))
            {
                g.FillPath(b, path);
                g.DrawPath(p, path);
            }
            TextRenderer.DrawText(g, Text, Font, ClientRectangle, text, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        }

        public override Size GetPreferredSize(Size proposedSize)
        {
            var s = TextRenderer.MeasureText(Text, Font);
            return new Size(s.Width + Padding.Horizontal + 10, Math.Max(MinimumSize.Height, s.Height + 10));
        }
    }

    /// <summary>Karte mit Überschrift (Inhalt per Dock unter der Überschrift).</summary>
    internal sealed class Card : Panel
    {
        public Card(string title)
        {
            Text = title;
            BackColor = Pal.CardBack;
            Padding = new Padding(12, 36, 12, 10);
            DoubleBuffered = true;
            SetStyle(ControlStyles.ResizeRedraw, true);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            using (var p = new Pen(Pal.Border)) e.Graphics.DrawRectangle(p, 0, 0, Width - 1, Height - 1);
            TextRenderer.DrawText(e.Graphics, Text, Pal.Title, new Point(12, 10), Pal.Text, TextFormatFlags.NoPrefix);
        }
    }
}

namespace X1LogicTrace.Ui
{
    /// <summary>Kontextmenüs im dunklen Design.</summary>
    internal sealed class DarkMenuRenderer : System.Windows.Forms.ToolStripProfessionalRenderer
    {
        public DarkMenuRenderer() : base(new Colors()) { RoundedEdges = false; }

        protected override void OnRenderItemText(System.Windows.Forms.ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = e.Item.Enabled ? Pal.Text : Pal.Muted;
            base.OnRenderItemText(e);
        }

        private sealed class Colors : System.Windows.Forms.ProfessionalColorTable
        {
            public override System.Drawing.Color ToolStripDropDownBackground { get { return Pal.CardBack; } }
            public override System.Drawing.Color ImageMarginGradientBegin { get { return Pal.CardBack; } }
            public override System.Drawing.Color ImageMarginGradientMiddle { get { return Pal.CardBack; } }
            public override System.Drawing.Color ImageMarginGradientEnd { get { return Pal.CardBack; } }
            public override System.Drawing.Color MenuBorder { get { return Pal.Border; } }
            public override System.Drawing.Color MenuItemBorder { get { return Pal.Accent; } }
            public override System.Drawing.Color MenuItemSelected { get { return Pal.Mix(Pal.CardBack, Pal.Accent, 0.35f); } }
            public override System.Drawing.Color MenuItemSelectedGradientBegin { get { return MenuItemSelected; } }
            public override System.Drawing.Color MenuItemSelectedGradientEnd { get { return MenuItemSelected; } }
            public override System.Drawing.Color SeparatorDark { get { return Pal.Border; } }
            public override System.Drawing.Color SeparatorLight { get { return Pal.Border; } }
        }
    }
}
