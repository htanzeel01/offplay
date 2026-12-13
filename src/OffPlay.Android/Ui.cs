using Android.Content;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.Views;
using Android.Widget;

namespace OffPlay.Droid;

/// <summary>Colours, sizes and the few control shapes both screens use. Always dark.</summary>
internal static class Ui
{
    public static readonly Color Background = Color.ParseColor("#0E0E12");
    public static readonly Color Surface = Color.ParseColor("#1A1A21");
    public static readonly Color SurfaceHigh = Color.ParseColor("#2A2A34");
    public static readonly Color Text = Color.ParseColor("#F2F2F5");
    public static readonly Color Muted = Color.ParseColor("#A0A0AE");
    public static readonly Color Accent = Color.ParseColor("#4F8CFF");
    public static readonly Color Watched = Color.ParseColor("#4CC38A");
    public static readonly Color Scrim = Color.Argb(140, 0, 0, 0);

    public static int Dp(Context context, float dp)
        => (int)Math.Round(dp * context.Resources!.DisplayMetrics!.Density);

    public static TextView Label(Context context, string text, float sp, Color color, bool bold = false)
    {
        var label = new TextView(context) { Text = text, TextSize = sp };
        label.SetTextColor(color);
        if (bold)
            label.SetTypeface(Typeface.Create("sans-serif-medium", TypefaceStyle.Normal), TypefaceStyle.Normal);
        return label;
    }

    public static GradientDrawable Rounded(Color fill, float radiusPx)
    {
        var shape = new GradientDrawable();
        shape.SetColor(fill);
        shape.SetCornerRadius(radiusPx);
        return shape;
    }

    /// <summary>A rounded button with a text label; its label is also what screen readers and tests see.</summary>
    public static TextView Button(Context context, string text, bool primary)
    {
        var button = Label(context, text, 15, primary ? Color.White : Text, bold: true);
        button.Background = Rounded(primary ? Accent : SurfaceHigh, Dp(context, 22));
        button.SetPadding(Dp(context, 20), Dp(context, 10), Dp(context, 20), Dp(context, 10));
        button.Gravity = GravityFlags.Center;
        button.Clickable = true;
        button.Focusable = true;
        button.ContentDescription = text;
        return button;
    }

    public static string Time(double seconds)
    {
        if (double.IsNaN(seconds) || seconds < 0)
            seconds = 0;
        var time = TimeSpan.FromSeconds(Math.Floor(seconds));
        return time.TotalHours >= 1 ? time.ToString(@"h\:mm\:ss") : time.ToString(@"m\:ss");
    }

    public static FrameLayout.LayoutParams Frame(int width, int height, GravityFlags gravity)
        => new(width, height) { Gravity = gravity };

    public const int Match = ViewGroup.LayoutParams.MatchParent;
    public const int Wrap = ViewGroup.LayoutParams.WrapContent;
}

public enum Icon
{
    Play,
    Pause,
    Previous,
    Next,
    Back10,
    Forward10,
    Back,
    Settings,
    Folder,
    Video,
}

/// <summary>Player and list icons drawn as shapes, so they look the same on every phone.</summary>
public sealed class IconView : View
{
    private readonly Paint _fill = new(PaintFlags.AntiAlias) { Color = Color.White };
    private readonly Paint _stroke = new(PaintFlags.AntiAlias) { Color = Color.White };
    private readonly Paint _text = new(PaintFlags.AntiAlias) { Color = Color.White, TextAlign = Paint.Align.Center };
    private Icon _icon;

    public IconView(Context context, Icon icon, string description) : base(context)
    {
        _icon = icon;
        _stroke.SetStyle(Paint.Style.Stroke);
        _stroke.StrokeCap = Paint.Cap.Round;
        _stroke.StrokeJoin = Paint.Join.Round;
        _text.SetTypeface(Typeface.Create("sans-serif-medium", TypefaceStyle.Bold));
        ContentDescription = description;
        Clickable = true;
        Focusable = true;
        // A round ripple, so a touch shows where it landed.
        var ripple = new RippleDrawable(Android.Content.Res.ColorStateList.ValueOf(Color.Argb(70, 255, 255, 255)), null, null);
        ripple.Radius = Ui.Dp(context, 28);
        Background = ripple;
    }

    public Icon Icon
    {
        get => _icon;
        set { _icon = value; Invalidate(); }
    }

    public Color Tint
    {
        set { _fill.Color = value; _stroke.Color = value; _text.Color = value; Invalidate(); }
    }

