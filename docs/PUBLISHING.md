# Подготовка выпуска 1.0.0

Windows x64, PowerShell 7, .NET SDK 9. Команды запускаются из корня проекта.

## Проверка

```powershell
git status --short
git diff --cached --check
dotnet restore TimStreamTools.csproj -r win-x64
./installer/Build-PublicInstaller.ps1 -PayloadDirectory "$PWD/artifacts/Tim-Stream-Tools"
```

Для каждой сборки укажите пустую папку. Скрипт проверяет состав программы и создаёт PUBLIC-BUILD.txt. Для сборки установщика добавьте параметр `-CompilerPath "C:\Program Files (x86)\Inno Setup 6\ISCC.exe"`. Результат появится в installer-output.

## GitHub

Перед отправкой проверьте доступ и видимость целевого репозитория, историю ветки и список файлов. Не добавляйте настройки OBS, ключи, данные пользователей и результаты сборки. Не заменяйте существующую историю принудительной отправкой.

После отправки в main откройте Actions → Build portable app. Проверьте архив и установщик на чистой Windows. Только после проверки и при свободном теге можно отправить тег v1.0.0: это автоматически создаст GitHub Release с ZIP и SHA-256.
