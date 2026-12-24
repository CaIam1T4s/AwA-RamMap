using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using AwAUI.UI;

namespace AwA.RamMap;

// 仅编入独立的 Debug 测试程序。操作和读取 Arc 节点都回到 UI 线程，等待时不阻塞渲染。
internal sealed partial class MainView
{
    [DllImport("user32.dll")] private static extern bool SetWindowPos(nint hwnd, nint after, int x, int y, int w, int h, uint flags);
    [DllImport("user32.dll")] private static extern bool PostMessageW(nint hwnd, uint msg, nint w, nint l);
    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(nint hwnd);
    [DllImport("user32.dll")] private static extern bool ClientToScreen(nint hwnd, ref System.Drawing.Point point);

    private static IEnumerable<Element> Walk(Element element)
    {
        yield return element;
        foreach (var child in element.ElementChildren)
            foreach (var descendant in Walk(child)) yield return descendant;
    }

    private Element UiHost => (ShowingFileTree ? fileTreeHost.Current : viewport.Container.Current)
        ?? throw new InvalidOperationException("Missing table host");

    private IEnumerable<Element> Slots(string name)
    {
        var root = UiHost;
        while (root.Parent is Element parent) root = parent;
        return Walk(root).Where(e => e.GetAttribute("data-slot") == "arc-" + name);
    }

    private Element Slot(string name) => Slots(name).FirstOrDefault() ?? throw new InvalidOperationException(name);

