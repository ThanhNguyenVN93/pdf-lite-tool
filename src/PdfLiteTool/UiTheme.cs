using Guna.UI2.WinForms;

namespace PdfLiteTool;

/// <summary>
/// Bảng màu và helper tạo control theo phong cách Fluent hiện đại.
/// </summary>
internal static class UiTheme
{
    public static bool IsDark { get; set; }

    public static readonly Color Accent = ColorTranslator.FromHtml("#2563EB");       // Royal Blue
    public static readonly Color AccentHover = ColorTranslator.FromHtml("#1D4ED8");
    public static readonly Color AccentPressed = ColorTranslator.FromHtml("#1E40AF");

    public static Color AccentSoft => IsDark ? ColorTranslator.FromHtml("#1E3A8A") : ColorTranslator.FromHtml("#EFF6FF");
    public static Color AccentBorder => IsDark ? ColorTranslator.FromHtml("#3B82F6") : ColorTranslator.FromHtml("#BFDBFE");

    public static Color DarkBar => ColorTranslator.FromHtml("#0F172A");               // Slate 900
    public static Color DarkBarMuted => ColorTranslator.FromHtml("#94A3B8");          // Slate 400
    public static Color Surface => IsDark ? ColorTranslator.FromHtml("#1E293B") : Color.White;
    public static Color SurfaceAlt => IsDark ? ColorTranslator.FromHtml("#0F172A") : ColorTranslator.FromHtml("#F8FAFC");
    public static Color TabStripBg => IsDark ? ColorTranslator.FromHtml("#162032") : ColorTranslator.FromHtml("#F1F5F9");
    public static Color CanvasBg => IsDark ? ColorTranslator.FromHtml("#0B1120") : ColorTranslator.FromHtml("#E2E8F0");
    public static Color Border => IsDark ? ColorTranslator.FromHtml("#334155") : ColorTranslator.FromHtml("#E2E8F0");
    public static Color BorderStrong => IsDark ? ColorTranslator.FromHtml("#475569") : ColorTranslator.FromHtml("#CBD5E1");

    public static Color TextPrimary => IsDark ? ColorTranslator.FromHtml("#F8FAFC") : ColorTranslator.FromHtml("#0F172A");
    public static Color TextSecondary => IsDark ? ColorTranslator.FromHtml("#CBD5E1") : ColorTranslator.FromHtml("#334155");
    public static Color TextMuted => IsDark ? ColorTranslator.FromHtml("#94A3B8") : ColorTranslator.FromHtml("#64748B");

    public static Color HoverFill => IsDark ? ColorTranslator.FromHtml("#334155") : ColorTranslator.FromHtml("#F1F5F9");
    public static Color PressedFill => IsDark ? ColorTranslator.FromHtml("#475569") : ColorTranslator.FromHtml("#E2E8F0");

    public static Guna2Button CreatePrimaryButton(string text, int width = 120, int height = 34, UiIcons.IconKind? icon = null)
    {
        var btn = new Guna2Button
        {
            Text = text,
            Width = width,
            Height = height,
            BorderRadius = 7,
            FillColor = Accent,
            ForeColor = Color.White,
            Font = new Font("Segoe UI", 9f, FontStyle.Bold),
            HoverState = { FillColor = AccentHover },
            PressedColor = AccentPressed,
            Cursor = Cursors.Hand,
        };
        if (icon.HasValue)
        {
            btn.Image = UiIcons.Create(icon.Value, Color.White, 15);
            btn.ImageSize = new Size(15, 15);
            btn.ImageOffset = new Point(-4, 0);
            btn.TextOffset = new Point(2, 0);
        }
        return btn;
    }

    public static Guna2Button CreateSecondaryButton(string text, int width = 120, int height = 34, UiIcons.IconKind? icon = null)
    {
        var btn = new Guna2Button
        {
            Text = text,
            Width = width,
            Height = height,
            BorderRadius = 7,
            FillColor = Surface,
            BorderThickness = 1,
            BorderColor = BorderStrong,
            ForeColor = TextSecondary,
            Font = new Font("Segoe UI", 9f),
            HoverState = { FillColor = HoverFill, BorderColor = Accent, ForeColor = TextPrimary },
            PressedColor = PressedFill,
            Cursor = Cursors.Hand,
        };
        if (icon.HasValue)
        {
            btn.Image = UiIcons.Create(icon.Value, TextSecondary, 15);
            btn.ImageSize = new Size(15, 15);
            btn.ImageOffset = new Point(-4, 0);
            btn.TextOffset = new Point(2, 0);
        }
        return btn;
    }

    public static void StyleDialog(Form dlg)
    {
        dlg.Icon ??= UiIcons.GetAppIcon();
        dlg.BackColor = Surface;
        dlg.ForeColor = TextPrimary;
        dlg.Font = new Font("Segoe UI", 9f);
        StyleChildControls(dlg, dlg.AcceptButton as Button);
    }

    private static void StyleChildControls(Control parent, Button? acceptBtn)
    {
        foreach (Control c in parent.Controls)
        {
            switch (c)
            {
                case Button btn:
                    StyleWinButton(btn, primary: btn == acceptBtn || btn.DialogResult == DialogResult.OK);
                    break;
                case TextBox tb:
                    tb.BackColor = SurfaceAlt;
                    tb.ForeColor = TextPrimary;
                    tb.BorderStyle = BorderStyle.FixedSingle;
                    break;
                case NumericUpDown num:
                    num.BackColor = SurfaceAlt;
                    num.ForeColor = TextPrimary;
                    break;
                case ListBox lb:
                    lb.BackColor = SurfaceAlt;
                    lb.ForeColor = TextPrimary;
                    break;
                case Label lbl when lbl.ForeColor == SystemColors.ControlText || lbl.ForeColor == Color.Black:
                    lbl.ForeColor = TextPrimary;
                    break;
            }
            if (c.HasChildren) StyleChildControls(c, acceptBtn);
        }
    }

    public static void StyleWinButton(Button btn, bool primary = false)
    {
        btn.FlatStyle = FlatStyle.Flat;
        btn.Cursor = Cursors.Hand;
        btn.Font = new Font("Segoe UI", 9f, primary ? FontStyle.Bold : FontStyle.Regular);
        if (primary)
        {
            btn.BackColor = Accent;
            btn.ForeColor = Color.White;
            btn.FlatAppearance.BorderSize = 0;
            btn.FlatAppearance.MouseOverBackColor = AccentHover;
            btn.FlatAppearance.MouseDownBackColor = AccentPressed;
        }
        else
        {
            btn.BackColor = SurfaceAlt;
            btn.ForeColor = TextSecondary;
            btn.FlatAppearance.BorderColor = BorderStrong;
            btn.FlatAppearance.BorderSize = 1;
            btn.FlatAppearance.MouseOverBackColor = HoverFill;
            btn.FlatAppearance.MouseDownBackColor = PressedFill;
        }
        if (btn.Height < 30) btn.Height = 32;
    }
}
