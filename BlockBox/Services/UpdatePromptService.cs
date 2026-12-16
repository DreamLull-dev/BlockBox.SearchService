using BlockBox.Helpers;
using BlockBox.Views;
using Microsoft.UI.Xaml;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace BlockBox.Services
{
    /// <summary>
    /// “检查更新 / 反馈”的交互流程。标题栏的“帮助”菜单和设置页“关于我们”共用同一套弹窗，
    /// 保证两处行为、文案和按钮完全一致。
    /// </summary>
    internal static class UpdatePromptService
    {
        private static bool _updateCheckInProgress;
        private static ScanProgressWindow? _updateProgressWindow;

        internal static async Task CheckAsync(Window owner)
        {
            if (_updateCheckInProgress)
            {
                if (_updateProgressWindow is { IsClosed: false } existing)
                {
                    existing.Activate();
                    return;
                }

                // 后台检查仍在进行，只是用户关闭了进度窗：重新显示进度窗即可。
                ShowUpdateProgressWindow(owner);
                return;
            }

            _updateCheckInProgress = true;
            using var hintCts = new CancellationTokenSource();
            ScanProgressWindow progressWindow = ShowUpdateProgressWindow(owner);
            _ = ShowSlowNetworkHintsAsync(progressWindow, hintCts.Token);
            bool hadVisibleProgress = true;

            try
            {
                var checkTask = AppUpdateService.CheckAsync();
                var timeoutTask = Task.Delay(TimeSpan.FromSeconds(60));
                var completed = await Task.WhenAny(checkTask, timeoutTask);
                hadVisibleProgress = _updateProgressWindow is { IsClosed: false };
                hintCts.Cancel();

                if (completed == timeoutTask)
                {
                    AppUpdateService.InvalidatePendingCheck();
                    CloseUpdateProgressWindow();
                    await ShowUpdateTimeoutAsync(owner);
                    return;
                }

                (UpdateCheckStatus status, string? message) = await checkTask;
                CloseUpdateProgressWindow();

                switch (status)
                {
                    case UpdateCheckStatus.Available:
                        if (hadVisibleProgress)
                            await InstallAsync(owner);
                        else
                            ShowAvailableUpdateNotice(owner);
                        break;
                    case UpdateCheckStatus.UpToDate:
                        if (hadVisibleProgress)
                            await ShowInfoAsync(owner, "检查更新",
                                LanguageService.TranslateFormat("当前版本 {version}，已是最新版本。",
                                    ("{version}", AppUpdateService.VersionText)));
                        break;
                    case UpdateCheckStatus.NotPackaged:
                        if (hadVisibleProgress)
                            await ShowStoreInfoAsync(owner);
                        break;
                    default:
                        if (hadVisibleProgress)
                            await ShowInfoAsync(owner, "检查更新",
                                LanguageService.TranslateFormat("更新检查失败：{message}", ("{message}", message ?? "")));
                        break;
                }
            }
            catch (Exception ex)
            {
                CloseUpdateProgressWindow();
                if (hadVisibleProgress)
                    await ShowInfoAsync(owner, "检查更新",
                        LanguageService.TranslateFormat("更新检查失败：{message}", ("{message}", ex.Message)));
            }
            finally
            {
                hintCts.Cancel();
                CloseUpdateProgressWindow();
                _updateCheckInProgress = false;
            }
        }

        private static ScanProgressWindow ShowUpdateProgressWindow(Window owner)
        {
            if (_updateProgressWindow is { IsClosed: false } existing)
            {
                existing.Activate();
                return existing;
            }

            var window = new ScanProgressWindow(
                "检查更新",
                "正在检查更新，请等待...",
                "检查完成，正在关闭...");
            _updateProgressWindow = window;
            ModalWindowHelper.SetOwner(owner, window);
            window.Closed += (_, _) =>
            {
                // 用户关闭进度窗不取消后台检查；检测到更新时改走左下角消息提示。
                if (ReferenceEquals(_updateProgressWindow, window))
                    _updateProgressWindow = null;
            };
            window.Activate();
            return window;
        }

        private static void CloseUpdateProgressWindow()
        {
            var window = _updateProgressWindow;
            _updateProgressWindow = null;
            if (window is { IsClosed: false })
                window.CloseIfOpen();
        }

        private static async Task ShowSlowNetworkHintsAsync(ScanProgressWindow window, CancellationToken token)
        {
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(6), token);
                window.SetStatus("网络环境不太理想，正在努力连接 Microsoft Store 检查更新...");
                await Task.Delay(TimeSpan.FromSeconds(9), token);
                window.SetStatus("网络访问应用商店可能较慢，仍在检测新版本，请稍候...");
                await Task.Delay(TimeSpan.FromSeconds(15), token);
                window.SetStatus("仍在努力检测，请稍等；也可以稍后重试。");
            }
            catch (OperationCanceledException)
            {
            }
        }

        private static void ShowAvailableUpdateNotice(Window owner)
        {
            string version = AppUpdateService.PendingVersionText ?? "";
            var main = owner as MainWindow ?? App.MainWindow as MainWindow;
            main?.ShowUpdateAvailableNotice(version);
        }

        private static async Task ShowUpdateTimeoutAsync(Window owner)
        {
            bool hasStore = !string.IsNullOrWhiteSpace(SupportInfo.StoreProductId);
            var dialog = new ConfirmationWindow("检查更新",
                LanguageService.Translate("检查更新超时，当前网络连接 Microsoft Store 较慢或不可用，请稍后重试。或手动打开Microsoft Store检测更新"),
                hasStore ? "打开 Microsoft Store" : "关闭",
                hasStore ? "关闭" : null);
            await ModalWindowHelper.ShowModalAsync(owner, dialog);
            if (hasStore && dialog.Result == 1)
                await AppUpdateService.OpenStorePageAsync();
        }

        internal static async Task ShowUpdateInstallPromptAsync(Window owner)
        {
            await InstallAsync(owner);
        }

        private static FeedbackWindow? _feedbackWindow;

        /// <summary>
        /// 反馈窗口用**非模态**方式打开：只建立所有者关系、不禁用主窗体。
        /// 这样它既能保持回收站窗口同款的整窗淡入淡出，又不会因为模态禁用主窗体
        /// 而在淡入期间出现悬停/焦点状态抖动。
        /// </summary>
        internal static Task ShowFeedbackAsync(Window owner)
        {
            if (_feedbackWindow is not null)
            {
                _feedbackWindow.Activate();
                return Task.CompletedTask;
            }

            var window = new FeedbackWindow();
            _feedbackWindow = window;
            window.Closed += (_, _) =>
            {
                if (ReferenceEquals(_feedbackWindow, window)) _feedbackWindow = null;
            };
            ModalWindowHelper.SetOwner(owner, window);
            window.Activate();
            return Task.CompletedTask;
        }

        private static async Task InstallAsync(Window owner)
        {
            string version = AppUpdateService.PendingVersionText ?? "";
            var dialog = new ConfirmationWindow("检查更新",
                LanguageService.TranslateFormat("发现新版本（{version}）。要现在更新吗？", ("{version}", version)),
                "现在更新", "稍后");
            await ModalWindowHelper.ShowModalAsync(owner, dialog);
            if (dialog.Result != 1) return;

            await ShowInfoAsync(owner, "检查更新", LanguageService.Translate("更新已开始，下载完成后会自动安装。"));
            _ = AppUpdateService.InstallAsync();
        }

        private static async Task ShowStoreInfoAsync(Window owner)
        {
            bool hasStore = !string.IsNullOrWhiteSpace(SupportInfo.StoreProductId);
            var dialog = new ConfirmationWindow("检查更新",
                LanguageService.TranslateFormat("当前版本 {version}。商店版本由 Microsoft Store 自动更新。",
                    ("{version}", AppUpdateService.VersionText)),
                hasStore ? "打开应用商店" : "关闭",
                hasStore ? "取消" : null);
            await ModalWindowHelper.ShowModalAsync(owner, dialog);
            if (hasStore && dialog.Result == 1)
                await AppUpdateService.OpenStorePageAsync();
        }

        private static async Task ShowInfoAsync(Window owner, string title, string message)
        {
            var dialog = new ConfirmationWindow(title, message, "关闭", null);
            await ModalWindowHelper.ShowModalAsync(owner, dialog);
        }
    }
}
