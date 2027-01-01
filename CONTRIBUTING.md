# Участие в разработке

## Требования

- Windows 10/11 x64;
- .NET SDK 9;
- Microsoft Edge WebView2 Runtime;
- OBS Studio с включённым WebSocket — только для проверки интеграции.

## Локальная сборка

```powershell
dotnet restore .\TimStreamTools.csproj
dotnet build .\TimStreamTools.csproj -c Release
```

## Portable-сборка

```powershell
dotnet publish .\TimStreamTools.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=false -o .\artifacts\Tim-Stream-Tools
```

Не добавляйте в коммиты папки `data`, `bin`, `obj`, результаты проверок, архивы сборок, журналы и настройки OBS. Перед отправкой изменений убедитесь, что `dotnet build -c Release` завершается без ошибок.
