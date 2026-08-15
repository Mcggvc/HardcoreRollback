using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Input;
using HardcoreRollback.App.ViewModels;
using HardcoreRollback.Core.Models;
using HardcoreRollback.Core.Services;
using Microsoft.Win32;

namespace HardcoreRollback.App.ViewModels;

/// <summary>
/// Main-window view model. Holds exactly the user-facing state; all restic work happens in the
/// services. Business logic stays here, not in MainWindow.xaml.cs.
/// </summary>
public sealed class MainViewModel : ObservableObject
{
    private readonly AppServices _svc;
    private WorldProfile? _current;
    private string _statusText = "未配置世界。";
    private string _lastSafeText = "尚无安全备份。";
    private string _lastErrorText = string.Empty;
    private string _displayName = string.Empty;
    private string _worldPath = string.Empty;
    private string _repositoryPath = string.Empty;
    private string _nextBackupText = string.Empty;
    private bool _autoBackupEnabled = true;
    private int _backupIntervalMinutes = 3;
    private int _maxSnapshotCount;
    private double _maxStorageGiB;
    private bool _hasWorld;

    public MainViewModel(AppServices services)
    {
        _svc = services;

        SelectWorldCommand = new AsyncRelayCommand(_ => SelectWorldAsync());
        BackupNowCommand = new AsyncRelayCommand(_ => BackupNowAsync(), _ => HasWorld && _svc.ResticAvailable);
        SaveSettingsCommand = new AsyncRelayCommand(_ => SaveSettingsAsync(), _ => HasWorld);
        OpenLogsCommand = new RelayCommand(_ => OpenLogs());

        if (_svc.Scheduler is not null)
            _svc.Scheduler.BackupCompleted += OnBackupCompleted;

        if (!_svc.ResticAvailable)
            _statusText = "restic 不可用（未找到 tools/restic.exe），备份与恢复已禁用。";

        _ = InitializeAsync();
    }

    public AppServices Services => _svc;
    public WorldProfile? CurrentProfile => _current;

    public AsyncRelayCommand SelectWorldCommand { get; }
    public AsyncRelayCommand BackupNowCommand { get; }
    public AsyncRelayCommand SaveSettingsCommand { get; }
    public RelayCommand OpenLogsCommand { get; }

    public string StatusText { get => _statusText; private set => SetProperty(ref _statusText, value); }
    public string LastSafeText { get => _lastSafeText; private set => SetProperty(ref _lastSafeText, value); }
    public string LastErrorText { get => _lastErrorText; private set => SetProperty(ref _lastErrorText, value); }
    public string DisplayName { get => _displayName; private set => SetProperty(ref _displayName, value); }
    public string WorldPath { get => _worldPath; private set => SetProperty(ref _worldPath, value); }
    public string RepositoryPath { get => _repositoryPath; private set => SetProperty(ref _repositoryPath, value); }
    public string NextBackupText { get => _nextBackupText; private set => SetProperty(ref _nextBackupText, value); }
    public bool HasWorld
    {
        get => _hasWorld;
        private set
        {
            if (SetProperty(ref _hasWorld, value))
                CommandManager.InvalidateRequerySuggested();
        }
    }
    public bool ResticAvailable => _svc.ResticAvailable;

    public bool AutoBackupEnabled
    {
        get => _autoBackupEnabled;
        set
        {
            if (!SetProperty(ref _autoBackupEnabled, value)) return;
            OnPropertyChanged(nameof(NextBackupText));
            ApplyAutoBackupToggle();
        }
    }

    /// <summary>Apply the auto-backup toggle immediately: start/stop the scheduler and persist.</summary>
    private void ApplyAutoBackupToggle()
    {
        if (_current is null) return;
        _current.Enabled = _autoBackupEnabled;
        if (_current.Enabled) _svc.Scheduler?.Start(_current);
        else _svc.Scheduler?.Stop(_current.Id);

        var profile = _current;
        _ = SaveProfileAsync(profile);
    }

