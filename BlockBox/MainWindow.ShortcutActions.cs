using BlockBox.Data;
using BlockBox.Helpers;
using BlockBox.Models;
using Microsoft.UI.Xaml;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace BlockBox
{
    public sealed partial class MainWindow
    {
        /// <summary>删除文件卡片前把源文件移动到应用内“回收站（备份）”。</summary>
        private static bool TryPrepareRecycleBackup(ShortcutItem shortcut,
            out string? recycleBackupPath, out string error)
        {
            recycleBackupPath = null;
            error = "";
            if (!shortcut.IsFile || string.IsNullOrWhiteSpace(shortcut.TargetPath))
                return true;
            if (!File.Exists(shortcut.TargetPath))
                return true;
            // 仍被其他分类/共享记录引用时不要移动源文件，避免破坏其他卡片。
            if (ShortcutRepository.HasOtherTargetReference(shortcut.TargetPath, shortcut.Id))
                return true;
            if (!BlockBox.Services.BackupService.TryMoveFileToRecycle(
                    shortcut.TargetPath, shortcut.Id, out string relativePath, out error))
                return false;
            recycleBackupPath = relativePath;
            return true;
        }

        private async Task<bool> MoveCategoryShortcutsToRecycleBinAsync(IReadOnlyList<ShortcutItem> shortcuts)
        {
            foreach (var shortcut in shortcuts.DistinctBy(item => item.Id))
            {
                string? recycleBackup = null;
                if (shortcut.IsFile
                    && !TryPrepareRecycleBackup(shortcut, out recycleBackup, out string error))
                {
                    await ShowMessageAsync(LanguageService.TranslateFormat(
                        "无法将文件移入回收站（备份）：{error}", ("{error}", error)));
                    return false;
                }
                RecycleBinRepository.MoveToRecycleBin(shortcut.Id, recycleBackup);
            }
            return true;
        }

        private static bool IsApplicationShellTarget(string? path)
            => !string.IsNullOrWhiteSpace(path)
               && path.StartsWith("shell:AppsFolder\\", StringComparison.OrdinalIgnoreCase);

        private static bool ShortcutTargetExists(ShortcutItem shortcut)
        {
            if (string.IsNullOrWhiteSpace(shortcut.TargetPath)) return false;
            if (IsApplicationShellTarget(shortcut.TargetPath)) return true;

            if (shortcut.IsFile)
                return File.Exists(shortcut.TargetPath) || Directory.Exists(shortcut.TargetPath);

            if (File.Exists(shortcut.TargetPath) || Directory.Exists(shortcut.TargetPath))
            {
                if (shortcut.TargetPath.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase))
                {
                    var info = BlockBox.Services.InstalledProgramScanner.ResolveShortcutInfo(shortcut.TargetPath);
                    if (info != null && !string.IsNullOrWhiteSpace(info.TargetPath)
                        && !IsApplicationShellTarget(info.TargetPath)
                        && !File.Exists(info.TargetPath) && !Directory.Exists(info.TargetPath))
                        return false;
                }
                return true;
            }
            return false;
        }

        /// <summary>卡片右键菜单除“删除”外的动作执行前检查目标是否存在。</summary>
        private async Task<bool> EnsureShortcutTargetsExistAsync(IReadOnlyList<ShortcutItem> targets)
        {
            foreach (var shortcut in targets)
            {
                if (ShortcutTargetExists(shortcut)) continue;

                if (!shortcut.IsFile)
                {
                    int delete = await ShowConfirmationWindowAsync(
                        "应用程序不存在",
                        LanguageService.TranslateFormat(
                            "应用程序不存在，是否删除快捷方式「{name}」？", ("{name}", shortcut.Name)),
                        "删除快捷方式");
                    if (delete == 1)
                        await DeleteShortcutsAsync(new List<ShortcutItem> { shortcut });
                    return false;
                }

                int choice = await ShowConfirmationWindowAsync(
                    "源文件已丢失",
                    LanguageService.TranslateFormat(
                        "源文件已丢失，请重新指向目标目录或删除卡片：\n{path}", ("{path}", shortcut.TargetPath)),
                    "重新指向", "取消", secondaryText: "删除卡片");
                if (choice == 1)
                {
                    await RepointShortcutAsync(shortcut);
                }
                else if (choice == 2)
                {
                    await DeleteShortcutsAsync(new List<ShortcutItem> { shortcut });
                }
                return false;
            }
            return true;
        }

        private async Task RepointShortcutAsync(ShortcutItem shortcut)
        {
            var picker = new Windows.Storage.Pickers.FileOpenPicker();
            picker.ViewMode = Windows.Storage.Pickers.PickerViewMode.List;
            picker.SuggestedStartLocation = Windows.Storage.Pickers.PickerLocationId.Desktop;
            picker.FileTypeFilter.Add("*");
            WinRT.Interop.InitializeWithWindow.Initialize(
                picker, WinRT.Interop.WindowNative.GetWindowHandle(this));

            var file = await picker.PickSingleFileAsync();
            if (file == null || string.IsNullOrWhiteSpace(file.Path)) return;

            if (!ShortcutRepository.UpdateTargetPath(shortcut.Id, file.Path, shortcut.IsShared))
            {
                await ShowMessageAsync(LanguageService.Translate("目标路径已存在或无法更新"));
                return;
            }

            ShortcutRepository.ClearBackupInfo(shortcut.Id);
            ShortcutRepository.UpdateSourceState(shortcut.Id, SourceState.Valid, "", DateTime.Now);
            shortcut.TargetPath = file.Path;
            shortcut.BackupPath = "";
            shortcut.SourceMd5 = "";
            shortcut.IsBackedUp = false;
            shortcut.SourceState = SourceState.Valid;
            shortcut.LastVerifiedTime = DateTime.Now;
            LoadShortcutsFromDb();
        }
    }
}
