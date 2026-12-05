using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.CompilerServices;
using System.Windows.Data;
using System.Windows.Threading;
using DwgHealthAnalyzer.Core;
using DwgHealthAnalyzer.Reporting;
using static DwgHealthAnalyzer.Reporting.ReportLabels;

namespace DwgHealthAnalyzer.App;

internal sealed record Choice(string Code, string Name);

internal sealed record FindingRow(Finding Finding, RuleCoverage Coverage, Recommendation Recommendation)
{
    public string Id => Finding.RuleId;
    public string Title => Recommendation.Title;
    public string StatusLabel => Status(Finding.Status);
    public string ImpactLabel => Impact(Finding.Impact);
    public string CategoryLabel => Category(Id);
    public string ConfidenceLabel => Confidence(Finding.Confidence);
    public long ObjectCount => Finding.ObjectCount;
    public Metric? Primary => PrimaryMetric(Finding);
    public long? NumericValue => Primary?.Value;
    public string Value => Primary is { } metric ? $"{MetricName(metric.Name)}: {MetricValue(metric)}" : "—";
    public string CoverageLabel => $"{Status(Coverage.Status)} · {Reason(Coverage.Reason)}";
    public string Evidence => Recommendation.Evidence;
    public IEnumerable<string> Metrics => Finding.Metrics.Select(metric => $"{MetricName(metric.Name)}: {MetricValue(metric)}");
    public IEnumerable<string> Limitations => Finding.Limitations.Select(Reason);
    public IEnumerable<string> Objects => Finding.Objects.Select(item =>
        $"{item.Handle} · {item.Type} · {item.Layer ?? "—"} · {Space(item.Space)} · {item.Owner} {ObjectMeasurement(Id, item)}".TrimEnd());
    public IEnumerable<string> Groups => Finding.Groups.Select(item =>
        $"{Space(item.Space)} · {Dimension(item.Dimension)} · {item.Name}: {Number(item.Count)}");
    public string SamplesLabel => $"Примеры объектов: {Number(Finding.Objects.Length)} из {Number(Finding.ObjectCount)}";
    public string GroupsLabel => $"Группы: {Number(Finding.Groups.Length)} из {Number(Finding.GroupCount)}";
    public IEnumerable<string> Steps => Recommendation.Steps.Select((step, index) => $"{index + 1}. {step}");
    public string SourcesChecked => $"Источники проверены {Recommendation.SourceCheckedOn:dd.MM.yyyy}";
}

internal sealed class AnalysisViewModel : INotifyPropertyChanged, IDisposable
{
    private readonly WorkerSupervisor supervisor;
    private readonly ObservableCollection<FindingRow> rows = [];
    private readonly DispatcherTimer timer;
    private readonly Stopwatch elapsed = new();
    private AnalysisResult? result;
    private CancellationTokenSource? activeRun;
    private FindingRow? selectedFinding;
    private string? drawingPath;
    private string statusText = "Выберите или перетащите чертёж DWG.";
    private string elapsedText = "";
    private string statusFilter = "", categoryFilter = "", impactFilter = "", confidenceFilter = "";
    private bool incompleteOnly, exporting, disposed;

