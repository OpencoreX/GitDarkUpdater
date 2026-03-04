using System;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using Newtonsoft.Json;

namespace GitDarkUpdater;

public partial class MainWindow : Window
{
    private readonly string _settingsPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "GitDarkUpdater", "settings.json");

    public MainWindow()
    {
        InitializeComponent();
        LoadSettings();
    }

    private void Window_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left)
            DragMove();
    }

    private async void BtnLog_Click(object sender, RoutedEventArgs e)
    {
        if (!ValidateRepo()) return;
        await RunGitAsync("git log --oneline -n 10");
    }

    private async void BtnBranch_Click(object sender, RoutedEventArgs e)
    {
        if (!ValidateRepo()) return;
        await RunGitAsync("git branch -a");
    }

    private async void BtnStash_Click(object sender, RoutedEventArgs e)
    {
        if (!ValidateRepo()) return;
        await RunGitAsync("git stash save \"Auto-stash from GitDarkUpdater\"");
        Log("พักงานปัจจุบันไว้ใน Stash เรียบร้อยแล้ว");
    }

    private async void BtnStashPop_Click(object sender, RoutedEventArgs e)
    {
        if (!ValidateRepo()) return;

        var result = MessageBox.Show(
            "คุณต้องการนำงานที่พักไว้ (Stash) ออกมาทำต่อใช่หรือไม่?",
            "ยืนยันการดึงงานจาก Stash",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);

        if (result == MessageBoxResult.Yes)
        {
            await RunGitAsync("git stash pop");
        }
    }

    private async void BtnFetch_Click(object sender, RoutedEventArgs e)
    {
        if (!ValidateRepo()) return;
        await RunGitAsync("git fetch --all --prune");
        Log("ดึงข้อมูลโครงสร้างล่าสุดจาก Server เรียบร้อยแล้ว (Fetch)");
    }

    private void BtnClearLog_Click(object sender, RoutedEventArgs e)
    {
        TxtLog.Clear();
        Log("ล้างหน้าจอประวัติเรียบร้อย");
    }

    private void BtnMinimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void BtnClose_Click(object sender, RoutedEventArgs e) => Close();

    private void BtnNewProject_Click(object sender, RoutedEventArgs e)
    {
        var result = MessageBox.Show(
            "คุณต้องการล้างข้อมูลเพื่อเริ่มโปรเจกต์ใหม่ใช่หรือไม่?",
            "ยืนยันการเริ่มใหม่",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);

        if (result == MessageBoxResult.Yes)
        {
            TxtRepoPath.Clear();
            TxtRemoteUrl.Clear();
            TxtLog.Clear();
            Log("เตรียมพร้อมสำหรับโปรเจกต์ใหม่แล้ว กรุณาเลือกโฟลเดอร์ปลายทาง");
        }
    }

    private async void BtnBrowse_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog();
        if (dialog.ShowDialog() == true)
        {
            TxtRepoPath.Text = dialog.FolderName;
            SaveSettings();
        }
    }

    private async void BtnCheck_Click(object sender, RoutedEventArgs e)
    {
        if (!ValidateRepo()) return;
        await RunGitAsync("git status");
        await RunGitAsync("git branch --show-current");
        await RunGitAsync("git remote -v");
    }

    private async void BtnInit_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(TxtRepoPath.Text))
        {
            Log("กรุณาเลือกโฟลเดอร์สำหรับโปรเจกต์ก่อน");
            return;
        }

        if (!Directory.Exists(TxtRepoPath.Text))
        {
            var createDir = MessageBox.Show(
                $"ไม่พบโฟลเดอร์ {TxtRepoPath.Text}\n\nคุณต้องการสร้างโฟลเดอร์นี้ใหม่เลยใช่หรือไม่?",
                "สร้างโฟลเดอร์ใหม่",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);

            if (createDir == MessageBoxResult.Yes)
            {
                Directory.CreateDirectory(TxtRepoPath.Text);
                Log($"สร้างโฟลเดอร์: {TxtRepoPath.Text} สำเร็จ");
            }
            else return;
        }

        var result = MessageBox.Show(
            "คุณกำลังจะสร้างระบบ Git (Initialize) ในโฟลเดอร์นี้\n\nต้องการดำเนินการต่อหรือไม่?",
            "ยืนยันการเริ่มใช้งาน Git",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);

        if (result == MessageBoxResult.Yes)
        {
            await RunGitAsync("git init");
            Log("ระบบ Git ถูกสร้างเรียบร้อยแล้ว");
        }
    }

    private async void BtnPull_Click(object sender, RoutedEventArgs e)
    {
        if (!ValidateRepo()) return;
        await RunGitAsync("git pull --rebase");
    }

    private async void BtnPush_Click(object sender, RoutedEventArgs e)
    {
        if (!ValidateRepo()) return;

        var result = MessageBox.Show(
            $"คุณกำลังจะส่งข้อมูล (Push) ขึ้นไปยัง Server\n\nข้อความการบันทึก: \"{TxtCommitMessage.Text}\"\n\nยืนยันข้อมูลหรือไม่?",
            "ยืนยันการส่งข้อมูล",
            MessageBoxButton.YesNo,
            MessageBoxImage.Information);

        if (result == MessageBoxResult.Yes)
        {
            // 1. Check if remote origin exists
            string remotes = await GetOutput("git remote");
            if (!remotes.Contains("origin"))
            {
                if (!string.IsNullOrWhiteSpace(TxtRemoteUrl.Text))
                {
                    Log("กำลังตั้งค่า Remote Origin...");
                    await RunGitAsync($"git remote add origin {TxtRemoteUrl.Text}");
                }
                else
                {
                    Log("ข้อผิดพลาด: ยังไม่ได้ระบุที่อยู่ GitHub (Remote URL)");
                    return;
                }
            }

            // 2. Add and Commit
            await RunGitAsync("git add .");
            await RunGitAsync($"git commit -m \"{TxtCommitMessage.Text}\"");

            // 3. Push with -u for first time tracking
            string branch = await GetOutput("git branch --show-current");
            branch = branch.Trim();
            if (string.IsNullOrEmpty(branch)) branch = "master";

            Log($"กำลังส่งข้อมูลไปยังกิ่ง {branch}...");
            await RunGitAsync($"git push -u origin {branch}");

            Log("ส่งข้อมูลขึ้น Server เรียบร้อยแล้ว");
            SaveSettings();
        }
    }

    private async void BtnUndo_Click(object sender, RoutedEventArgs e)
    {
        if (!ValidateRepo()) return;

        var result = MessageBox.Show(
            "คุณแน่ใจหรือไม่ว่าต้องการยกเลิกการบันทึก (Commit) ล่าสุด?\n\nการดำเนินการนี้จะลบประวัติการบันทึกล่าสุดออก แต่ไฟล์ที่คุณแก้ไขไปแล้วจะยังคงอยู่เหมือนเดิม (Safe Reset)",
            "ยืนยันการยกเลิกการบันทึก",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);

        if (result == MessageBoxResult.Yes)
        {
            await RunGitAsync("git reset --soft HEAD~1");
            Log("ยกเลิกการบันทึกล่าสุดเรียบร้อยแล้ว (ไฟล์ที่แก้ไขยังอยู่ครบ)");
        }
    }

    private bool ValidateRepo()
    {
        if (!Directory.Exists(TxtRepoPath.Text))
        {
            Log("ข้อผิดพลาด: เส้นทางโฟลเดอร์ไม่ถูกต้อง");
            return false;
        }

        if (!Directory.Exists(Path.Combine(TxtRepoPath.Text, ".git")))
        {
            Log("ข้อผิดพลาด: โฟลเดอร์นี้ยังไม่มีระบบ Git (กรุณากด 'เริ่มใช้งาน Git' ก่อน)");
            return false;
        }

        return true;
    }

    private async Task<string> GetOutput(string cmd)
    {
        var psi = CreatePSI(cmd);
        using var p = new Process { StartInfo = psi };
        p.Start();
        string output = await p.StandardOutput.ReadToEndAsync();
        await p.WaitForExitAsync();
        return output;
    }

    private async Task RunGitAsync(string cmd)
    {
        Log($"> {cmd}");
        var psi = CreatePSI(cmd);
        using var p = new Process { StartInfo = psi };
        p.Start();

        string output = await p.StandardOutput.ReadToEndAsync();
        string err = await p.StandardError.ReadToEndAsync();
        await p.WaitForExitAsync();

        if (!string.IsNullOrWhiteSpace(output)) Log(output);
        if (!string.IsNullOrWhiteSpace(err)) Log(err);
    }

    private ProcessStartInfo CreatePSI(string cmd)
    {
        return new ProcessStartInfo
        {
            FileName = "cmd.exe",
            Arguments = "/c " + cmd,
            WorkingDirectory = TxtRepoPath.Text,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
    }

    private void Log(string message)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.Invoke(() => Log(message));
            return;
        }
        TxtLog.AppendText(message + Environment.NewLine);
        TxtLog.ScrollToEnd();
    }

    private void LoadSettings()
    {
        try
        {
            if (File.Exists(_settingsPath))
            {
                var json = File.ReadAllText(_settingsPath);
                var settings = JsonConvert.DeserializeObject<AppSettings>(json);
                if (settings != null)
                {
                    TxtRepoPath.Text = settings.RepoPath;
                    TxtRemoteUrl.Text = settings.RemoteUrl;
                    TxtCommitMessage.Text = settings.CommitMessage;
                }
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Failed to load settings: {ex.Message}");
        }
    }

    private void SaveSettings()
    {
        try
        {
            var settings = new AppSettings
            {
                RepoPath = TxtRepoPath.Text,
                RemoteUrl = TxtRemoteUrl.Text,
                CommitMessage = TxtCommitMessage.Text
            };

            var dir = Path.GetDirectoryName(_settingsPath);
            if (!Directory.Exists(dir)) Directory.CreateDirectory(dir!);

            var json = JsonConvert.SerializeObject(settings, Formatting.Indented);
            File.WriteAllText(_settingsPath, json);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Failed to save settings: {ex.Message}");
        }
    }
}

public class AppSettings
{
    public string RepoPath { get; set; } = string.Empty;
    public string RemoteUrl { get; set; } = string.Empty;
    public string CommitMessage { get; set; } = "update";
}
