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

    private void BtnMinimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void BtnClose_Click(object sender, RoutedEventArgs e)
    {
        SaveSettings();
        Close();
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
        if (string.IsNullOrWhiteSpace(TxtRepoPath.Text)) return;
        await RunGitAsync("git init");
    }

    private async void BtnPull_Click(object sender, RoutedEventArgs e)
    {
        if (!ValidateRepo()) return;
        await RunGitAsync("git pull --rebase");
    }

    private async void BtnPush_Click(object sender, RoutedEventArgs e)
    {
        if (!ValidateRepo()) return;

        await RunGitAsync("git add .");
        await RunGitAsync($"git commit -m \"{TxtCommitMessage.Text}\"");

        string branch = await GetOutput("git branch --show-current");
        branch = branch.Trim();

        await RunGitAsync($"git push origin {branch}");
        SaveSettings();
    }

    private async void BtnUndo_Click(object sender, RoutedEventArgs e)
    {
        if (!ValidateRepo()) return;

        var result = MessageBox.Show(
            "Are you sure you want to undo the last commit?\n\nThis will safely reset HEAD~1, keeping your file changes intact.",
            "Confirm Undo",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);

        if (result == MessageBoxResult.Yes)
        {
            await RunGitAsync("git reset --soft HEAD~1");
            Log("Undo Commit: The last commit was reversed safely.");
        }
    }

    private bool ValidateRepo()
    {
        if (!Directory.Exists(TxtRepoPath.Text))
        {
            Log("Error: Path invalid");
            return false;
        }

        if (!Directory.Exists(Path.Combine(TxtRepoPath.Text, ".git")))
        {
            Log("Error: Not a git repository");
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
