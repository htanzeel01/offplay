using Avalonia.Interactivity;
using Avalonia.Threading;

namespace OffPlay.Shell.Views;

/// <summary>Phase-2 cards: the Skip intro / credits button and the "skipped — Undo" toast.</summary>
public partial class OverlayWindow
{
    private Action? _skipAction;
    private Action? _undoAction;
    private DispatcherTimer? _toastTimer;

    public void ShowSkipButton(string label, Action onSkip)
    {
        _skipAction = onSkip;
        SkipButton.Content = label;
        SkipButtonCard.IsVisible = true;
        FitSettingsCard();
    }

    public void HideSkipButton()
    {
        SkipButtonCard.IsVisible = false;
        _skipAction = null;
        FitSettingsCard();
    }

    /// <summary>The label of the toast button that takes back an auto-skip; <see cref="PressUndo"/> answers only to it.</summary>
    public const string UndoLabel = "Undo";

    public void ShowToast(string title, string buttonLabel, Action onButton, double seconds = 8)
    {
        _undoAction = onButton;
        UndoButton.Content = buttonLabel;
        UndoToastTitle.Text = title;
        UndoToastCard.IsVisible = true;

        _toastTimer?.Stop();
        _toastTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(seconds) };
        _toastTimer.Tick += (_, _) => HideUndoToast();
        _toastTimer.Start();
    }

    public void HideUndoToast()
    {
        _toastTimer?.Stop();
        _toastTimer = null;
        UndoToastCard.IsVisible = false;
        _undoAction = null;
    }

    private void OnSkipClicked(object? sender, RoutedEventArgs e)
        => PressSkipButton();

    /// <summary>Presses Skip Intro / Skip Credits when it is on screen (button or keyboard). False when it is not.</summary>
    public bool PressSkipButton()
    {
        if (!SkipButtonCard.IsVisible)
            return false;

        Action? action = _skipAction;
        HideSkipButton();
        action?.Invoke();
        return true;
    }

    private void OnUndoClicked(object? sender, RoutedEventArgs e)
    {
        Action? action = _undoAction;
        HideUndoToast();
        action?.Invoke();
    }

    /// <summary>Takes back the skip while its "skipped — Undo" toast is up (keyboard). False for any other toast, or none.</summary>
    public bool PressUndo()
    {
        if (!UndoToastCard.IsVisible || UndoButton.Content as string != UndoLabel)
            return false;

        Action? action = _undoAction;
        HideUndoToast();
        action?.Invoke();
        return true;
    }
}
