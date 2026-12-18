using System.Globalization;
using AudioManager = Android.Media.AudioManager;
using Stream = Android.Media.Stream;
using Android.OS;
using Android.Views;
using Android.Widget;
using OffPlay.Engine;

namespace OffPlay.Droid;

/// <summary>
/// Swipes on the picture, as phone video players do: sideways seeks (the picture follows the
/// finger, the exact place is taken when it lifts), up and down on the right half sets the
/// phone's media volume, and on the left half the screen's brightness, for this player only.
/// A swipe is told from a tap by distance, so taps and double taps keep working; swipes that
/// start at the screen's edges are left to Android's own gestures.
/// </summary>
public sealed partial class PlayerActivity
{
    private enum SwipeKind { None, Undecided, Seek, Volume, Brightness }

    /// <summary>Seconds a sideways swipe across the whole screen moves.</summary>
    private const double SwipeSeekSecondsPerWidth = 120;

    /// <summary>Share of the screen's height an up or down swipe crosses for the full range.</summary>
    private const float SwipeHeightForFullRange = 0.7f;

    private const long SwipeLiveSeekEveryMs = 120;

    private SwipeKind _swipe;
    private float _swipeStartX, _swipeStartY;
    private double _swipeFromSeconds, _swipeToSeconds;
    private int _swipeFromVolume, _swipeVolume, _swipeMaxVolume;
    private float _swipeFromBrightness, _swipeBrightness;
    private long _swipeLastSeekAt;
    private long _swipePanelUntil;
    private AudioManager? _audio;

    private LinearLayout _swipePanel = null!;
    private TextView _swipeTitle = null!;
    private TextView _swipeDetail = null!;
    private ProgressBar _swipeBar = null!;

    private void BuildSwipePanel()
    {
        _audio = (AudioManager?)GetSystemService(AudioService);

        _swipePanel = new LinearLayout(this) { Orientation = Orientation.Vertical, Visibility = ViewStates.Gone };
        _swipePanel.SetGravity(GravityFlags.CenterHorizontal);
        _swipePanel.Background = Ui.Rounded(Ui.Scrim, Ui.Dp(this, 20));
        _swipePanel.SetPadding(Ui.Dp(this, 24), Ui.Dp(this, 14), Ui.Dp(this, 24), Ui.Dp(this, 16));
        _swipeTitle = Ui.Label(this, "", 26, Ui.Text, bold: true);
        _swipeTitle.Gravity = GravityFlags.Center;
        _swipeDetail = Ui.Label(this, "", 14, Ui.Muted);
        _swipeDetail.Gravity = GravityFlags.Center;
        _swipeBar = new ProgressBar(this, null, Android.Resource.Attribute.ProgressBarStyleHorizontal) { Max = 1000 };
        _swipeBar.ProgressTintList = Android.Content.Res.ColorStateList.ValueOf(Ui.Accent);
        _swipePanel.AddView(_swipeTitle);
        _swipePanel.AddView(_swipeDetail);
        _swipePanel.AddView(_swipeBar, new LinearLayout.LayoutParams(Ui.Dp(this, 180), Ui.Dp(this, 10)) { TopMargin = Ui.Dp(this, 10) });
        _root.AddView(_swipePanel, Ui.Frame(Ui.Wrap, Ui.Wrap, GravityFlags.Center));
    }

    /// <summary>
    /// Follows one touch on the picture. True while the touch is a swipe, so the tap detector
    /// must not see it; <paramref name="began"/> is true on the event that made it one, when the
    /// tap detector is to be told to forget the touch.
    /// </summary>
    private bool TrackSwipe(MotionEvent e, out bool began)
    {
        began = false;
        switch (e.ActionMasked)
        {
            case MotionEventActions.Down:
                int edge = Ui.Dp(this, 28);
                bool nearEdge = e.GetX() < edge || e.GetX() > _root.Width - edge
                    || e.GetY() < Ui.Dp(this, 40) || e.GetY() > _root.Height - Ui.Dp(this, 40);
                _swipe = nearEdge ? SwipeKind.None : SwipeKind.Undecided;
                _swipeStartX = e.GetX();
                _swipeStartY = e.GetY();
                return false;

            case MotionEventActions.Move when _swipe == SwipeKind.Undecided:
                float dx = e.GetX() - _swipeStartX, dy = e.GetY() - _swipeStartY;
                float slop = ViewConfiguration.Get(this)!.ScaledTouchSlop * 1.5f;
                if (Math.Abs(dx) < slop && Math.Abs(dy) < slop)
                    return false;
                if (e.PointerCount > 1 || !StartSwipe(Math.Abs(dx) > Math.Abs(dy)))
                {
                    _swipe = SwipeKind.None;
                    return false;
                }

                began = true;
                FollowSwipe(e);
                return true;

            case MotionEventActions.Move when _swipe >= SwipeKind.Seek:
                FollowSwipe(e);
                return true;

            case MotionEventActions.Up or MotionEventActions.Cancel when _swipe >= SwipeKind.Seek:
                // Where the finger lifts counts: a quick flick can end well past its last move.
                if (e.ActionMasked == MotionEventActions.Up)
                    FollowSwipe(e);
                EndSwipe(cancelled: e.ActionMasked == MotionEventActions.Cancel);
                return true;

            case MotionEventActions.Up or MotionEventActions.Cancel:
                _swipe = SwipeKind.None;
                return false;

            default:
                return _swipe >= SwipeKind.Seek;
        }
    }