    public AnalysisViewModel(WorkerSupervisor supervisor)
    {
        this.supervisor = supervisor;
        Findings = CollectionViewSource.GetDefaultView(rows);
        Findings.Filter = item => item is FindingRow row && Matches(row);
        timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        timer.Tick += (_, _) => UpdateElapsed();
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    public ICollectionView Findings { get; }
    public string? DrawingPath { get => drawingPath; private set => Set(ref drawingPath, value); }
    public string StatusText { get => statusText; set { if (Set(ref statusText, value)) Changed(nameof(EmptyMessage)); } }
    public string ElapsedText { get => elapsedText; private set => Set(ref elapsedText, value); }
    public string ProfileId { get; set; } = "unknown";
    public bool IncludeAbsolutePaths { get; set; }
    public bool IsRunning => activeRun != null;
    public bool CanChoose => !IsRunning && !exporting;
    public bool CanAnalyze => CanChoose && DrawingPath != null;
    public bool CanExport => CanChoose && result != null;
    public bool HasReport => result != null;
    public string EmptyMessage => HasReport ? "Выберите находку, чтобы увидеть измерения и действия." : StatusText;
    public string FileSummary => result is { } report
        ? $"{report.Drawing.FormatName} ({report.Drawing.Format}) · {Profile(report.Profile.Id)} · {Number(report.Drawing.SizeBytes)} байт" : "";
    public string ModelCount => result is { } report ? Number(report.Drawing.ModelEntities) : "—";
    public string PaperCount => result is { } report ? Number(report.Drawing.PaperEntities) : "—";
    public string WarningCount => result is { } report ? Number(report.Findings.Count(finding => finding.Status is "warning" or "critical")) : "—";
    public string CoverageSummary => result is { } report
        ? $"Частичный анализ · покрытие неполное у {report.Coverage.Count(rule => rule.Status == "not_checked")} из {report.Coverage.Length} правил"
        : "";
    public string ReaderSummary => result is { } report
        ? $"Парсер: {Number(report.Drawing.ReaderWarnings)} предупреждений · {Number(report.Drawing.ReaderErrors)} ошибок"
        : "";
    public FindingRow? SelectedFinding
    {
        get => selectedFinding;
        set { if (Set(ref selectedFinding, value)) Changed(nameof(SelectedXrefs)); }
    }

    public IEnumerable<string> SelectedXrefs => SelectedFinding?.Id == "REF-001" && result != null
        ? result.Xrefs.Select(item =>
            $"{item.Name} · {XrefKind(item.Kind)} · {XrefPathKind(item.PathKind)} · {item.SavedPath ?? "—"} · {XrefStatus(item.LocalStatus)}")
        : [];

    public string StatusFilter { get => statusFilter; set { if (Set(ref statusFilter, value)) Findings.Refresh(); } }
    public string CategoryFilter { get => categoryFilter; set { if (Set(ref categoryFilter, value)) Findings.Refresh(); } }
    public string ImpactFilter { get => impactFilter; set { if (Set(ref impactFilter, value)) Findings.Refresh(); } }
    public string ConfidenceFilter { get => confidenceFilter; set { if (Set(ref confidenceFilter, value)) Findings.Refresh(); } }
    public bool IncompleteOnly { get => incompleteOnly; set { if (Set(ref incompleteOnly, value)) Findings.Refresh(); } }

    public Choice[] Profiles { get; } = [
        new("unknown", "Неизвестный"), new("2d", "2D"), new("3d", "3D")
    ];
    public Choice[] Statuses { get; } = [
        new("", "Все статусы"), .. new[] { "critical", "warning", "info", "passed", "not_checked", "not_applicable" }
            .Select(code => new Choice(code, Status(code)))
    ];
    public Choice[] Categories { get; } = [
        new("", "Все категории"), .. AnalysisProtocol.RuleIds.Select(Category).Distinct().Select(name => new Choice(name, name))
    ];
    public Choice[] Impacts { get; } = [
        new("", "Любое влияние"), .. new[] { "performance", "stability", "both", "compatibility" }
            .Select(code => new Choice(code, Impact(code)))
    ];
    public Choice[] Confidences { get; } = [
        new("", "Любая достоверность"), .. new[] { "confirmed", "suspected", "unknown" }
            .Select(code => new Choice(code, Confidence(code)))
    ];

    public bool SelectDrawing(string path)
    {
        if (!CanChoose)
            return false;
        if (!string.Equals(Path.GetExtension(path), ".dwg", StringComparison.OrdinalIgnoreCase))
        {
            StatusText = "Выберите один файл с расширением .dwg.";
            return false;
        }
        DrawingPath = Path.GetFullPath(path);
        ElapsedText = "";
        SetReport(null);
        StatusText = "Чертёж выбран. Можно начать диагностику.";
        return true;
    }

    public async Task AnalyzeAsync()
    {
        if (!CanAnalyze || DrawingPath is not { } path)
            return;

        using var run = new CancellationTokenSource();
        activeRun = run;
        string profile = ProfileId;
        RefreshActions();
        StatusText = "Запуск анализа…";
        elapsed.Restart();
        timer.Start();
        UpdateElapsed();
        var progress = new Progress<string>(_ =>
        {
            if (activeRun == run && !run.IsCancellationRequested)
                StatusText = "Чтение чертежа и проверка правил…";
        });
        try
        {
            var report = await Task.Run(() => supervisor.AnalyzeAsync(path, progress, run.Token, profile));
            if (!disposed)
            {
                SetReport(report);
                StatusText = "Диагностика завершена.";
            }
        }
        catch (OperationCanceledException) { StatusText = "Диагностика отменена."; }
        catch (WorkerFailure failure)
        {
            StatusText = failure.Code switch
            {
                "timeout" => "Истекло время анализа.",
                "legacy_format" => $"Обнаружен {DwgFormats.DisplayName(failure.DetectedFormat!)} ({failure.DetectedFormat}). " +
                    "Минимум — DWG AutoCAD 2000/2000i/2002 (AC1015). Используйте копию в поддерживаемом формате.",
                "unsupported_format" => $"Обнаружен неподдерживаемый код DWG {failure.DetectedFormat}.",
                "unknown_format" => "Заголовок не распознан как DWG. Проверьте тип выбранного файла.",
                "reader_failed" when failure.DetectedFormat is { } format =>
                    $"Распознан {DwgFormats.DisplayName(format)} ({format}), но модель прочитать не удалось.",
                "reader_failed" => "Не удалось прочитать модель чертежа.",
                "source_missing" => "Выбранный файл больше не доступен.",
                "source_access" => "Нет доступа к выбранному файлу.",
                "source_busy" => "Чертёж открыт для записи. Выберите сохранённую копию.",
                "short_header" => "В файле нет полного заголовка DWG.",
                "non_local_source" or "reparse_source" => "Выберите локальный DWG без перенаправления пути.",
                "output_limit" => "Размер результата превысил допустимый предел.",
                "memory_exhausted" => "Для анализа не хватило памяти.",
                _ => $"Анализ завершился без результата ({failure.Code})."
            };
        }
        finally
        {
            timer.Stop();
            elapsed.Stop();
            UpdateElapsed();
            activeRun = null;
            RefreshActions();
        }
    }

    public void Cancel()
    {
        if (activeRun is { IsCancellationRequested: false } run)
        {
            StatusText = "Отменяю диагностику…";
            run.Cancel();
        }
    }

    public async Task<bool> ExportAsync(string destination, ReportFormat format)
    {
        if (!CanExport || result is not { } report)
            return false;
        exporting = true;
        RefreshActions();
        try
        {
            bool includePaths = IncludeAbsolutePaths;
            await Task.Run(() => ReportExport.SaveNewAsync(destination, format, report, includePaths));
            StatusText = $"Отчёт сохранён: {Path.GetFileName(destination)}";
            return true;
        }
        catch (IOException) when (File.Exists(destination))
        {
            StatusText = "Файл уже существует. Выберите другое имя отчёта.";
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
        {
            StatusText = "Не удалось сохранить отчёт. Проверьте имя файла и доступ к папке.";
        }
        finally
        {
            exporting = false;
            RefreshActions();
        }
        return false;
    }

    public void Dispose()
    {
        disposed = true;
        timer.Stop();
        activeRun?.Cancel();
    }

    private bool Matches(FindingRow row) =>
        (string.IsNullOrEmpty(StatusFilter) || row.Finding.Status == StatusFilter) &&
        (string.IsNullOrEmpty(CategoryFilter) || row.CategoryLabel == CategoryFilter) &&
        (string.IsNullOrEmpty(ImpactFilter) || row.Finding.Impact == ImpactFilter) &&
        (string.IsNullOrEmpty(ConfidenceFilter) || row.Finding.Confidence == ConfidenceFilter) &&
        (!IncompleteOnly || row.Coverage.Status == "not_checked");

    private void SetReport(AnalysisResult? report)
    {
        result = report;
        SelectedFinding = null;
        rows.Clear();
        if (report != null)
        {
            var coverage = report.Coverage.ToDictionary(entry => entry.RuleId, StringComparer.Ordinal);
            var recommendations = report.Recommendations.ToDictionary(entry => entry.RecommendationId, StringComparer.Ordinal);
            foreach (var finding in report.Findings)
                rows.Add(new(finding, coverage[finding.RuleId], recommendations[finding.RecommendationId]));
            SelectedFinding = Findings.Cast<FindingRow>().FirstOrDefault();
        }
        foreach (var property in new[] { nameof(HasReport), nameof(EmptyMessage), nameof(FileSummary), nameof(ModelCount),
            nameof(PaperCount), nameof(WarningCount), nameof(CoverageSummary), nameof(ReaderSummary), nameof(SelectedXrefs) })
            Changed(property);
        RefreshActions();
    }

    private void UpdateElapsed() => ElapsedText = elapsed.Elapsed.ToString(@"hh\:mm\:ss");
    private void RefreshActions()
    {
        Changed(nameof(IsRunning));
        Changed(nameof(CanChoose));
        Changed(nameof(CanAnalyze));
        Changed(nameof(CanExport));
    }

    private void Changed(string property) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(property));
    private bool Set<T>(ref T field, T value, [CallerMemberName] string property = "")
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
            return false;
        field = value;
        Changed(property);
        return true;
    }
}
