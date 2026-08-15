using System.Collections.ObjectModel;
using System.Windows;
using HardcoreRollback.Core.Models;
using HardcoreRollback.Core.Services;

namespace HardcoreRollback.App.ViewModels;

/// <summary>Display wrapper for a <see cref="SnapshotInfo"/>.</summary>
public sealed class SnapshotItem
{
    public SnapshotItem(SnapshotInfo snapshot)
    {
        Snapshot = snapshot;
        ShortId = snapshot.ShortId;
        TimeLocal = snapshot.Time.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss");
        TriggerText = snapshot.Trigger is null ? "未知" : snapshot.Trigger == "trigger:auto" ? "自动" : "手动";
        SafetyText = snapshot.Safety switch
        {
            SnapshotSafety.Safe => "安全",
            SnapshotSafety.Incomplete => "不完整",
            _ => "未知",
        };
    }

    public SnapshotInfo Snapshot { get; }
    public string ShortId { get; }
    public string TimeLocal { get; }
    public string TriggerText { get; }
    public string SafetyText { get; }
}

public sealed class HistoryViewModel : ObservableObject
{
    private readonly AppServices _svc;
    private readonly WorldProfile _profile;
    private readonly WorldLockDetector _lockDetector = new();

    private SnapshotItem? _selected;
    private string _statusText = "正在加载…";

    public HistoryViewModel(AppServices services, WorldProfile profile)
    {
        _svc = services;
        _profile = profile;
        RefreshCommand = new AsyncRelayCommand(_ => RefreshAsync());
        RestoreCommand = new AsyncRelayCommand(_ => RestoreAsync(), _ => Selected is not null && _svc.Restore is not null);
        _ = RefreshAsync();
    }

    public ObservableCollection<SnapshotItem> Snapshots { get; } = new();

    public SnapshotItem? Selected
    {
        get => _selected;
        set { if (SetProperty(ref _selected, value)) RestoreCommand.RaiseCanExecuteChanged(); }
    }

    public string StatusText { get => _statusText; private set => SetProperty(ref _statusText, value); }

    public AsyncRelayCommand RefreshCommand { get; }
    public AsyncRelayCommand RestoreCommand { get; }

    private async Task RefreshAsync()
    {
        if (_svc.Restic is null)
        {
            StatusText = "restic 不可用。";
            return;
        }

        StatusText = "正在读取快照…";
        try
        {
            var history = _svc.History.Load(_profile.Id);
            var snapshots = await _svc.Restic.ListSnapshotsAsync(_profile, history);
            var ordered = snapshots.OrderByDescending(s => s.Time);

            Snapshots.Clear();
            foreach (var s in ordered)
                Snapshots.Add(new SnapshotItem(s));

            StatusText = $"共 {Snapshots.Count} 个快照。";
        }
        catch (Exception ex)
        {
            AppLogger.Error("读取快照失败。", ex);
            StatusText = "读取快照失败：" + ex.Message;
        }
    }

    private async Task RestoreAsync()
    {
        if (Selected is null || _svc.Restore is null) return;

        // First confirmation layer (§20.4).
        var msg1 = $"你将把「{_profile.DisplayName}」恢复到 {Selected.TimeLocal}。\n" +
                   "当前世界不会立即删除，而会保留为 rollback-old 安全副本。";
        if (MessageBox.Show(msg1, "确认恢复", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
            return;

        // Second layer: detect whether the world is still loaded. No force-restore option.
        var lockState = _lockDetector.Detect(_profile.WorldPath);
        if (lockState != WorldLockDetector.WorldState.Unlocked)
        {
            MessageBox.Show("当前世界仍可能被 Minecraft 加载，请先退回标题界面后重试。",
                "无法恢复", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        StatusText = "正在恢复（阶段1：恢复到 staging，可取消）…";
        var progress = new Progress<string>(m => StatusText = m);
        RestoreResult result;
        try
        {
            result = await _svc.Restore.RestoreAsync(_profile, Selected.Snapshot.Id, progress, CancellationToken.None);
        }
        catch (Exception ex)
        {
            AppLogger.Error("恢复抛异常。", ex);
            StatusText = "恢复失败：" + ex.Message;
            MessageBox.Show("恢复失败：" + ex.Message, "HardcoreRollback", MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }

        if (result.Success)
        {
            StatusText = "恢复成功。原世界安全副本保留在：" + result.OldPath;
            MessageBox.Show($"恢复成功。\n原世界安全副本保留在：\n{result.OldPath}",
                "恢复完成", MessageBoxButton.OK, MessageBoxImage.Information);
            await RefreshAsync();
        }
        else
        {
            StatusText = result.ErrorMessage ?? "恢复失败。";
            MessageBox.Show(StatusText, "恢复失败", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }
}
