using System.Windows;

namespace SoulsTracker.Desktop;

public partial class MainWindow
{
    private async void BrowseSilksong_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is DesktopTrackerViewModel vm && chooseSaveDirectory("Choose Silksong game folder", vm.SilksongGameDirectory) is { } directory)
            await vm.ChooseSilksongDirectoryAsync(directory);
    }

    private async void RefreshSilksong_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is DesktopTrackerViewModel vm) await vm.DiscoverSilksongAsync();
    }

    private async void InstallSilksong_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is DesktopTrackerViewModel vm && System.Windows.MessageBox.Show(this,
            "Install death tracking in the selected Silksong folder? Close Silksong first. SoulsTracker installs the required loader if it is missing and leaves existing mods in place.",
            "Install Death Tracking", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
            await vm.ChangeSilksongSetupAsync(true);
    }

    private async void RemoveSilksong_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is DesktopTrackerViewModel vm && System.Windows.MessageBox.Show(this,
            "Remove the SoulsTracker plugin? Saved totals, BepInEx, and other mods will remain.",
            "Uninstall Death Tracking", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
            await vm.ChangeSilksongSetupAsync(false);
    }

    private async void IncrementSilksong_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is DesktopTrackerViewModel vm) await vm.AdjustSilksongAsync(true);
    }

    private async void DecrementSilksong_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is DesktopTrackerViewModel vm) await vm.AdjustSilksongAsync(false);
    }
}