    private bool StartSwipe(bool sideways)
    {
        if (sideways)
        {
            if (_player is not { HasMedia: true, DurationSeconds: > 0 } player || _loading)
                return false;
            _swipe = SwipeKind.Seek;
            _swipeFromSeconds = _swipeToSeconds = player.PositionSeconds;
            _swipeLastSeekAt = 0;
        }
        else if (_swipeStartX >= _root.Width / 2f)
        {
            if (_audio is null)
                return false;
            _swipe = SwipeKind.Volume;
            _swipeMaxVolume = Math.Max(1, _audio.GetStreamMaxVolume(Stream.Music));
            _swipeFromVolume = _swipeVolume = _audio.GetStreamVolume(Stream.Music);
        }
        else
        {
            _swipe = SwipeKind.Brightness;
            _swipeFromBrightness = _swipeBrightness = CurrentBrightness();
        }

        _seekHint.Visibility = ViewStates.Gone;
        _swipePanel.Visibility = ViewStates.Visible;
        _swipePanelUntil = long.MaxValue;
        return true;
    }

    private void FollowSwipe(MotionEvent e)
    {
        float dx = e.GetX() - _swipeStartX;
        float up = (_swipeStartY - e.GetY()) / Math.Max(1f, _root.Height * SwipeHeightForFullRange);

        switch (_swipe)
        {
            case SwipeKind.Seek when _player is { HasMedia: true, DurationSeconds: > 0 } player:
                double duration = player.DurationSeconds;
                _swipeToSeconds = Math.Clamp(_swipeFromSeconds + (dx / Math.Max(1f, _root.Width) * SwipeSeekSecondsPerWidth), 0, Math.Max(0, duration - 1));
                double by = _swipeToSeconds - _swipeFromSeconds;
                ShowSwipePanel(Ui.Time(_swipeToSeconds), (by < 0 ? "− " : "+ ") + Ui.Time(Math.Abs(by)) + "  ·  " + Ui.Time(duration), _swipeToSeconds / duration);

                long now = SystemClock.UptimeMillis();
                if (now - _swipeLastSeekAt >= SwipeLiveSeekEveryMs)
                {
                    _swipeLastSeekAt = now;
                    try
                    {
                        player.SeekAbsoluteFast(_swipeToSeconds);
                    }
                    catch (MpvException)
                    {
                        // the exact seek at the end still lands
                    }
                }

                break;

            case SwipeKind.Volume when _audio is not null:
                int volume = Math.Clamp((int)Math.Round(_swipeFromVolume + (up * _swipeMaxVolume)), 0, _swipeMaxVolume);
                if (volume != _swipeVolume)
                {
                    _swipeVolume = volume;
                    _audio.SetStreamVolume(Stream.Music, volume, 0); // no system slider: the panel shows it
                }

                ShowSwipePanel(volume == 0 ? "Muted" : Percent(volume / (double)_swipeMaxVolume), "Volume", volume / (double)_swipeMaxVolume);
                break;

            case SwipeKind.Brightness:
                _swipeBrightness = Math.Clamp(_swipeFromBrightness + up, 0.01f, 1f);
                var attributes = Window!.Attributes!;
                attributes.ScreenBrightness = _swipeBrightness;
                Window.Attributes = attributes;
                ShowSwipePanel(Percent(_swipeBrightness), "Brightness", _swipeBrightness);
                break;
        }
    }

    private void EndSwipe(bool cancelled)
    {
        switch (_swipe)
        {
            case SwipeKind.Seek when cancelled:
                SeekTo(_swipeFromSeconds, "swipe cancelled");
                break;
            case SwipeKind.Seek:
                SeekTo(_swipeToSeconds, "swipe");
                AppLog.Info(string.Create(CultureInfo.InvariantCulture, $"Swipe seek: {_swipeFromSeconds:F1} -> {_swipeToSeconds:F1} s."));
                break;
            case SwipeKind.Volume:
                AppLog.Info($"Swipe volume: {_swipeFromVolume} -> {_swipeVolume} of {_swipeMaxVolume}.");
                break;
            case SwipeKind.Brightness:
                AppLog.Info(string.Create(CultureInfo.InvariantCulture, $"Swipe brightness: {_swipeFromBrightness:F2} -> {_swipeBrightness:F2}."));
                break;
        }

        _swipe = SwipeKind.None;
        _swipePanelUntil = SystemClock.UptimeMillis() + 600;
    }

    /// <summary>This window's own brightness once set, otherwise the phone's (0 to 255 in settings).</summary>
    private float CurrentBrightness()
    {
        float own = Window?.Attributes?.ScreenBrightness ?? -1;
        if (own >= 0)
            return own;
        try
        {
            return Math.Clamp(Android.Provider.Settings.System.GetInt(ContentResolver, Android.Provider.Settings.System.ScreenBrightness) / 255f, 0.01f, 1f);
        }
        catch (Android.Provider.Settings.SettingNotFoundException)
        {
            return 0.5f;
        }
    }

    private void ShowSwipePanel(string title, string detail, double fraction)
    {
        _swipeTitle.Text = title;
        _swipeDetail.Text = detail;
        _swipeBar.Progress = (int)Math.Round(Math.Clamp(fraction, 0, 1) * 1000);
    }

    private void UpdateSwipePanel()
    {
        if (_swipePanel.Visibility == ViewStates.Visible && SystemClock.UptimeMillis() > _swipePanelUntil)
            _swipePanel.Visibility = ViewStates.Gone;
    }

    /// <summary>For the state line: the media volume ("8/15") and this window's brightness (-1: the phone's own).</summary>
    private string SwipeState()
        => (_audio is null ? "-" : $"{_audio.GetStreamVolume(Stream.Music)}/{_audio.GetStreamMaxVolume(Stream.Music)}")
            + "|bright=" + (Window?.Attributes?.ScreenBrightness ?? -1).ToString("F2", CultureInfo.InvariantCulture);

    private static string Percent(double fraction) => ((int)Math.Round(fraction * 100)).ToString(CultureInfo.InvariantCulture) + "%";
}
