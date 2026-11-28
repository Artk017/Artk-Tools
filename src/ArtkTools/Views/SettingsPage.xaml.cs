using System;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using ArtkTools.Services;

namespace ArtkTools.Views;

public sealed partial class SettingsPage : Page
{
    private static readonly string[] Sections = { "windows", "clean", "software", "game", "safe", "tools", "phone" };

    private bool _loading = true;

    private UpdateInfo? _pendingUpdate;
    private bool _updateBusy;

    public SettingsPage()
    {
        InitializeComponent();

        LoadFromSettings();

        VersionText.Text = $"版本 {MainWindow.CurrentVersion} · WinUI 3 · Windows App SDK 2.5";

        _loading = false;

        ConfigureUninstall();

        // 打开设置页时静默检查一次，顺手把「发现新版本」显示出来
        _ = CheckForUpdateAsync(silent: true);
    }

    private void LoadFromSettings()
    {
        var settings = AppSettings.Current;

        ThemeCombo.SelectedIndex = settings.Theme switch
        {
            "Light" => 1,
            "Dark" => 2,
            _ => 0,
        };

        int paletteIndex = 0;
        for (int i = 0; i < ThemePalettes.All.Count; i++)
        {
            if (string.Equals(ThemePalettes.All[i].Id, settings.Palette, StringComparison.OrdinalIgnoreCase))
            {
                paletteIndex = i;
                break;
            }
        }

        PaletteCombo.SelectedIndex = paletteIndex;

        MicaToggle.IsOn = settings.UseMica;

        int sectionIndex = Array.IndexOf(Sections, settings.StartupSection);
        StartupCombo.SelectedIndex = sectionIndex >= 0 ? sectionIndex : 0;

        ShowInstallDir(settings.InstallDir);
    }