    // 只计当前线程的稳态调用，不包括首次构建、测试调度和渲染器。
    private static long BytesPerCall(Action action)
    {
        for (int i = 0; i < 5; i++) action();
        long start = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 100; i++) action();
        return (GC.GetAllocatedBytesForCurrentThread() - start) / 100;
    }

    private async Task RunUiChecksAsync()
    {
        var dispatcher = Root!.Host!.Dispatcher!;
        if (startupSnapshot is null || Path.GetFileName(startupSnapshot) != "first.awaram") return;
        string directory = Path.GetDirectoryName(Path.GetFullPath(startupSnapshot))!;
        string report = Path.Combine(directory, "ui.json");
        var steps = new List<string>();
        var allocations = new Dictionary<string, long>();
        string stage = "startup";
        string detail = "";
        nint hwnd = 0;
        double scale = 1;
        void Save(bool passed)
        {
            using var stream = File.Create(report);
            using var json = new Utf8JsonWriter(stream, new() { Indented = true });
            json.WriteStartObject();
            json.WriteBoolean("passed", passed);
            json.WriteString("stage", stage);
            json.WriteString("detail", detail);
            json.WriteStartObject("steadyBytesPerCall");
            foreach (var (name, bytes) in allocations) json.WriteNumber(name, bytes);
            json.WriteEndObject();
            json.WriteStartArray("steps");
            foreach (var step in steps) json.WriteStringValue(step);
            json.WriteEndArray();
            json.WriteEndObject();
        }
        async Task<bool> Ui(Func<bool> test)
        {
            var done = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            dispatcher.Post(() =>
            {
                try { done.SetResult(test()); }
                catch (Exception e) { done.SetException(e); }
            });
            return await done.Task.WaitAsync(TimeSpan.FromSeconds(10));
        }
        async Task Step(string name, Action action, Func<bool> ready)
        {
            stage = name;
            detail = "";
            Save(false);
            await Ui(() => { action(); return true; });
            var timer = Stopwatch.StartNew();
            int stable = 0;
            while (stable < 2)
            {
                await Task.Delay(120);
                stable = await Ui(() => !busy && ready()) ? stable + 1 : 0;
                if (timer.Elapsed.TotalSeconds > 10) throw new TimeoutException(name);
            }
            steps.Add(name);
        }
        int Px(double logical) => (int)Math.Round(logical * scale);
        void Send(uint message, int w, int l)
        {
            if (!PostMessageW(hwnd, message, w, l)) throw new InvalidOperationException("PostMessage");
        }
        void Click(Element element)
        {
            var rect = element.GetBoundingClientRect();
            int point = Px(rect.Left + rect.Width / 2) | (Px(rect.Top + rect.Height / 2) << 16);
            Send(0x200, 0, point);
            Send(0x201, 1, point);
            Send(0x202, 0, point);
        }
        Task Tab(MemoryPage page) => Step("tab:" + page.Name,
            () => Click(Slots("tabs-trigger").ElementAt(Array.IndexOf(MemoryPage.All, page))),
            () => current == page && (ShowingFileTree ? Slots("tree-table-row").Any() : Slots("table-row").Any()));
        Task Resize(int width, int height) => Step($"{current.Name}:{width}x{height}", () =>
        {
            if (!SetWindowPos(hwnd, 0, 0, 0, Px(width), Px(height), 0x16)) throw new InvalidOperationException("SetWindowPos");
        }, () =>
        {
            var host = UiHost.GetBoundingClientRect();
            var body = Slot(ShowingFileTree ? "tree-table-viewport" : "table-body").GetBoundingClientRect();
            double bottom = Slots("pagination-next").FirstOrDefault()?.GetBoundingClientRect().Top ?? height - 40;
            detail = $"client={window.ClientSize.Width}x{window.ClientSize.Height}, host={host}, body={body}, limit={bottom}";
            if (Math.Abs(window.ClientSize.Width - width) > 1 || Math.Abs(window.ClientSize.Height - height) > 1 ||
                host.Width < width - 70 || host.Height < 80 || host.Bottom > bottom + 1 || bottom - host.Bottom > 26 ||
                body.Bottom > host.Bottom + 2 || body.Height <= 0) return false;
            if (ShowingFileTree) return Slots("tree-table-row").Any() && (branchPages is null || host.Bottom - body.Bottom < 20);
            var header = Slot("table-header");
            var cells = Slots("table-row").First().ElementChildren;
            return Math.Abs(body.Bottom - host.Bottom) < 3 && header.ElementChildren.Count == cells.Count &&
                header.ElementChildren.Zip(cells).All(pair => Math.Abs(pair.First.BoundingRect.Width - pair.Second.BoundingRect.Width) < 2);
        });
        void Wheel(bool tree)
        {
            var rect = Slot(tree ? "tree-table-viewport" : "table-body").GetBoundingClientRect();
            var pt = new System.Drawing.Point(Px(rect.Left + 90), Px(rect.Top + rect.Height / 2));
            Send(0x200, 0, pt.X | (pt.Y << 16));
            if (!ClientToScreen(hwnd, ref pt)) throw new InvalidOperationException("ClientToScreen");
            Send(0x20a, -12000 << 16, (pt.X & 65535) | (pt.Y << 16));
        }
        Task End(string id, bool tree = false) => Step("end:" + id, () => Wheel(tree), () =>
        {
            var body = Slot(tree ? "tree-table-viewport" : "table-body").GetBoundingClientRect();
            var row = Slots(tree ? "tree-table-row" : "table-row").Last();
            var rect = row.GetBoundingClientRect();
            detail = $"last={row.GetAttribute("data-row-id")}, rect={rect}, body={body}, offset={Slot(tree ? "tree-table-viewport" : "table-body").ScrollController.OffsetY}";
            if (row.GetAttribute("data-row-id") == id && rect.Bottom <= body.Bottom + 2 && rect.Top >= body.Top) return true;
            // 虚拟表更新占位行后，滚动范围可能还会变化。
            Wheel(tree);
            return false;
        });
        try
        {
            await Step("open:first", () => { }, () =>
            {
                using var process = Process.GetCurrentProcess();
                hwnd = process.MainWindowHandle;
                scale = GetDpiForWindow(hwnd) / 96d;
                return hwnd != 0 && scale > 0 && selection?.Count == 800 && snapshotName == "first.awaram";
            });
            foreach (var page in MemoryPage.All)
            {
                await Tab(page);
                await Resize(560, 520);
                if (page == MemoryPage.Pages) await End("0x00000000000FF000");
                if (page == MemoryPage.Processes) await End("80");
                if (page == MemoryPage.Priority) await End("7");
                if (page == MemoryPage.Ranges) await End("total");
                if (page == MemoryPage.Files) await End(@"C:\fixture\beta.bin");
                if (page == MemoryPage.Pool) await End("Test");
                await Resize(1280, 900);
                await Resize(1120, 796);
            }
            await Step("tree:expand", () =>
            {
                var row = Slots("tree-table-row").Single(e => e.GetAttribute("data-row-id") == "state-1-6");
                Click(Walk(row).First(e => e.GetAttribute("aria-label") is not null));
            }, () => branchPages?.Count == 600 && Slots("pagination-next").Any());
            await Resize(560, 520);
            await End("page-255", true);
            await Resize(1120, 796);
            for (int n = 1; n <= 2; n++)
                await Step("tree:next" + n, () => Click(Slot("pagination-next")), () => fileBatch == n);
            await End("page-599", true);
            await Tab(MemoryPage.Files);
            await Step("tree:other-file", () => Click(Slots("table-row").Last().ElementChildren[0]),
                () => ShowingFileTree && selectedFile == @"C:\fixture\beta.bin" && fileBranch is null && fileBatch == 0);
            await Tab(MemoryPage.Files);
            await Step("tree:restore", () => Click(Slots("table-row").First().ElementChildren[0]),
                () => branchPages?.Count == 600 && fileBatch == 2 && Slots("pagination-prev").Any());
            await Step("tree:previous", () => Click(Slot("pagination-prev")), () => fileBatch == 1);
            await Tab(MemoryPage.Ranges);
            await Step("single", () => Click(Slots("table-row").Single(e => e.GetAttribute("data-row-id") == "total").ElementChildren[0]),
                () => tableFindSelectedId == "total" && Slots("table-row").Any(e => e.GetAttribute("aria-selected") == "true"));
            await Tab(MemoryPage.Processes);
            await Step("sort:pid", () => Click(Slot("table-header").ElementChildren[2]), () => EffectiveTableSort()?.Key == "PID");
            await Step("sort:descending", () => Click(Slot("table-header").ElementChildren[2]),
                () => EffectiveTableSort()?.Descending == true && Slots("table-row").First().GetAttribute("data-row-id") == "80");
            await Step("filter", () =>
            {
                Click(searchHost.Current!);
                foreach (char ch in "worker1") Send(0x102, ch, 1);
            }, () => filteredProcesses?.Length == 10 && Slots("table-row").Count() == 10);
            await Step("find", () => { Send(0x100, 0x72, 1); Send(0x101, 0x72, 1); }, () => tableFindSelectedId == "19");
            await Step("find:next", () => NavigateTableFind(1), () => tableFindSelectedId == "18");
            void ToggleMulti() => Click(Walk(UiHost.Parent!.ElementChildren[0]).First(e => e.GetAttribute("data-slot") == "arc-button"));
            await Step("multi", ToggleMulti, () => multiSelectTables && Slots("table-select-all").Any());
            await Step("select-all", () => Click(Slot("table-select-all")), () => SelectedTableIds.Count == 10);
            await Step("steady:table", () =>
            {
                allocations["find"] = BytesPerCall(() => FindTableRows(CurrentFindRows()));
                allocations["prune"] = BytesPerCall(() => PruneSelectedTableIds(CurrentFindRows()));
                allocations["layout"] = BytesPerCall(() => UpdateSize(Root!));
                if (allocations.Values.Any(bytes => bytes > 128))
                    throw new InvalidOperationException("Repeated table work exceeded the allocation budget.");
            }, () => SelectedTableIds.Count == 10 && FindTableRows(CurrentFindRows()).Length == 10);
            await Resize(560, 520);
            await Resize(1120, 796);
            await Step("exit-multi", ToggleMulti, () => !multiSelectTables && !Slots("table-select-all").Any());
            await Step("find:resort", () => Click(Slot("table-header").ElementChildren[2]),
                () => EffectiveTableSort() is null && FindTableRows(CurrentFindRows())[0].SourceIndex == 0);
            await Step("clear", () => SetProcessQuery(""), () => filteredProcesses?.Length == 80);
            await Tab(MemoryPage.Pages);
            await Step("physical:next", () => Click(Slot("pagination-next")), () => batch == 1 && pageRows[0].Id == "0x0000000000100000");
            await Step("physical:file", () => FindPages("alpha.bin"), () => selection?.Count == 600 && selectedPageOrdinal == 0);
            var firstGroup = pageRows;
            await Step("physical:same-batch", () => NavigateFind(1), () => selectedPageOrdinal == 1 && pageRows == firstGroup &&
                Slots("table-row").Any(e => e.GetAttribute("data-row-id") == "0x0000000000001000" && e.GetAttribute("aria-selected") == "true"));
            await Step("physical:first", () => NavigateFind(-1), () => selectedPageOrdinal == 0 && pageRows == firstGroup);
            await Step("physical:wrap-back", () => NavigateFind(-1), () => batch == 2 && pageRows != firstGroup && selectedPageOrdinal == 599 &&
                Slots("table-row").Any(e => e.GetAttribute("data-row-id") == "0x00000000002C7000" && e.GetAttribute("aria-selected") == "true"));
            await Step("physical:wrap-next", () => { Send(0x100, 0x72, 1); Send(0x101, 0x72, 1); },
                () => batch == 0 && selectedPageOrdinal == 0 && Slots("table-row").First().GetAttribute("aria-selected") == "true");
            await Step("physical:find", () => FindPages("tag:Test"), () => selection?.Count == 12 && selectedPageOrdinal == 0);
            await Step("open:second", () => _ = RunAsync(Operation.Open, openPath: Path.Combine(directory, "second.rmp")),
                () => snapshotName == "second.rmp" && tables?.Snapshot.ImportedFromRamMap == true && selection?.Count == 12 &&
                    selection.Search is null && batch == 0 && selectedPageOrdinal == -1 && expandedFileStates.Count == 0);
            await Tab(MemoryPage.Processes);
            await Step("isolation", () => { }, () => Slots("table-row").Single().GetAttribute("data-row-id") == "999" && SelectedTableIds.Count == 0);
            stage = "complete";
            detail = "";
            Save(true);
            Environment.Exit(0);
        }
        catch (Exception ex)
        {
            detail += " " + ex.Message;
            Save(false);
            Environment.Exit(1);
        }
    }
}
