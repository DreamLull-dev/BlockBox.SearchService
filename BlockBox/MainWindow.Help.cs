using BlockBox.Helpers;
using BlockBox.Services;
using Microsoft.UI.Xaml;

namespace BlockBox
{
    /// <summary>标题栏“帮助”菜单：反馈、检查更新（与设置页“关于我们”共用同一套流程）。</summary>
    public sealed partial class MainWindow
    {
        private async void MenuFeedback_Click(object sender, RoutedEventArgs e)
            => await UpdatePromptService.ShowFeedbackAsync(this);

        private async void MenuCheckUpdates_Click(object sender, RoutedEventArgs e)
            => await UpdatePromptService.CheckAsync(this);

        internal void ShowUpdateAvailableNotice(string version)
        {
            if (!DispatcherQueue.HasThreadAccess)
            {
                DispatcherQueue.TryEnqueue(() => ShowUpdateAvailableNotice(version));
                return;
            }
            if (UpdateAvailableNotice == null || UpdateAvailableNoticeText == null) return;
            UpdateAvailableNoticeText.Text = string.IsNullOrWhiteSpace(version)
                ? LanguageService.Translate("发现新版本，点击查看详情。")
                : LanguageService.TranslateFormat("发现新版本 {version}，点击查看详情。",
                    ("{version}", version));
            UpdateAvailableNotice.Visibility = Visibility.Visible;
        }

        private void UpdateAvailableNoticeClose_Click(object sender, RoutedEventArgs e)
            => UpdateAvailableNotice.Visibility = Visibility.Collapsed;

        private async void UpdateAvailableNoticeView_Click(object sender, RoutedEventArgs e)
        {
            UpdateAvailableNotice.Visibility = Visibility.Collapsed;
            await UpdatePromptService.ShowUpdateInstallPromptAsync(this);
        }
    }
}
