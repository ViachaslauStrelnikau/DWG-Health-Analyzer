using System.Globalization;
using DwgHealthAnalyzer.Core;

namespace DwgHealthAnalyzer.Reporting;

public static class ReportLabels
{
    private static readonly CultureInfo Russian = CultureInfo.GetCultureInfo("ru-RU");

    public static string Status(string value) => value switch
    {
        "critical" => "Критично", "warning" => "Предупреждение", "info" => "Наблюдение",
        "passed" => "Пройдено", "not_checked" => "Не проверено", "not_applicable" => "Неприменимо",
        _ => value
    };

    public static string Impact(string value) => value switch
    {
        "performance" => "Производительность", "stability" => "Стабильность", "both" => "Скорость и стабильность",
        "compatibility" => "Совместимость", _ => value
    };

    public static string Confidence(string value) => value switch
    {
        "confirmed" => "Подтверждено в прочитанной модели", "suspected" => "Требует ручной сверки",
        "unknown" => "Недостаточно данных", _ => value
    };

    public static string Profile(string value) => value switch { "2d" => "2D", "3d" => "3D", _ => "Неизвестный" };
    public static string Space(string value) => value switch
    {
        "model" => "Модель", "paper" => "Листы", "definition" => "Определения", _ => value
    };

    public static string Category(string ruleId) => ruleId.Split('-')[0] switch
    {
        "INT" => "Целостность", "BLOAT" => "Таблицы", "GEO" => "Геометрия", "BLK" => "Блоки",
        "REF" => "Внешние ссылки", "ANN" => "Масштабы", "LAYOUT" => "Листы", "COMP" => "Пользовательские объекты",
        _ => ruleId
    };

    public static string Reason(string value) => value switch
    {
        "observed_scope" => "В пределах прочитанной модели.",
        "structural_integrity_unverified" => "Целостность базы DWG средствами AutoCAD не проверена.",
        "original_links_unavailable" => "Парсер не сохраняет все исходные ссылки и причины их отсутствия.",
        "original_coordinates_unverified" => "Доступны координаты прочитанных LINE. Полнота исходной геометрии не подтверждена.",
        "references_incomplete" => "Неизвестно, какие записи используются объектами и приложениями.",
        "purge_eligibility_unverified" => "Полного графа ссылок для оценки очистки нет.",
        "reader_errors" => "В прочитанной модели есть пропуски или ошибки чтения. Отсутствие наблюдений не подтверждено.",
        "edge_records_not_rendered_segments" => "Записи рёбер не равны числу отрисованных сегментов.",
        "reader_model_only" => "Счётчики относятся к прочитанной модели.",
        "graph_node_limit" => "Достигнут лимит узлов графа.",
        "graph_edge_limit" => "Достигнут лимит рёбер графа.",
        "graph_depth_limit" => "Достигнут лимит глубины графа.",
        "graph_duplicate_handle" => "В модели повторяется идентификатор определения.",
        "graph_cycle" => "В прочитанном графе наблюдается цикл. Требуется сверка в AutoCAD.",
        "graph_unresolved_target" => "Для части вставок отсутствует доступное определение.",
        "expansion_saturated" => "Оценка раскрытия достигла верхней границы.",
        "cycle_observed_in_reader_model" => "Цикл наблюдается только в модели парсера.",
        "estimate_excludes_xref_contents_attributes_and_rendering" => "Оценка не учитывает содержимое XREF, атрибуты и отрисовку.",
        "xref_checks_incomplete" => "Доступность части сохранённых путей не проверена.",
        "autocad_resolution_unknown" => "Фактические пути поиска AutoCAD неизвестны.",
        "scale_usage_unverified" => "Использование масштабов объектами и листами не проверено.",
        "layout_block_missing" => "Для части листов блок пространства листа недоступен.",
        "custom_class_inventory_incomplete" => "Полный состав пользовательских классов и пропущенных объектов неизвестен.",
        _ => value
    };