    private async Task SaveProfileAsync(WorldProfile profile)
    {
        try { await _svc.Profiles.SaveOneAsync(profile).ConfigureAwait(false); }
        catch (Exception ex) { AppLogger.Error("保存配置失败。", ex); }
    }

    public int BackupIntervalMinutes
    {
        get => _backupIntervalMinutes;
        set { if (SetProperty(ref _backupIntervalMinutes, value)) OnPropertyChanged(nameof(NextBackupText)); }
    }

    public int MaxSnapshotCount
    {
        get => _maxSnapshotCount;
        set => SetProperty(ref _maxSnapshotCount, value);
    }

    public double MaxStorageGiB
    {
        get => _maxStorageGiB;
        set => SetProperty(ref _maxStorageGiB, value);
    }

    private async Task InitializeAsync()
    {
        try
        {
            var profiles = await _svc.Profiles.LoadAsync();
            var profile = profiles.LastOrDefault();
            if (profile is not null)
            {
                _current = profile;
                if (profile.Enabled) _svc.Scheduler?.Start(profile);
                RefreshFromProfile();
                HasWorld = true;
                StatusText = "已加载世界配置。";
            }
        }
        catch (Exception ex)
        {
            AppLogger.Error("加载配置失败。", ex);
            StatusText = "加载配置失败：" + ex.Message;
        }
    }

    private async Task SelectWorldAsync()
    {
        var worldDlg = new OpenFolderDialog { Title = "选择 Minecraft 世界目录" };
        if (worldDlg.ShowDialog() != true) return;
        var worldPath = worldDlg.FolderName;

        var err = WorldValidation.ValidateWorldDirectory(worldPath);
        if (err is not null)
        {
            StatusText = err;
            return;
        }

        // Reuse an existing profile for this world folder instead of creating a duplicate.
        var existing = (await _svc.Profiles.LoadAsync()).LastOrDefault(p =>
            PathUtils.PathsEqual(p.WorldPath, worldPath));
        if (existing is not null)
        {
            existing.DisplayName = new DirectoryInfo(worldPath).Name;
            await _svc.Profiles.SaveOneAsync(existing);
            _current = existing;
            if (existing.Enabled) _svc.Scheduler?.Start(existing);
            HasWorld = true;
            RefreshFromProfile();
            StatusText = "已切换到该世界（复用已有备份配置）。";
            return;
        }

        // Backup folder is auto-derived: <saves 同级目录>\saves_backup\<world-guid>\repository.
        var backupRoot = PathUtils.GetDefaultBackupRoot(worldPath);

        var profile = new WorldProfile
        {
            DisplayName = new DirectoryInfo(worldPath).Name,
            WorldPath = worldPath,
        };
        profile.RepositoryPath = Path.Combine(backupRoot, profile.Id.ToString("N"), "repository");

        var relErr = PathUtils.ValidateRepositoryLocation(profile.WorldPath, profile.RepositoryPath);
        if (relErr is not null)
        {
            StatusText = relErr;
            return;
        }

        if (_svc.Restic is null)
        {
            StatusText = "restic 不可用，无法初始化 repository。";
            return;
        }

        StatusText = "正在初始化 repository…";
        try
        {
            await _svc.Restic.InitializeRepositoryAsync(profile);
            profile.RepositoryInitialized = true;
        }
        catch (Exception ex)
        {
            AppLogger.Error("初始化 repository 失败。", ex);
            StatusText = "初始化失败：" + ex.Message;
            return;
        }

        await _svc.Profiles.SaveOneAsync(profile);
        _current = profile;
        _svc.Scheduler?.Start(profile);
        HasWorld = true;
        RefreshFromProfile();
        StatusText = "已就绪，自动备份已启动。";
        BackupNowCommand.RaiseCanExecuteChanged();
    }

