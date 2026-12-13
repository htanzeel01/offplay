using CommunityToolkit.Mvvm.ComponentModel;

namespace OffPlay.Shell.ViewModels;

public partial class MainViewModel : ViewModelBase
{
    [ObservableProperty]
    public partial string Status { get; set; } = "Open a video to begin — OffPlay Phase 1 spike";
}
