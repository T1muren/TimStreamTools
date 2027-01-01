$ErrorActionPreference = 'Stop'
$obsFolder = Join-Path $env:APPDATA 'obs-studio'
$report = Join-Path ([Environment]::GetFolderPath('Desktop')) 'Tim Stream Tools - OBS диагностика.txt'
$processes = Get-Process obs64, obs32 -ErrorAction SilentlyContinue
$files = if (Test-Path -LiteralPath $obsFolder) {
    Get-ChildItem -LiteralPath $obsFolder -Recurse -File -ErrorAction SilentlyContinue
} else { @() }

$lines = @(
    "Дата: $(Get-Date -Format 'yyyy-MM-dd HH:mm:ss')"
    "OBS запущен: $([bool]$processes)"
    "Папка OBS: $obsFolder"
    "Папка найдена: $(Test-Path -LiteralPath $obsFolder)"
    "Файлов: $($files.Count)"
    "Размер: $([math]::Round((($files | Measure-Object Length -Sum).Sum / 1MB), 2)) МБ"
    ''
    'Профили:'
)
$profiles = Join-Path $obsFolder 'basic\profiles'
$lines += if (Test-Path -LiteralPath $profiles) { Get-ChildItem -LiteralPath $profiles -Directory | ForEach-Object Name } else { '---' }
$lines += ''
$lines += 'Коллекции сцен:'
$scenes = Join-Path $obsFolder 'basic\scenes'
$lines += if (Test-Path -LiteralPath $scenes) { Get-ChildItem -LiteralPath $scenes -File -Filter '*.json' | ForEach-Object Name } else { '---' }
$lines | Set-Content -LiteralPath $report -Encoding UTF8
Write-Host "Отчёт сохранён: $report"