    private void ThemeCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading)
        {
            return;
        }

        AppSettings.Current.Theme = ThemeCombo.SelectedIndex switch
        {
            1 => "Light",
            2 => "Dark",
            _ => "System",
        };

        ApplyChanges();
    }

    private async void PaletteCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || PaletteCombo.SelectedItem is not ComboBoxItem item || item.Tag is not string id)
        {
            return;
        }

        if (string.Equals(AppSettings.Current.Palette, id, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        AppSettings.Current.Palette = id;
        AppSettings.Current.Save();

        var dialog = new ContentDialog
        {
            Title = "主题已切换",
            Content = "配色会在下次启动应用后生效。",
            PrimaryButtonText = "立即重启",
            CloseButtonText = "稍后",
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = XamlRoot,
        };

        if (await dialog.ShowAsync() == ContentDialogResult.Primary)
        {
            RestartApp();
        }
    }

    /// <summary>延迟两秒再拉起自身，等当前进程释放单实例锁。</summary>
    private static void RestartApp()
    {
        try
        {
            string? exe = Environment.ProcessPath;
            if (!string.IsNullOrEmpty(exe))
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(
                    "cmd.exe", $"/c ping 127.0.0.1 -n 3 >nul & start \"\" \"{exe}\"")
                {
                    CreateNoWindow = true,
                    UseShellExecute = false,
                });
            }
        }
        catch
        {
            // 启动失败就保持当前进程，用户下次手动打开即可
        }

        Application.Current.Exit();
    }

    private void MicaToggle_Toggled(object sender, RoutedEventArgs e)
    {
        if (_loading)
        {
            return;
        }

        AppSettings.Current.UseMica = MicaToggle.IsOn;
        ApplyChanges();
    }

    private void StartupCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading)
        {
            return;
        }

        int index = StartupCombo.SelectedIndex;
        AppSettings.Current.StartupSection = index >= 0 && index < Sections.Length ? Sections[index] : "windows";
        ApplyChanges();
    }

    private void Reset_Click(object sender, RoutedEventArgs e)
    {
        AppSettings.Current.Reset();

        _loading = true;
        LoadFromSettings();
        _loading = false;

        ApplyChanges();
    }

    private void ApplyChanges()
    {
        AppSettings.Current.Save();
        MainWindow.Instance?.ApplyAppearance();
    }

    // ---------------- 软件安装位置 ----------------

    /// <summary>安装位置只读展示：没设置时显示灰色提示，设置了就显示完整路径。</summary>
    private void ShowInstallDir(string path)
    {
        bool hasPath = !string.IsNullOrWhiteSpace(path);

        InstallDirText.Text = hasPath ? path : "留空 = 各软件默认目录，例如 D:\\Program Files\\Apps";
        InstallDirText.Opacity = hasPath ? 1 : 0.6;
    }

    private async void BrowseInstallDir_Click(object sender, RoutedEventArgs e)
    {
        if (MainWindow.Instance is null)
        {
            return;
        }

        var picker = new Windows.Storage.Pickers.FolderPicker
        {
            SuggestedStartLocation = Windows.Storage.Pickers.PickerLocationId.ComputerFolder,
        };

        // FolderPicker 至少要有一个文件类型过滤器，否则会抛异常
        picker.FileTypeFilter.Add("*");

        nint hwnd = WinRT.Interop.WindowNative.GetWindowHandle(MainWindow.Instance);
        WinRT.Interop.InitializeWithWindow.Initialize(picker, hwnd);

        Windows.Storage.StorageFolder? folder = await picker.PickSingleFolderAsync();
        if (folder is null || string.IsNullOrEmpty(folder.Path))
        {
            return;
        }

        ShowInstallDir(folder.Path);
        AppSettings.Current.InstallDir = folder.Path;
        AppSettings.Current.Save();
    }

    private void ResetInstallDir_Click(object sender, RoutedEventArgs e)
    {
        ShowInstallDir(string.Empty);
        AppSettings.Current.InstallDir = string.Empty;
        AppSettings.Current.Save();
    }

    // ---------------- 卸载 ----------------

    /// <summary>不是安装版（便携 / 开发直跑）时置灰按钮并说明原因，别点了没反应。</summary>
    private void ConfigureUninstall()
    {
        if (AppUninstaller.CanUninstall(out string reason))
        {
            UninstallButton.IsEnabled = true;
        }
        else
        {
            UninstallButton.IsEnabled = false;
            UninstallHint.Text = reason;
        }
    }

    private async void Uninstall_Click(object sender, RoutedEventArgs e)
    {
        var confirm = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = "卸载 Artk Tools",
            Content = "确定要卸载 Artk Tools 吗？程序会立即关闭，并从本机移除安装文件、开始菜单 / 桌面快捷方式，"
                    + "随后卸载程序会询问是否删除 %LOCALAPPDATA%\\Nova 里的设置、清单缓存与下载记录（已下载的安装包本身不会被删除）。",
            PrimaryButtonText = "卸载",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Close,
        };

        if (await confirm.ShowAsync() != ContentDialogResult.Primary)
        {
            return;
        }

        if (!AppUninstaller.TryUninstall(out string error))
        {
            Toast.Error("无法卸载", error, 10);
            return;
        }

        // Inno 的卸载器会弹窗询问是否删除用户数据；老 Velopack 版本由这里自己清理。
        if (!AppUninstaller.DataCleanupHandledByUninstaller)
        {
            AppUninstaller.ScheduleDataCleanup();
        }

        // 卸载器已拉起，立刻退出自身，让它在文件解锁后删除安装目录。
        Environment.Exit(0);
    }

    // ---------------- 检查更新（GitHub Release） ----------------

    private async void CheckUpdate_Click(object sender, RoutedEventArgs e)
    {
        if (_pendingUpdate is null)
        {
            await CheckForUpdateAsync(silent: false);
            return;
        }

        await DownloadAndInstallAsync(_pendingUpdate);
    }

    private async Task CheckForUpdateAsync(bool silent)
    {
        if (_updateBusy)
        {
            return;
        }

        _updateBusy = true;
        CheckUpdateButton.IsEnabled = false;
        UpdateStatus.Text = "正在检查更新…";

        try
        {
            UpdateInfo? update = await AppUpdater.CheckAsync(MainWindow.CurrentVersion, force: !silent);
            _pendingUpdate = update;

            if (update is null)
            {
                UpdateStatus.Text = $"已是最新版本（v{MainWindow.CurrentVersion}）";
                CheckUpdateButton.Content = "检查更新";

                if (!silent)
                {
                    Toast.Success("已是最新版本", $"当前 v{MainWindow.CurrentVersion}");
                }

                return;
            }

            UpdateStatus.Text = $"发现新版本 v{update.Version}（{update.SizeText}）";
            CheckUpdateButton.Content = "下载并更新";

            if (!silent)
            {
                Toast.Info($"发现新版本 v{update.Version}", "点击「下载并更新」即可升级。", 6);
            }
        }
        catch (Exception ex)
        {
            UpdateStatus.Text = silent ? "检查更新失败，可稍后重试" : "检查更新失败：" + ex.Message;
            CheckUpdateButton.Content = "重试";

            if (!silent)
            {
                Toast.Error("检查更新失败", ex.Message, 10);
            }
        }
        finally
        {
            _updateBusy = false;
            CheckUpdateButton.IsEnabled = true;
        }
    }

    private async Task DownloadAndInstallAsync(UpdateInfo update)
    {
        if (_updateBusy)
        {
            return;
        }

        _updateBusy = true;
        CheckUpdateButton.IsEnabled = false;
        CheckUpdateButton.Content = "正在下载…";

        try
        {
            var progress = new Progress<double>(percent =>
            {
                UpdateStatus.Text = $"正在下载 v{update.Version} · {percent:0}%";
            });

            string setupPath = await AppUpdater.DownloadAsync(update, progress);

            UpdateStatus.Text = "下载完成，正在启动安装程序…";
            AppUpdater.Install(setupPath);

            Toast.Info("正在安装更新", "安装程序会自动关闭本程序，装完重新打开即可。", 10);
        }
        catch (Exception ex)
        {
            UpdateStatus.Text = "更新失败：" + ex.Message;
            CheckUpdateButton.Content = "重试";
            Toast.Error("更新失败", ex.Message, 10);
        }
        finally
        {
            _updateBusy = false;
            CheckUpdateButton.IsEnabled = true;
        }
    }
}
