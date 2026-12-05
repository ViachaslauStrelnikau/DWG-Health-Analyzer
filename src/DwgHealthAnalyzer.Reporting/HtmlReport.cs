using System.Text;
using System.Text.Encodings.Web;
using System.Text.Unicode;
using DwgHealthAnalyzer.Core;
using static DwgHealthAnalyzer.Reporting.ReportLabels;

namespace DwgHealthAnalyzer.Reporting;

public static class HtmlReport
{
    private static readonly HtmlEncoder Encoder = HtmlEncoder.Create(UnicodeRanges.All);

    public static async Task WriteAsync(Stream destination, AnalysisResult report, bool includeAbsolutePaths = false,
        CancellationToken cancellationToken = default)
    {
        await using var writer = new StreamWriter(destination, new UTF8Encoding(false), leaveOpen: true);
        var text = new StringBuilder(16384);
        var byRule = report.Coverage.ToDictionary(entry => entry.RuleId, StringComparer.Ordinal);
        var recommendations = report.Recommendations.ToDictionary(entry => entry.RecommendationId, StringComparer.Ordinal);
        text.Append("""
            <!doctype html>
            <html lang="ru"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1">
            <title>DWG Health Analyzer · Отчёт</title>
            <style>
            :root{font:16px/1.5 system-ui,sans-serif;color:#142536;background:#f2f6f9}
            body{max-width:76rem;margin:auto;padding:2rem 1rem}
            section,header{background:#fff;border:1px solid #d5e0e8;border-radius:.65rem;padding:1.15rem;margin-bottom:1rem}
            h1,h2,h3{line-height:1.18}h1{font-size:2rem;margin:.5rem 0} h2{font-size:1.35rem}
            p{margin:.5rem 0}a{color:#075b75}.notice{border-left:.25rem solid #967229;padding-left:.65rem}
            table{width:100%;border-collapse:collapse;font-size:.95rem} td,th{text-align:left;vertical-align:top;padding:.45rem;border-bottom:1px solid #d5e0e8}
            td,code{overflow-wrap:anywhere} summary{cursor:pointer;margin:.6rem 0} code{background:#e8f1f6;padding:.12rem .25rem}
            @media print{body{padding:0}section,header{border-radius:0}a{color:inherit}}
            </style></head><body><header>
            """);
        text.Append("<p>DWG Health Analyzer</p><h1>").Append(E(report.Drawing.Name)).Append("</h1>");
        Paragraph($"{report.Drawing.FormatName} ({report.Drawing.Format}) · {Number(report.Drawing.SizeBytes)} байт · Профиль: {Profile(report.Profile.Id)}");
        Paragraph($"Модель: {Number(report.Drawing.ModelEntities)} · листы: {Number(report.Drawing.PaperEntities)} · определения: {Number(report.Drawing.DefinitionEntities)}");
        Paragraph($"Уведомления парсера: {Number(report.Drawing.ReaderWarnings)} предупреждений, {Number(report.Drawing.ReaderErrors)} ошибок.");
        Paragraph($"Начало (UTC): {report.StartedUtc:yyyy-MM-dd HH:mm:ss} · {Number(report.DurationMs)} мс · анализатор {report.AnalyzerVersion} · ACadSharp {report.ReaderVersion} · правила {report.RulesetVersion} · схема {report.SchemaVersion}");
        if (report.AnalysisStatus == "partial")
            text.Append("<p class=\"notice\">Частичный анализ. Недоступные проверки и их причины приведены в покрытии.</p>");
        text.Append("</header><section><h2>Покрытие проверок</h2>");
        Table(["Код", "Статус", "Причина"], report.Coverage.Select(entry =>
            new[] { entry.RuleId, Status(entry.Status), Reason(entry.Reason) }));
        text.Append("</section>");
        await FlushAsync().ConfigureAwait(false);

        foreach (Finding finding in report.Findings)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var recommendation = recommendations[finding.RecommendationId];
            var coverage = byRule[finding.RuleId];
            text.Append("<section><h2>").Append(E(finding.RuleId)).Append(" · ").Append(E(recommendation.Title)).Append("</h2>");
            Paragraph($"{Status(finding.Status)} · {Impact(finding.Impact)} · {Confidence(finding.Confidence)}");
            Paragraph(recommendation.Evidence);
            if (coverage.Status == "not_checked")
                Paragraph(Reason(coverage.Reason));
            var otherLimits = finding.Limitations.Where(limit => limit != coverage.Reason);
            foreach (string limit in otherLimits)
                Paragraph(Reason(limit));
            if (finding.Metrics.Length > 0)
                Table(["Показатель", "Значение"], finding.Metrics.Select(metric =>
                    new[] { MetricName(metric.Name), MetricValue(metric) }));
            if (finding.Objects.Length > 0)
            {
                text.Append("<h3>Примеры объектов</h3>");
                Paragraph($"Показано {Number(finding.Objects.Length)} из {Number(finding.ObjectCount)}.");
                Table(["Handle", "Тип", "Слой", "Пространство", "Лист или определение", "Наблюдение"],
                    finding.Objects.Select(item => new[] { item.Handle, item.Type, item.Layer ?? "—",
                        Space(item.Space), item.Owner, ObjectMeasurement(finding.RuleId, item) }));
            }
            if (finding.Groups.Length > 0)
            {
                text.Append("<h3>Группы объектов</h3>");
                Paragraph($"Показано {Number(finding.Groups.Length)} из {Number(finding.GroupCount)}.");
                Table(["Пространство", "Группировка", "Имя", "Число объектов"], finding.Groups.Select(item =>
                    new[] { Space(item.Space), Dimension(item.Dimension), item.Name, Number(item.Count) }));
            }
            if (finding.RuleId == "REF-001" && report.Xrefs.Length > 0)
                Table(["Ссылка", "Тип", "Вид пути", "Сохранённый путь", "Локальная проверка"],
                    report.Xrefs.Select(item => new[] { item.Name, XrefKind(item.Kind), XrefPathKind(item.PathKind),
                        ReportExport.SavedPath(item, includeAbsolutePaths) ?? "—", XrefStatus(item.LocalStatus) }));

            text.Append("<details><summary>Ручная проверка в AutoCAD</summary>");
            Paragraph(recommendation.Impact);
            text.Append("<ol>");
            foreach (string step in recommendation.Steps)
                text.Append("<li>").Append(E(step)).Append("</li>");
            text.Append("</ol>");
            Paragraph(recommendation.DataWarning);
            Paragraph(recommendation.VersionScope);
            Paragraph($"Источники проверены {recommendation.SourceCheckedOn:dd.MM.yyyy}.");
            text.Append("<ul>");
            foreach (var command in recommendation.Commands)
                Source(command.SourceUrl, command.Command);
            foreach (string url in recommendation.ReferenceUrls)
                Source(url, "Дополнительная справка Autodesk");
            text.Append("</ul></details></section>");
            await FlushAsync().ConfigureAwait(false);
        }
        await writer.WriteAsync("</body></html>".AsMemory(), cancellationToken).ConfigureAwait(false);

        void Paragraph(string value) => text.Append("<p>").Append(E(value)).Append("</p>");

        void Source(string url, string caption)
        {
            text.Append("<li>");
            if (ReportExport.IsOfficialLink(url))
                text.Append("<a rel=\"noreferrer\" href=\"").Append(E(url)).Append("\">").Append(E(caption)).Append("</a>");
            else
                text.Append(E(caption));
            text.Append("</li>");
        }

        void Table(string[] headings, IEnumerable<string[]> rows)
        {
            text.Append("<table><thead><tr>");
            foreach (string heading in headings)
                text.Append("<th scope=\"col\">").Append(E(heading)).Append("</th>");
            text.Append("</tr></thead><tbody>");
            foreach (string[] row in rows)
            {
                text.Append("<tr>");
                foreach (string value in row)
                    text.Append("<td>").Append(E(value)).Append("</td>");
                text.Append("</tr>");
            }
            text.Append("</tbody></table>");
        }

        async Task FlushAsync()
        {
            await writer.WriteAsync(text.ToString().AsMemory(), cancellationToken).ConfigureAwait(false);
            text.Clear();
        }
    }

    private static string E(string value) => Encoder.Encode(value);
}
