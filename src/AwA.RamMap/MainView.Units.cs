using AwA.Arc;
using AwAUI.Platform;

namespace AwA.RamMap;

internal sealed partial class MainView
{
    private async Task ToggleUnitAsync()
    {
        if (busy || tables is not { } currentTables || Root?.Host?.Dispatcher is not { } dispatcher) return;
        var snapshot = currentTables.Snapshot;
        var nextUnit = settings.Unit == MemoryUnit.MiB ? MemoryUnit.GiB : MemoryUnit.MiB;
        bool includeFiles = snapshot.WorkingSets is not null || snapshot.PageMap?.FilePaths is not null;
        busy = true;
        Invalidate();
        var progress = notifications.Show(new ToastOptions
        {
            Title = $"正在切换到 {MemoryUnits.Label(nextUnit)}…", DurationMs = 0, Dismissible = false
        });
        SnapshotTables? converted = null;
        string? failure = null;
        try
        {
            converted = await Task.Run(() => SnapshotTables.FromSnapshot(snapshot, includeFiles, nextUnit));
        }
        catch (Exception ex) { failure = $"切换显示单位失败：{ex.Message}"; }
        dispatcher.Post(() =>
        {
            if (!IsMounted) return;
            if (converted is not null)
            {
                tables = converted;
                settings.Unit = nextUnit;
                filteredProcesses = converted.FilterProcesses(processQuery);
                UpdateFileRows();
                if (selection is not null) SetBatch(Math.Min(batch, Math.Max(0, selection.BatchCount - 1)));
                tableFindHits = TableSearch.Find(CurrentFindRows(), CurrentFindQuery(), settings.TableSort(current.Name));
                settings.Save(window, current.Name);
            }
            busy = false;
            notifications.Dismiss(progress);
            if (failure is not null) notifications.Show(failure, tone: ToastTone.Danger, durationMs: 0);
            else if (converted is not null) notifications.Show($"显示单位：{MemoryUnits.Label(nextUnit)}", tone: ToastTone.Success);
            Invalidate();
        });
    }
}
