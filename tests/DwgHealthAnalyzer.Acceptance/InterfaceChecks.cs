using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using DwgHealthAnalyzer.App;
using DwgHealthAnalyzer.Core;
using DwgHealthAnalyzer.Reporting;

internal static class InterfaceChecks
{
    internal static async Task Run(string directory, AnalysisResult report, string worker, string dwg, string xref)
    {
        await CheckExport(directory, report, dwg, xref);
        await RunOnDispatcher(async () =>
        {
            string html = Path.Combine(directory, "Интерфейс.html");
            string json = Path.Combine(directory, "Интерфейс.json");
            string picked = dwg;
            var window = TestWindow(new WorkerSupervisor(worker, WorkerLimits.Default),
                () => picked, format => format == ReportFormat.Html ? html : json);
            try
            {
                window.Show();
                await YieldUi();
                Click(window, "ChooseButton");
                Require(Control<TextBox>(window, "DrawingPathBox").Text == dwg, "WPF selection and Unicode");
                Control<ComboBox>(window, "ProfilePicker").SelectedValue = "2d";
                Click(window, "AnalyzeButton");
                var grid = Control<DataGrid>(window, "FindingsGrid");
                await Until(() => grid.Items.Count == AnalysisProtocol.RuleIds.Count &&
                    Control<Button>(window, "HtmlButton").IsEnabled);
                Require(grid.EnableRowVirtualization && grid.EnableColumnVirtualization, "WPF table virtualization options");

                var filter = Control<CheckBox>(window, "CoverageFilter");
                filter.IsChecked = true;
                await YieldUi();
                Require(grid.Items.Count is > 0 and < 14 &&
                    grid.Items.Cast<FindingRow>().All(row => row.Coverage.Status == "not_checked"),
                    "WPF coverage filter");
                filter.IsChecked = false;
                var picker = Control<ComboBox>(window, "StatusPicker");
                picker.SelectedValue = "info";
                await YieldUi();
                Require(grid.Items.Count is > 0 and < 14 && grid.Items.Cast<FindingRow>().All(row => row.Finding.Status == "info"),
                    "WPF status filter");
                picker.SelectedValue = "";
                grid.Items.SortDescriptions.Add(new SortDescription(nameof(FindingRow.NumericValue), ListSortDirection.Descending));
                var numbers = grid.Items.Cast<FindingRow>().Select(row => row.NumericValue).ToArray();
                Require(numbers.SequenceEqual(numbers.OrderDescending()), "WPF numeric sort");

                var reference = grid.Items.Cast<FindingRow>().Single(row => row.Id == "REF-001");
                grid.SelectedItem = reference;
                Control<TabItem>(window, "RecommendationTab").IsSelected = true;
                await YieldUi();
                Require(Control<TextBlock>(window, "FindingTitle").Text == reference.Title &&
                    Control<ItemsControl>(window, "RecommendationSteps").Items.Count >= 2 &&
                    reference.Recommendation.Commands.Any(command => command.Command == "_EXTERNALREFERENCES"),
                    "WPF recommendation and command on the selected finding");

                Click(window, "HtmlButton");
                await Until(() => File.Exists(html) && Control<Button>(window, "JsonButton").IsEnabled);
                Click(window, "JsonButton");
                await Until(() => File.Exists(json) && Control<Button>(window, "JsonButton").IsEnabled);
                var parsed = JsonSerializer.Deserialize<AnalysisResult>(await File.ReadAllTextAsync(json), AnalysisProtocol.Json);
                Require(parsed is { SchemaVersion: AnalysisProtocol.SchemaVersion, Profile.Id: "2d" } &&
                    parsed.Findings.Length == 14 && (await File.ReadAllTextAsync(html)).Contains(reference.Title),
                    "WPF HTML and JSON exports from the selected profile");

                Click(window, "JsonButton");
                await Until(() => Control<TextBlock>(window, "RunStatus").Text.Contains("уже существует"));
                Require(grid.Items.Count == 14 && Control<Button>(window, "HtmlButton").IsEnabled,
                    "WPF keeps report after export error");

                picked = Path.Combine(directory, "legacy.dwg");
                File.WriteAllText(picked, "AC1014");
                Click(window, "ChooseButton");
                Click(window, "AnalyzeButton");
                var empty = Control<TextBlock>(window, "EmptyState");
                await Until(() => empty.Text.Contains("AC1014") && Control<Button>(window, "AnalyzeButton").IsEnabled);
                Require(empty.IsVisible && empty.Text.Contains("AC1015") && grid.Items.Count == 0,
                    "WPF clearly shows detected legacy format and minimum format");
            }
            finally { window.Close(); }

            string pidFile = Path.Combine(directory, "sleep.dwg");
            var blocked = TestWindow(new WorkerSupervisor(Environment.ProcessPath!, WorkerLimits.Default),
                () => pidFile, _ => null);
            try
            {
                blocked.Show();
                await YieldUi();
                Click(blocked, "ChooseButton");
                Click(blocked, "AnalyzeButton");
                await Until(() => File.Exists(pidFile) && new FileInfo(pidFile).Length > 0);
                Require(Control<Button>(blocked, "CancelButton").IsEnabled &&
                    !Control<Button>(blocked, "AnalyzeButton").IsEnabled, "WPF Dispatcher responds while worker is blocked");
                Click(blocked, "CancelButton");
                await Until(() => Control<TextBlock>(blocked, "RunStatus").Text == "Диагностика отменена." &&
                    Control<Button>(blocked, "AnalyzeButton").IsEnabled);
                int pid = int.Parse(await File.ReadAllTextAsync(pidFile));
                try
                {
                    using var child = Process.GetProcessById(pid);
                    await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
                }
                catch (ArgumentException) { }
                Require(true, "WPF cancellation stops the child process");
            }
            finally { blocked.Close(); }
        });
    }