    protected override void OnDraw(Canvas canvas)
    {
        base.OnDraw(canvas);
        float w = Width, h = Height;
        float s = Math.Min(w, h) * 0.5f;          // icon box size
        float cx = w / 2, cy = h / 2;
        float left = cx - s / 2, top = cy - s / 2;
        _stroke.StrokeWidth = s * 0.11f;

        switch (_icon)
        {
            case Icon.Play:
                canvas.DrawPath(Triangle(left + s * 0.12f, top, s * 0.9f, s, pointRight: true), _fill);
                break;
            case Icon.Pause:
                canvas.DrawRoundRect(left + s * 0.12f, top, left + s * 0.40f, top + s, s * 0.06f, s * 0.06f, _fill);
                canvas.DrawRoundRect(left + s * 0.60f, top, left + s * 0.88f, top + s, s * 0.06f, s * 0.06f, _fill);
                break;
            case Icon.Previous:
                canvas.DrawRect(left, top + s * 0.08f, left + s * 0.14f, top + s * 0.92f, _fill);
                canvas.DrawPath(Triangle(left + s * 0.18f, top + s * 0.08f, s * 0.8f, s * 0.84f, pointRight: false), _fill);
                break;
            case Icon.Next:
                canvas.DrawPath(Triangle(left, top + s * 0.08f, s * 0.8f, s * 0.84f, pointRight: true), _fill);
                canvas.DrawRect(left + s * 0.86f, top + s * 0.08f, left + s, top + s * 0.92f, _fill);
                break;
            case Icon.Back10:
            case Icon.Forward10:
                bool forward = _icon == Icon.Forward10;
                var oval = new RectF(left, top, left + s, top + s);
                canvas.DrawArc(oval, forward ? -60 : -120, forward ? 300 : -300, false, _stroke);
                // the arrow head at the arc's open end
                float ax = forward ? cx + s * 0.25f : cx - s * 0.25f, ay = top + s * 0.07f;
                var head = new Android.Graphics.Path();
                head.MoveTo(ax, ay - s * 0.16f);
                head.LineTo(ax + (forward ? s * 0.2f : -s * 0.2f), ay);
                head.LineTo(ax, ay + s * 0.16f);
                head.Close();
                canvas.DrawPath(head, _fill);
                _text.TextSize = s * 0.42f;
                canvas.DrawText("10", cx, cy + s * 0.16f, _text);
                break;
            case Icon.Back:
                var arrow = new Android.Graphics.Path();
                arrow.MoveTo(left + s * 0.55f, top + s * 0.1f);
                arrow.LineTo(left + s * 0.15f, cy);
                arrow.LineTo(left + s * 0.55f, top + s * 0.9f);
                canvas.DrawPath(arrow, _stroke);
                canvas.DrawLine(left + s * 0.18f, cy, left + s * 0.95f, cy, _stroke);
                break;
            case Icon.Settings:
                _stroke.StrokeWidth = s * 0.09f;
                float[] rows = [0.15f, 0.5f, 0.85f];
                float[] knobs = [0.65f, 0.3f, 0.75f];
                for (int i = 0; i < 3; i++)
                {
                    float y = top + s * rows[i];
                    canvas.DrawLine(left, y, left + s, y, _stroke);
                    canvas.DrawCircle(left + s * knobs[i], y, s * 0.12f, _fill);
                }
                break;
            case Icon.Folder:
                var folder = new Android.Graphics.Path();
                folder.MoveTo(left, top + s * 0.15f);
                folder.LineTo(left + s * 0.38f, top + s * 0.15f);
                folder.LineTo(left + s * 0.5f, top + s * 0.28f);
                folder.LineTo(left + s, top + s * 0.28f);
                folder.LineTo(left + s, top + s * 0.88f);
                folder.LineTo(left, top + s * 0.88f);
                folder.Close();
                canvas.DrawPath(folder, _fill);
                break;
            case Icon.Video:
                canvas.DrawRoundRect(left, top + s * 0.12f, left + s, top + s * 0.88f, s * 0.12f, s * 0.12f, _stroke);
                canvas.DrawPath(Triangle(left + s * 0.38f, top + s * 0.32f, s * 0.32f, s * 0.36f, pointRight: true), _fill);
                break;
        }
    }

    private static Android.Graphics.Path Triangle(float x, float y, float width, float height, bool pointRight)
    {
        var path = new Android.Graphics.Path();
        if (pointRight)
        {
            path.MoveTo(x, y);
            path.LineTo(x + width, y + height / 2);
            path.LineTo(x, y + height);
        }
        else
        {
            path.MoveTo(x + width, y);
            path.LineTo(x, y + height / 2);
            path.LineTo(x + width, y + height);
        }
        path.Close();
        return path;
    }
}