    private async Task BackupNowAsync()
    {
        if (_current is null || _svc.Scheduler is null) return;
        StatusText = "正在备份…";
        var status = await _svc.Scheduler.RequestManualBackupAsync(_current);
        if (status == ManualBackupStatus.QueuedAfterCurrent)
            StatusText = "备份正在进行，手动请求已合并。";
    }

    private async Task SaveSettingsAsync()
    {
        if (_current is null) return;
        _current.Enabled = AutoBackupEnabled;
        _current.BackupIntervalMinutes = Math.Clamp(BackupIntervalMinutes, 1, 60);
        _current.MaxSnapshotCount = Math.Max(0, MaxSnapshotCount);
        _current.MaxRepositorySizeBytes = MaxStorageGiB <= 0 ? 0 : (long)(MaxStorageGiB * 1024.0 * 1024.0 * 1024.0);
        await _svc.Profiles.SaveOneAsync(_current);

        if (_current.Enabled) _svc.Scheduler?.Start(_current);
        else _svc.Scheduler?.Stop(_current.Id);

        RefreshFromProfile();
        StatusText = "设置已保存。";
    }

    private void OpenLogs()
    {
        try
        {
            AppPaths.EnsureCreated();
            Process.Start(new ProcessStartInfo { FileName = AppPaths.LogsDir, UseShellExecute = true });
        }
        catch (Exception ex)
        {
            MessageBox.Show("无法打开日志目录：" + ex.Message, "HardcoreRollback",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void OnBackupCompleted(object? sender, BackupCompletedEventArgs e)
    {
        if (_current is null || e.Profile.Id != _current.Id) return;

        // The event fires on a threadpool thread; marshal UI updates to the dispatcher.
        Application.Current.Dispatcher.Invoke(() =>
        {
            _current = e.Profile;
            if (e.Record.Result == BackupOutcome.Safe)
            {
                StatusText = "安全：备份完成。";
                LastErrorText = string.Empty;
            }
            else if (e.Record.Result == BackupOutcome.Incomplete)
            {
                StatusText = "警告：备份不完整（部分文件未读取），未作为安全点。";
                LastErrorText = e.Record.ErrorSummary ?? "备份不完整";
            }
            else
            {
                StatusText = "警告：最近一次备份失败，最后安全点未变。";
                LastErrorText = e.Record.ErrorSummary ?? "备份失败";
            }
            // Only refresh the read-only last-safe display; do NOT clobber editable settings
            // (in particular AutoBackupEnabled) with the profile's values.
            RefreshLastSafeText();
        });
    }

    private void RefreshFromProfile()
    {
        if (_current is null) return;
        DisplayName = _current.DisplayName;
        WorldPath = _current.WorldPath;
        RepositoryPath = _current.RepositoryPath;
        AutoBackupEnabled = _current.Enabled;
        BackupIntervalMinutes = _current.BackupIntervalMinutes;
        MaxSnapshotCount = _current.MaxSnapshotCount;
        MaxStorageGiB = _current.MaxRepositorySizeBytes / (1024.0 * 1024.0 * 1024.0);

        RefreshLastSafeText();

        NextBackupText = AutoBackupEnabled
            ? $"每 {BackupIntervalMinutes} 分钟自动备份"
            : "自动备份已关闭";
    }

    private void RefreshLastSafeText()
    {
        if (_current is null) return;
        LastSafeText = _current.LastSafeSnapshotTime is { } t
            ? $"{t.ToLocalTime():yyyy-MM-dd HH:mm:ss}（{FormatAgo(t)}）"
            : "尚无安全备份。";
    }

    private static string FormatAgo(DateTimeOffset utc)
    {
        var delta = DateTimeOffset.UtcNow - utc;
        if (delta < TimeSpan.Zero) delta = TimeSpan.Zero;
        if (delta.TotalMinutes < 1) return "刚刚";
        if (delta.TotalHours < 1) return $"{(int)delta.TotalMinutes} 分钟前";
        if (delta.TotalDays < 1) return $"{(int)delta.TotalHours} 小时前";
        return $"{(int)delta.TotalDays} 天前";
    }
}