    private static async Task CheckExport(string directory, AnalysisResult report, string dwg, string xref)
    {
        const string probe = "<img src=x onerror=alert(1)>";
        const string abs = @"C:\Проекты\Деталь.dwg";
        const string unapproved = "https://help.autodesk.com/cloudhelp/2027/unreviewed";
        var first = report.Recommendations[0];
        var contaminated = report with
        {
            Drawing = report.Drawing with { Name = probe },
            Xrefs = [new("A", probe, "attach", abs, "absolute", "found"),
                new("B", "Неоднозначный путь", "overlay", @"C:\hidden.dwg", "relative", "not_checked")],
            Recommendations = [first with { ReferenceUrls = [unapproved] }, .. report.Recommendations.Skip(1)]
        };
        var html = Path.Combine(directory, "safe.html");
        await ReportExport.SaveNewAsync(html, ReportFormat.Html, contaminated);
        string rendered = await File.ReadAllTextAsync(html);
        Require(!rendered.Contains("<img") && rendered.Contains("&lt;img") && !rendered.Contains("<script") &&
            !rendered.Contains(unapproved) && rendered.Contains("href=\"https://help.autodesk.com/"),
            "HTML escapes input and links only to reviewed sources");
        Require(!rendered.Contains(abs) && !rendered.Contains("hidden.dwg"), "HTML hides absolute paths by default");

        var optIn = Path.Combine(directory, "opt-in.html");
        await ReportExport.SaveNewAsync(optIn, ReportFormat.Html, contaminated, includeAbsolutePaths: true);
        Require((await File.ReadAllTextAsync(optIn)).Contains(abs), "HTML includes paths after opt-in");

        var json = Path.Combine(directory, "opt-in.json");
        await ReportExport.SaveNewAsync(json, ReportFormat.Json, contaminated, includeAbsolutePaths: true);
        var parsed = JsonSerializer.Deserialize<AnalysisResult>(await File.ReadAllTextAsync(json), AnalysisProtocol.Json);
        Require(parsed?.Xrefs[0].SavedPath == abs, "JSON includes paths after opt-in");

        await Reject<ArgumentException>(() => ReportExport.SaveNewAsync(dwg, ReportFormat.Json, report));
        await Reject<ArgumentException>(() => ReportExport.SaveNewAsync(xref, ReportFormat.Html, report));
        await Reject<ArgumentException>(() => ReportExport.SaveNewAsync(html + ":stream.json", ReportFormat.Json, report));
        var dependency = Path.Combine(directory, "source-copy.dwg");
        var alias = Path.Combine(directory, "dependency.json");
        File.Copy(dwg, dependency);
        if (!CreateHardLinkW(alias, dependency, IntPtr.Zero))
            throw new Win32Exception(Marshal.GetLastPInvokeError());

        await Reject<IOException>(() => ReportExport.SaveNewAsync(alias, ReportFormat.Json, report));
        await Reject<IOException>(() => ReportExport.SaveNewAsync(html, ReportFormat.Html, report));
        Require(File.ReadAllBytes(dependency).SequenceEqual(File.ReadAllBytes(dwg)) &&
            await File.ReadAllTextAsync(html) == rendered &&
            !Directory.EnumerateFiles(directory, ".dwg-health-*.tmp").Any(),
            "export rejects DWG, aliases and existing reports without leaving temporary files");
    }

    private static MainWindow TestWindow(WorkerSupervisor supervisor, Func<string?> pick, Func<ReportFormat, string?> save) =>
        new(supervisor, pick, save) { ShowInTaskbar = false, ShowActivated = false, Opacity = 0 };

    private static T Control<T>(MainWindow window, string name) where T : class =>
        window.FindName(name) as T ?? throw new InvalidOperationException("Missing control: " + name);

    private static void Click(MainWindow window, string name)
    {
        var button = Control<Button>(window, name);
        if (!button.IsEnabled)
            throw new InvalidOperationException("Disabled control: " + name);
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }

    private static async Task Until(Func<bool> condition)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        while (!condition())
            await Task.Delay(20, limit.Token);
    }

    private static async Task YieldUi() => await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);

    private static Task RunOnDispatcher(Func<Task> test)
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            dispatcher.InvokeAsync(async () =>
            {
                try { await test(); completion.SetResult(); }
                catch (Exception error) { completion.SetException(error); }
                finally { dispatcher.BeginInvokeShutdown(DispatcherPriority.Normal); }
            });
            Dispatcher.Run();
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return completion.Task.WaitAsync(TimeSpan.FromSeconds(65));
    }

    private static async Task Reject<T>(Func<Task> action) where T : Exception
    {
        try { await action(); }
        catch (T) { return; }
        throw new InvalidOperationException("Expected " + typeof(T).Name);
    }

    private static void Require(bool condition, string name)
    {
        if (!condition)
            throw new InvalidOperationException("Failed " + name);
        Console.WriteLine("PASS " + name);
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateHardLinkW(string fileName, string existingFileName, IntPtr securityAttributes);
}