    public static string MetricName(string name)
    {
        int dot = name.IndexOf('.');
        string key = dot >= 0 ? name[..dot] : name;
        string label = key switch
        {
            "documentRead" => "Документ прочитан", "readerWarnings" => "Предупреждения парсера",
            "readerErrors" => "Ошибки парсера", "insertsWithoutObservedTarget" => "Вставки без наблюдаемой цели",
            "nonFiniteObservedLineEndpoints" => "Отрезки с неконечными координатами",
            "regApps" => "Зарегистрированные приложения", "blockDefinitions" => "Определения блоков",
            "layers" => "Слои", "lineTypes" => "Типы линий", "textStyles" => "Текстовые стили",
            "dimensionStyles" => "Размерные стили", "polylines" => "Полилинии", "maxVertices" => "Максимум вершин",
            "p95Vertices" => "95-й процентиль числа вершин", "hatches" => "Штриховки", "hatchLoops" => "Петли штриховок",
            "hatchEdgeRecords" => "Записи рёбер штриховок", "modelEntities" => "Сущности модели",
            "paperEntities" => "Сущности листов", "definitionEntities" => "Сущности определений",
            "definitionDepth" => "Глубина вложений", "modelExpansionEstimate" => "Оценка раскрытия модели",
            "paperExpansionEstimate" => "Оценка раскрытия листов", "modelInserts" => "Вставки в модели",
            "paperInserts" => "Вставки на листах", "nestedInserts" => "Вложенные вставки",
            "anonymousDefinitions" => "Анонимные определения", "dynamicDefinitions" => "Динамические определения",
            "xrefRecords" => "Записи XREF", "testedCandidates" => "Проверенные пути XREF",
            "missingAtCandidate" => "XREF не найден по проверенному пути", "annotationScales" => "Масштабы аннотаций",
            "paperLayouts" => "Листы", "observedViewports" => "Прочитанные видовые экраны",
            "typedProxyEntities" => "Прокси-сущности", "unknownGraphicEntities" => "Неизвестные графические сущности",
            "dxfClassRecords" => "Записи классов DXF", _ => key
        };
        return dot >= 0 ? $"{label} · {Space(name[(dot + 1)..])}" : label;
    }

    public static string Number(long value) => value.ToString("N0", Russian);
    public static string MetricValue(Metric metric) => metric.Threshold is { } threshold
        ? $"{Number(metric.Value)} (порог {Number(threshold)})" : Number(metric.Value);
    public static Metric? PrimaryMetric(Finding finding) =>
        finding.Metrics.Where(metric => metric.Threshold.HasValue).MaxBy(metric => metric.Value) ??
        finding.Metrics.FirstOrDefault();

    public static string XrefStatus(string value) => value switch
    {
        "found" => "Локальный кандидат найден", "missing_at_candidate" => "По проверенному пути не найден",
        "no_saved_path" => "Путь не записан", "outside_source_directory" => "Вне каталога чертежа",
        "non_local" => "Нелокальный путь", "unsupported_extension" => "Расширение вне проверки",
        "reparse_point" => "Путь перенаправлен", "not_a_file" => "Путь указывает на каталог",
        "invalid_path" or "path_unavailable" => "Путь недоступен", _ => "Путь не проверялся"
    };

    public static string XrefKind(string value) => value == "overlay" ? "Наложение" : "Прикрепление";
    public static string Dimension(string value) => value == "type" ? "Тип" : "Слой";
    public static string XrefPathKind(string value) => value switch
    {
        "relative" => "Относительный", "absolute" => "Абсолютный",
        "remote_or_device" => "Сеть или устройство", "empty" => "Без пути", _ => "Неоднозначный"
    };

    public static string ObjectMeasurement(string ruleId, ObjectExample item)
    {
        var parts = new List<string>();
        if (item.Count is { } count)
            parts.Add($"{(ruleId switch { "GEO-002" => "Вершины", "GEO-003" => "Рёбра", "LAYOUT-001" => "Видовые экраны",
                "BLK-001" => "Глубина", _ => "Сущности" })} {Number(count)}");
        if (item.SecondaryCount is { } secondary)
            parts.Add($"Петли {Number(secondary)}");
        if (!string.IsNullOrEmpty(item.Label))
            parts.Add(item.Label);
        if (item.Scale is { } scale)
            parts.Add($"Масштаб {scale.ToString("G", Russian)}");
        return string.Join(" · ", parts);
    }
}
