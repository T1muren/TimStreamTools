param(
    [Parameter(Mandatory=$true)][string]$PayloadDirectory,
    [string]$CompilerPath
)
$ErrorActionPreference = 'Stop'
$taskProject = Split-Path $PSScriptRoot -Parent
$taskPayload = [IO.Path]::GetFullPath($PayloadDirectory)
if ((Test-Path -LiteralPath $taskPayload) -and (Get-ChildItem -LiteralPath $taskPayload -Force | Select-Object -First 1)) { throw 'Choose an empty payload directory.' }
& dotnet clean (Join-Path $taskProject 'TimStreamTools.csproj') -c Release -r win-x64 -v quiet
if ($LASTEXITCODE -ne 0) { throw 'Could not clear intermediate files from previous build flavor' }
& dotnet publish (Join-Path $taskProject 'TimStreamTools.csproj') -c Release -r win-x64 --self-contained true --no-restore -p:IncludePrivateSubtitles=false -p:IncludePrivateNvidiaCamera=false -o $taskPayload
if ($LASTEXITCODE -ne 0) { throw 'Public publish failed' }
if (Test-Path -LiteralPath (Join-Path $taskPayload 'data')) { throw 'User data must not enter the installer' }
$taskChangelog = Join-Path $taskPayload 'CHANGELOG.md'
$taskLines = Get-Content -LiteralPath $taskChangelog
$taskLines | Where-Object { $_ -notmatch 'субтитр|SpeechKit|микрофон|добавлена встроенная камера NVIDIA' } | Set-Content -LiteralPath $taskChangelog -Encoding utf8
$taskDll = Join-Path $taskPayload 'Tim Stream Tools.dll'
$taskBytes = [IO.File]::ReadAllBytes($taskDll)
$taskUtf8 = [Text.Encoding]::UTF8.GetString($taskBytes)
$taskUtf16 = [Text.Encoding]::Unicode.GetString($taskBytes)
foreach ($taskForbidden in @('StreamerBotRouletteService','TwitchStreamBot','SpeechKitService','SpeechKitKeyStore','SubtitlesRenderer','SubtitlesWindow','MicrophoneCapture','stt.api.cloud.yandex.net','/subtitles/state','BuiltinCameraService','BuiltinCameraWindow','/camera/frame','/camera/output')) {
    if ($taskUtf8.Contains($taskForbidden) -or $taskUtf16.Contains($taskForbidden)) { throw "Private feature code remains: $taskForbidden" }
}
if (Test-Path -LiteralPath (Join-Path $taskPayload 'camera\TstCamera.exe')) { throw 'NVIDIA worker remains in public payload; use a fresh output directory.' }
'Verified public build: subtitles and builtin NVIDIA camera are excluded.' | Set-Content -LiteralPath (Join-Path $taskPayload 'PUBLIC-BUILD.txt') -Encoding utf8
if (!$CompilerPath) { return }
& $CompilerPath '/Qp' "/DAppPayloadDirectory=$taskPayload" (Join-Path $PSScriptRoot 'TimStreamTools.iss')
if ($LASTEXITCODE -ne 0) { throw 'Public installer compilation failed' }
