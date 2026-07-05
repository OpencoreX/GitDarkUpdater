using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Newtonsoft.Json;

namespace GitDarkUpdater;

public partial class MainWindow : Window
{
    private readonly string _settingsPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "GitDarkUpdater", "settings.json");
    private bool _operationRunning;

    public MainWindow()
    {
        InitializeComponent();
        LoadSettings();
    }

    private async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(TxtGitName.Text))
            TxtGitName.Text = (await RunProcessAsync("git", ["config", "--global", "user.name"], false)).Output.Trim();
        if (string.IsNullOrWhiteSpace(TxtGitEmail.Text))
            TxtGitEmail.Text = (await RunProcessAsync("git", ["config", "--global", "user.email"], false)).Output.Trim();

        await RefreshGitHubStatusAsync();
    }

    private void Window_Closing(object? sender, System.ComponentModel.CancelEventArgs e) => SaveSettings();

    private void Window_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left)
            DragMove();
    }

    private void BtnMinimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void BtnClose_Click(object sender, RoutedEventArgs e) => Close();

    private async void BtnLogin_Click(object sender, RoutedEventArgs e)
    {
        if (!await ToolExistsAsync("gh", "GitHub CLI (gh)"))
            return;

        await RunExclusiveAsync(async () =>
        {
            Log("เบราว์เซอร์จะเปิดเพื่อ Login GitHub กรุณาทำขั้นตอนให้เสร็จ");
            CommandResult login = await RunProcessAsync(
                "gh",
                ["auth", "login", "--hostname", "github.com", "--git-protocol", "https", "--web", "--skip-ssh-key"]);
            if (login.Success)
                await RunProcessAsync("gh", ["auth", "setup-git", "--hostname", "github.com"]);
            await RefreshGitHubStatusAsync();
        });
    }

    private async void BtnAuthStatus_Click(object sender, RoutedEventArgs e)
    {
        await RefreshGitHubStatusAsync(true);
    }

    private void BtnInstallGh_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = "https://cli.github.com/",
                UseShellExecute = true
            });
            Log("เปิดหน้าติดตั้ง GitHub CLI แล้ว หลังติดตั้งให้เปิดโปรแกรมใหม่");
        }
        catch (Exception ex)
        {
            Log("เปิดหน้าติดตั้งไม่ได้: " + ex.Message);
        }
    }

    private async Task RefreshGitHubStatusAsync(bool writeLog = false)
    {
        CommandResult version = await RunProcessAsync("gh", ["--version"], false);
        if (!version.Success)
        {
            SetGitHubStatus("ยังไม่พบ GitHub CLI (gh)", false);
            if (writeLog)
                Log("ไม่พบ GitHub CLI กรุณาติดตั้งจาก https://cli.github.com/");
            return;
        }

        CommandResult status = await RunProcessAsync(
            "gh", ["auth", "status", "--hostname", "github.com"], writeLog);
        if (!status.Success)
        {
            SetGitHubStatus("ยังไม่ได้ Login GitHub", false);
            return;
        }

        CommandResult user = await RunProcessAsync(
            "gh", ["api", "user", "--jq", ".login"], false);
        string login = user.Output.Trim();
        SetGitHubStatus(
            string.IsNullOrWhiteSpace(login) ? "เชื่อมต่อ GitHub แล้ว" : "เชื่อมต่อแล้ว: @" + login,
            true);
    }

    private void SetGitHubStatus(string text, bool connected)
    {
        TxtGitHubStatus.Text = text;
        TxtGitHubStatus.Foreground = connected
            ? new SolidColorBrush(Color.FromRgb(80, 227, 194))
            : new SolidColorBrush(Color.FromRgb(254, 178, 178));
    }

    private void BtnNewProject_Click(object sender, RoutedEventArgs e)
    {
        MessageBoxResult result = MessageBox.Show(
            "ล้างค่าบนหน้าจอเพื่อเริ่มโปรเจกต์ใหม่หรือไม่?\nไฟล์เดิมจะไม่ถูกลบ",
            "เริ่มโปรเจกต์ใหม่",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);

        if (result != MessageBoxResult.Yes)
            return;

        TxtRepoPath.Clear();
        TxtRemoteUrl.Clear();
        TxtRepositoryName.Clear();
        TxtLog.Clear();
        Log("พร้อมสร้างโปรเจกต์ใหม่ กรุณาเลือกหรือพิมพ์โฟลเดอร์ปลายทาง");
    }

    private void BtnBrowse_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog();
        if (dialog.ShowDialog() != true)
            return;

        TxtRepoPath.Text = dialog.FolderName;
        if (string.IsNullOrWhiteSpace(TxtRepositoryName.Text))
            TxtRepositoryName.Text = new DirectoryInfo(dialog.FolderName).Name;
        SaveSettings();
    }

    private async void BtnCheck_Click(object sender, RoutedEventArgs e)
    {
        if (!ValidateRepo()) return;
        await RunGitAsync(["status", "--short", "--branch"]);
        await RunGitAsync(["remote", "-v"]);
        await CheckIdentityAsync(false);
    }

    private async void BtnInit_Click(object sender, RoutedEventArgs e)
    {
        string? path = EnsureProjectDirectory();
        if (path == null) return;

        await RunExclusiveAsync(async () =>
        {
            if (IsGitRepository(path))
            {
                Log("โฟลเดอร์นี้เป็น Git repository อยู่แล้ว");
                return;
            }

            CommandResult result = await RunGitAsync(["init", "-b", "main"]);
            if (result.Success)
            {
                await ApplyIdentityAsync();
                Log("เริ่ม Git สำเร็จ โดยใช้ branch main");
            }
        });
    }

    private async void BtnConnectRemote_Click(object sender, RoutedEventArgs e)
    {
        if (!ValidateRepo()) return;
        string remoteUrl = TxtRemoteUrl.Text.Trim();
        if (!IsValidRemoteUrl(remoteUrl))
        {
            Log("Remote URL ไม่ถูกต้อง ต้องเป็น https://..., ssh://... หรือ git@host:owner/repo.git");
            return;
        }

        await RunExclusiveAsync(async () =>
        {
            CommandResult existing = await RunGitAsync(["remote", "get-url", "origin"], false);
            CommandResult result = existing.Success
                ? await RunGitAsync(["remote", "set-url", "origin", remoteUrl])
                : await RunGitAsync(["remote", "add", "origin", remoteUrl]);
            if (result.Success)
            {
                Log("เชื่อมต่อ origin สำเร็จ");
                SaveSettings();
            }
        });
    }

    private async void BtnCreateGitHub_Click(object sender, RoutedEventArgs e)
    {
        string? path = EnsureProjectDirectory();
        if (path == null) return;

        string repositoryName = TxtRepositoryName.Text.Trim();
        if (string.IsNullOrWhiteSpace(repositoryName))
            repositoryName = new DirectoryInfo(path).Name;
        if (!Regex.IsMatch(repositoryName, @"^[A-Za-z0-9_.-]+(/[A-Za-z0-9_.-]+)?$"))
        {
            Log("ชื่อ Repository ใช้ได้เฉพาะ A-Z, 0-9, จุด, ขีดกลาง, ขีดล่าง หรือ owner/name");
            return;
        }

        if (!await ToolExistsAsync("gh", "GitHub CLI (gh)"))
            return;
        CommandResult auth = await RunProcessAsync(
            "gh", ["auth", "status", "--hostname", "github.com"], false);
        if (!auth.Success)
        {
            Log("กรุณากด Login GitHub ก่อนสร้าง Repository");
            SetGitHubStatus("ยังไม่ได้ Login GitHub", false);
            return;
        }

        MessageBoxResult confirm = MessageBox.Show(
            $"สร้าง GitHub Repository '{repositoryName}' และ Push ไฟล์ใน\n{path}\n\nดำเนินการต่อหรือไม่?",
            "ยืนยันการสร้าง Repository",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);
        if (confirm != MessageBoxResult.Yes) return;

        await RunExclusiveAsync(async () =>
        {
            if (!IsGitRepository(path))
            {
                CommandResult init = await RunGitAsync(["init", "-b", "main"]);
                if (!init.Success) return;
            }

            if (!await ApplyIdentityAsync())
                return;
            if (!await EnsureInitialCommitAsync())
                return;

            CommandResult remote = await RunGitAsync(["remote", "get-url", "origin"], false);
            if (remote.Success)
            {
                Log("มี remote origin อยู่แล้ว จึงไม่สร้าง Repository ซ้ำ");
                await PushCurrentBranchAsync();
                return;
            }

            string visibility = CmbVisibility.SelectedIndex == 1 ? "--public" : "--private";
            CommandResult create = await RunProcessAsync(
                "gh",
                ["repo", "create", repositoryName, visibility, "--source", ".", "--remote", "origin", "--push"]);
            if (!create.Success)
            {
                Log("สร้าง Repository ไม่สำเร็จ ขั้นตอนหยุดโดยไม่รายงานว่าสำเร็จ");
                return;
            }

            CommandResult origin = await RunGitAsync(["remote", "get-url", "origin"], false);
            TxtRemoteUrl.Text = origin.Output.Trim();
            TxtRepositoryName.Text = repositoryName;
            SaveSettings();
            Log("สร้าง GitHub Repository, เชื่อม origin และ Push สำเร็จครบทุกขั้นตอน");
        });
    }

    private async void BtnPush_Click(object sender, RoutedEventArgs e)
    {
        if (!ValidateRepo()) return;

        await RunExclusiveAsync(async () =>
        {
            if (!await ApplyIdentityAsync()) return;
            CommandResult remote = await RunGitAsync(["remote", "get-url", "origin"], false);
            if (!remote.Success)
            {
                Log("ยังไม่มี remote origin กรุณาเชื่อม Remote หรือสร้าง GitHub Repository ก่อน");
                return;
            }

            CommandResult add = await RunGitAsync(["add", "--all"]);
            if (!add.Success) return;

            CommandResult staged = await RunGitAsync(["diff", "--cached", "--quiet"], false);
            if (staged.ExitCode == 1)
            {
                string message = string.IsNullOrWhiteSpace(TxtCommitMessage.Text)
                    ? "update"
                    : TxtCommitMessage.Text.Trim();
                CommandResult commit = await RunGitAsync(["commit", "-m", message]);
                if (!commit.Success) return;
            }
            else if (staged.ExitCode != 0)
            {
                Log("ตรวจสอบไฟล์ที่เตรียม Commit ไม่สำเร็จ");
                return;
            }
            else
            {
                Log("ไม่มีไฟล์ใหม่สำหรับ Commit จะดำเนินการ Push commit ที่มีอยู่");
            }

            await PushCurrentBranchAsync();
            SaveSettings();
        });
    }

    private async Task<bool> EnsureInitialCommitAsync()
    {
        CommandResult head = await RunGitAsync(["rev-parse", "--verify", "HEAD"], false);
        CommandResult add = await RunGitAsync(["add", "--all"]);
        if (!add.Success) return false;

        CommandResult staged = await RunGitAsync(["diff", "--cached", "--quiet"], false);
        if (staged.ExitCode == 1)
        {
            string message = string.IsNullOrWhiteSpace(TxtCommitMessage.Text)
                ? "Initial commit"
                : TxtCommitMessage.Text.Trim();
            return (await RunGitAsync(["commit", "-m", message])).Success;
        }

        if (!head.Success)
            return (await RunGitAsync(["commit", "--allow-empty", "-m", "Initial commit"])).Success;
        return staged.ExitCode == 0;
    }

    private async Task<bool> PushCurrentBranchAsync()
    {
        CommandResult branchResult = await RunGitAsync(["branch", "--show-current"], false);
        string branch = branchResult.Output.Trim();
        if (string.IsNullOrWhiteSpace(branch))
        {
            Log("ไม่พบ branch ปัจจุบัน กรุณา Commit อย่างน้อยหนึ่งครั้ง");
            return false;
        }

        CommandResult push = await RunGitAsync(["push", "-u", "origin", branch]);
        if (push.Success)
            Log($"Push branch '{branch}' สำเร็จ");
        return push.Success;
    }

    private async Task<bool> ApplyIdentityAsync()
    {
        string name = TxtGitName.Text.Trim();
        string email = TxtGitEmail.Text.Trim();
        if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(email) || !email.Contains('@'))
        {
            Log("กรุณากรอก Git User Name และ Email ให้ถูกต้องก่อน Commit");
            return false;
        }

        CommandResult nameResult = await RunGitAsync(["config", "user.name", name]);
        CommandResult emailResult = await RunGitAsync(["config", "user.email", email]);
        return nameResult.Success && emailResult.Success;
    }

    private async Task CheckIdentityAsync(bool apply)
    {
        if (apply)
        {
            await ApplyIdentityAsync();
            return;
        }
        await RunGitAsync(["config", "--get", "user.name"]);
        await RunGitAsync(["config", "--get", "user.email"]);
    }

    private async void BtnPull_Click(object sender, RoutedEventArgs e)
    {
        if (ValidateRepo()) await RunGitAsync(["pull", "--rebase"]);
    }

    private async void BtnFetch_Click(object sender, RoutedEventArgs e)
    {
        if (ValidateRepo()) await RunGitAsync(["fetch", "--all", "--prune"]);
    }

    private async void BtnLog_Click(object sender, RoutedEventArgs e)
    {
        if (ValidateRepo()) await RunGitAsync(["log", "--oneline", "-n", "10"]);
    }

    private async void BtnBranch_Click(object sender, RoutedEventArgs e)
    {
        if (ValidateRepo()) await RunGitAsync(["branch", "-a"]);
    }

    private async void BtnStash_Click(object sender, RoutedEventArgs e)
    {
        if (ValidateRepo()) await RunGitAsync(["stash", "push", "-m", "Auto-stash from GitDarkUpdater"]);
    }

    private async void BtnStashPop_Click(object sender, RoutedEventArgs e)
    {
        if (!ValidateRepo()) return;
        if (MessageBox.Show("นำ Stash ล่าสุดกลับมาใช้งานหรือไม่?", "ยืนยัน",
            MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
            await RunGitAsync(["stash", "pop"]);
    }

    private async void BtnUndo_Click(object sender, RoutedEventArgs e)
    {
        if (!ValidateRepo()) return;
        CommandResult previous = await RunGitAsync(["rev-parse", "--verify", "HEAD~1"], false);
        if (!previous.Success)
        {
            Log("ยังไม่มี Commit ก่อนหน้าให้ยกเลิก");
            return;
        }
        if (MessageBox.Show("ยกเลิก Commit ล่าสุดโดยเก็บไฟล์ที่แก้ไว้หรือไม่?", "ยืนยัน",
            MessageBoxButton.YesNo, MessageBoxImage.Warning) == MessageBoxResult.Yes)
            await RunGitAsync(["reset", "--soft", "HEAD~1"]);
    }

    private void BtnClearLog_Click(object sender, RoutedEventArgs e)
    {
        TxtLog.Clear();
    }

    private string? EnsureProjectDirectory()
    {
        string path = TxtRepoPath.Text.Trim();
        if (string.IsNullOrWhiteSpace(path))
        {
            Log("กรุณาระบุโฟลเดอร์โปรเจกต์");
            return null;
        }

        try
        {
            path = Path.GetFullPath(path);
            if (!Directory.Exists(path))
            {
                if (MessageBox.Show($"สร้างโฟลเดอร์นี้หรือไม่?\n{path}", "สร้างโฟลเดอร์",
                    MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
                    return null;
                Directory.CreateDirectory(path);
            }
            TxtRepoPath.Text = path;
            return path;
        }
        catch (Exception ex)
        {
            Log("เปิดหรือสร้างโฟลเดอร์ไม่ได้: " + ex.Message);
            return null;
        }
    }

    private bool ValidateRepo()
    {
        string path = TxtRepoPath.Text.Trim();
        if (!Directory.Exists(path))
        {
            Log("เส้นทางโฟลเดอร์ไม่ถูกต้อง");
            return false;
        }
        if (!IsGitRepository(path))
        {
            Log("โฟลเดอร์นี้ยังไม่ใช่ Git repository");
            return false;
        }
        return true;
    }

    private static bool IsGitRepository(string path)
    {
        string marker = Path.Combine(path, ".git");
        return Directory.Exists(marker) || File.Exists(marker);
    }

    private static bool IsValidRemoteUrl(string value)
    {
        if (string.IsNullOrWhiteSpace(value)) return false;
        if (Regex.IsMatch(value, @"^git@[^:]+:[^\s]+$")) return true;
        return Uri.TryCreate(value, UriKind.Absolute, out Uri? uri) &&
               (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp ||
                uri.Scheme == "ssh" || uri.Scheme == "git");
    }

    private async Task<bool> ToolExistsAsync(string tool, string displayName)
    {
        CommandResult result = await RunProcessAsync(tool, ["--version"], false);
        if (result.Success) return true;
        Log($"ไม่พบ {displayName} ในเครื่องหรือ PATH");
        return false;
    }

    private Task<CommandResult> RunGitAsync(IReadOnlyList<string> arguments, bool writeLog = true) =>
        RunProcessAsync("git", arguments, writeLog);

    private async Task<CommandResult> RunProcessAsync(
        string fileName, IReadOnlyList<string> arguments, bool writeLog = true)
    {
        if (writeLog)
            Log("> " + fileName + " " + string.Join(" ", arguments.Select(QuoteForDisplay)));

        string workingDirectory = Directory.Exists(TxtRepoPath.Text)
            ? TxtRepoPath.Text
            : Environment.CurrentDirectory;
        var psi = new ProcessStartInfo
        {
            FileName = fileName,
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        foreach (string argument in arguments)
            psi.ArgumentList.Add(argument);

        try
        {
            using var process = new Process { StartInfo = psi };
            process.Start();
            Task<string> outputTask = ReadStreamAsync(process.StandardOutput, writeLog);
            Task<string> errorTask = ReadStreamAsync(process.StandardError, writeLog);
            await process.WaitForExitAsync();
            string output = await outputTask;
            string error = await errorTask;
            if (writeLog)
                Log(process.ExitCode == 0 ? $"สำเร็จ (exit {process.ExitCode})" : $"ล้มเหลว (exit {process.ExitCode})");
            return new CommandResult(process.ExitCode, output, error);
        }
        catch (Exception ex)
        {
            if (writeLog) Log("เรียกคำสั่งไม่ได้: " + ex.Message);
            return new CommandResult(-1, "", ex.Message);
        }
    }

    private async Task<string> ReadStreamAsync(StreamReader reader, bool writeLog)
    {
        var collected = new StringBuilder();
        while (await reader.ReadLineAsync() is string line)
        {
            collected.AppendLine(line);
            if (writeLog) Log(line);
        }
        return collected.ToString();
    }

    private async Task RunExclusiveAsync(Func<Task> operation)
    {
        if (_operationRunning)
        {
            Log("มีคำสั่งอื่นกำลังทำงาน กรุณารอให้เสร็จก่อน");
            return;
        }
        _operationRunning = true;
        Cursor = Cursors.Wait;
        try { await operation(); }
        catch (Exception ex) { Log("เกิดข้อผิดพลาด: " + ex.Message); }
        finally
        {
            Cursor = null;
            _operationRunning = false;
        }
    }

    private static string QuoteForDisplay(string value) =>
        value.Any(char.IsWhiteSpace) ? "\"" + value.Replace("\"", "\\\"") + "\"" : value;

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
            if (!File.Exists(_settingsPath)) return;
            AppSettings? settings = JsonConvert.DeserializeObject<AppSettings>(
                File.ReadAllText(_settingsPath));
            if (settings == null) return;
            TxtRepoPath.Text = settings.RepoPath;
            TxtRemoteUrl.Text = settings.RemoteUrl;
            TxtCommitMessage.Text = settings.CommitMessage;
            TxtGitName.Text = settings.GitName;
            TxtGitEmail.Text = settings.GitEmail;
            TxtRepositoryName.Text = settings.RepositoryName;
            CmbVisibility.SelectedIndex = settings.IsPublic ? 1 : 0;
        }
        catch (Exception ex) { Debug.WriteLine("Failed to load settings: " + ex.Message); }
    }

    private void SaveSettings()
    {
        try
        {
            var settings = new AppSettings
            {
                RepoPath = TxtRepoPath.Text,
                RemoteUrl = TxtRemoteUrl.Text,
                CommitMessage = TxtCommitMessage.Text,
                GitName = TxtGitName.Text,
                GitEmail = TxtGitEmail.Text,
                RepositoryName = TxtRepositoryName.Text,
                IsPublic = CmbVisibility.SelectedIndex == 1
            };
            Directory.CreateDirectory(Path.GetDirectoryName(_settingsPath)!);
            File.WriteAllText(_settingsPath, JsonConvert.SerializeObject(settings, Formatting.Indented));
        }
        catch (Exception ex) { Debug.WriteLine("Failed to save settings: " + ex.Message); }
    }
}

public sealed class CommandResult(int exitCode, string output, string error)
{
    public int ExitCode { get; } = exitCode;
    public string Output { get; } = output;
    public string Error { get; } = error;
    public bool Success => ExitCode == 0;
}

public class AppSettings
{
    public string RepoPath { get; set; } = "";
    public string RemoteUrl { get; set; } = "";
    public string CommitMessage { get; set; } = "update";
    public string GitName { get; set; } = "";
    public string GitEmail { get; set; } = "";
    public string RepositoryName { get; set; } = "";
    public bool IsPublic { get; set; }
}
