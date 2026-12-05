# DWG Health Analyzer

Портативная утилита Windows x64 для локальной диагностики DWG формата AC1032. Она показывает измеренные признаки, покрытие проверок и инструкции для ручной проверки в AutoCAD. Для запуска переносимой сборки достаточно распаковать ZIP.

## Запуск

1. На странице [GitHub Releases](https://github.com/ViachaslauStrelnikau/DWG-Health-Analyzer/releases) скачайте портативный ZIP и соседний файл `.sha256`.
2. В той же папке сравните хеш ZIP с первой строкой файла `.sha256`. Подставьте имя скачанного архива.

   ```powershell
   Get-FileHash -Algorithm SHA256 -LiteralPath 'DwgHealthAnalyzer-v0.5.0-preview.1-win-x64-portable.zip'
   ```

3. Распакуйте весь архив и запустите `DwgHealthAnalyzer.exe`. Папка `worker` должна остаться рядом с ним.
4. Выберите DWG, при необходимости укажите профиль, нажмите «Диагностика». Изучите покрытие, находки и рекомендации. Отчёт можно сохранить в новый HTML или JSON.

Целевое окружение предварительного выпуска — Windows 11 x64. Портативный архив содержит среду выполнения, установка .NET и AutoCAD для анализа не требуется. Анализ использует только чтение DWG. Поддержка старых форматов и полнота чтения специализированных объектов не подтверждены. Ограничения конкретных проверок показаны в отчёте. [Матрица возможностей](docs/parser-capabilities.md)

## Сборка и проверки

На Windows x64 установите SDK из [global.json](global.json). Выполните в корне репозитория:

```powershell
dotnet restore DwgHealthAnalyzer.slnx --locked-mode
dotnet build DwgHealthAnalyzer.slnx -c Release --no-restore
./scripts/Test-Stage.ps1
./scripts/Build-Portable.ps1 -Tag v0.5.0-preview.1
./scripts/Test-Portable.ps1 -Zip artifacts/release/DwgHealthAnalyzer-v0.5.0-preview.1-win-x64-portable.zip -Drawing artifacts/test/fixtures/fixture.dwg -Dependency artifacts/test/fixtures/dependency.dwg
```

Приёмочная программа сама создаёт синтетический AC1032 и локальную зависимость для CI. Сценарий из распакованного ZIP запускает WPF, выполняет анализ отдельным worker, сохраняет HTML и JSON и сравнивает хеши входных файлов. Порядок проверок перед публикацией приведён в [инструкции выпуска](docs/release.md).
