param([Parameter(Mandatory=$true)][string]$DataDirectory, [Parameter(Mandatory=$true)][int]$ParentProcessId)
$ErrorActionPreference = 'Stop'

$outputDirectory = $DataDirectory
[System.IO.Directory]::CreateDirectory($outputDirectory) | Out-Null
$pollMilliseconds = 150


[System.Reflection.Assembly]::LoadWithPartialName('System.Runtime.WindowsRuntime') | Out-Null
[Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager, Windows.Media.Control, ContentType = WindowsRuntime] | Out-Null
[Windows.Media.Control.GlobalSystemMediaTransportControlsSessionMediaProperties, Windows.Media.Control, ContentType = WindowsRuntime] | Out-Null
[Windows.Storage.Streams.IRandomAccessStreamWithContentType, Windows.Storage.Streams, ContentType = WindowsRuntime] | Out-Null

Add-Type -TypeDefinition @'
using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;

public static class RandomAccessStreamBridge
{
    [DllImport("shcore.dll")]
    private static extern int CreateStreamOverRandomAccessStream(IntPtr randomAccessStream, ref Guid riid, out IStream stream);

    public static byte[] ReadAll(object randomAccessStream)
    {
        IntPtr unknown = Marshal.GetIUnknownForObject(randomAccessStream);
        IStream stream = null;
        try
        {
            Guid iid = new Guid("0000000c-0000-0000-C000-000000000046");
            int result = CreateStreamOverRandomAccessStream(unknown, ref iid, out stream);
            if (result < 0) Marshal.ThrowExceptionForHR(result);

            System.Runtime.InteropServices.ComTypes.STATSTG stat;
            stream.Stat(out stat, 1);
            if (stat.cbSize < 0 || stat.cbSize > int.MaxValue) throw new Exception("Invalid thumbnail size.");
            byte[] data = new byte[(int)stat.cbSize];
            IntPtr bytesRead = Marshal.AllocCoTaskMem(sizeof(int));
            try
            {
                stream.Read(data, data.Length, bytesRead);
                int count = Marshal.ReadInt32(bytesRead);
                if (count == data.Length) return data;
                Array.Resize(ref data, count);
                return data;
            }
            finally { Marshal.FreeCoTaskMem(bytesRead); }
        }
        finally
        {
            if (stream != null) Marshal.ReleaseComObject(stream);
            Marshal.Release(unknown);
        }
    }
}
'@

$asTaskMethod = [System.WindowsRuntimeSystemExtensions].GetMethods() |
    Where-Object { $_.Name -eq 'AsTask' -and $_.IsGenericMethod -and $_.GetParameters().Count -eq 1 } |
    Select-Object -First 1

function Await-WinRt {
    param(
        [Parameter(Mandatory = $true)] $Operation,
        [Parameter(Mandatory = $true)] [Type] $ResultType
    )

    $task = $null
    try {
        $task = $asTaskMethod.MakeGenericMethod($ResultType).Invoke($null, @($Operation))
        $task.Wait()
        return $task.Result
    }
    finally {
        if ($null -ne $task) { try { $task.Dispose() } catch { } }
        Release-ComObject $Operation
    }
}

function Release-ComObject {
    param($Value)
    if ($null -eq $Value) { return }
    try {
        if ([System.Runtime.InteropServices.Marshal]::IsComObject($Value)) {
            [void][System.Runtime.InteropServices.Marshal]::FinalReleaseComObject($Value)
        }
    }
    catch { }
}

function Write-JsonAtomically {
    param([Parameter(Mandatory = $true)] $Value, [Parameter(Mandatory = $true)][string] $Path)

    $json = $Value | ConvertTo-Json -Compress -Depth 4
    $tempPath = "$Path.tmp"
    $json | Set-Content -LiteralPath $tempPath -Encoding UTF8
    Move-Item -LiteralPath $tempPath -Destination $Path -Force

}

function Save-Cover {
    param([Parameter(Mandatory = $true)] $Thumbnail, [Parameter(Mandatory = $true)][string] $Path)

    $randomAccessStream = Await-WinRt ($Thumbnail.OpenReadAsync()) ([Windows.Storage.Streams.IRandomAccessStreamWithContentType])
    $tempPath = "$Path.tmp"
    $bytes = [RandomAccessStreamBridge]::ReadAll($randomAccessStream)
    [System.IO.File]::WriteAllBytes($tempPath, $bytes)
    [void][System.Runtime.InteropServices.Marshal]::ReleaseComObject($randomAccessStream)
    Move-Item -LiteralPath $tempPath -Destination $Path -Force
}

$manager = Await-WinRt ([Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager]::RequestAsync()) ([Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager])
$lastCoverKeys = @{ yandex = ''; spotify = '' }
$providers = @(
    [ordered]@{ Name = 'yandex'; Match = { param($id) $id -eq 'ru.yandex.desktop.music' } },
    [ordered]@{ Name = 'spotify'; Match = { param($id) $id -match 'spotify' } }
)
$lastParentCheck = Get-Date

while ($true) {
    if (((Get-Date) - $lastParentCheck).TotalSeconds -ge 2) {
        $lastParentCheck = Get-Date
        if ($null -eq (Get-Process -Id $ParentProcessId -ErrorAction SilentlyContinue)) { break }
    }
    $sessions = @()
    try {
        $sessions = @($manager.GetSessions())
        foreach ($provider in $providers) {
            $properties = $null
            $timeline = $null
            $playback = $null
            $thumbnail = $null
            $name = $provider.Name
            $statePath = Join-Path $outputDirectory "now-playing-$name.json"
            $coverPath = Join-Path $outputDirectory "cover-$name.jpg"
            $matcher = $provider.Match
            $session = $sessions | Where-Object { & $matcher ([string]$_.SourceAppUserModelId) } | Select-Object -First 1
            if ($null -eq $session) {
                Write-JsonAtomically ([ordered]@{ available = $false; provider = $name; updatedAt = [DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds() }) $statePath
                continue
            }

            try {
                $properties = Await-WinRt ($session.TryGetMediaPropertiesAsync()) ([Windows.Media.Control.GlobalSystemMediaTransportControlsSessionMediaProperties])
                $timeline = $session.GetTimelineProperties()
                $playback = $session.GetPlaybackInfo()
                $thumbnail = $properties.Thumbnail
                $duration = [math]::Max(0, ($timeline.EndTime - $timeline.StartTime).TotalSeconds)
                $position = [math]::Max(0, $timeline.Position.TotalSeconds)
                if ([string]$playback.PlaybackStatus -eq 'Playing' -and $timeline.LastUpdatedTime -gt [DateTimeOffset]::MinValue) {
                    $position += [math]::Max(0, ([DateTimeOffset]::Now - $timeline.LastUpdatedTime).TotalSeconds)
                    $position = [math]::Min($duration, $position)
                }
                $coverKey = "$($properties.Title)|$($properties.Artist)|$($properties.AlbumTitle)"
                $hasCover = $coverKey -eq $lastCoverKeys[$name] -and (Test-Path -LiteralPath $coverPath)
                if ($null -ne $thumbnail -and ($coverKey -ne $lastCoverKeys[$name] -or -not $hasCover)) {
                    Save-Cover $thumbnail $coverPath
                    $lastCoverKeys[$name] = $coverKey
                    $hasCover = $true
                }

                Write-JsonAtomically ([ordered]@{
                    available = -not [string]::IsNullOrWhiteSpace($properties.Title)
                    provider = $name
                    sourceAppId = [string]$session.SourceAppUserModelId
                    title = [string]$properties.Title
                    artist = [string]$properties.Artist
                    album = [string]$properties.AlbumTitle
                    status = [string]$playback.PlaybackStatus
                    position = [math]::Round($position, 3)
                    duration = [math]::Round($duration, 3)
                    coverVersion = if ($hasCover) { $coverKey } else { '' }
                    updatedAt = [DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds()
                }) $statePath
            }
            finally {
                Release-ComObject $thumbnail
                Release-ComObject $playback
                Release-ComObject $timeline
                Release-ComObject $properties
            }
        }
    }
    catch {
        foreach ($provider in $providers) {
            $statePath = Join-Path $outputDirectory "now-playing-$($provider.Name).json"
            Write-JsonAtomically ([ordered]@{ available = $false; provider = $provider.Name; error = $_.Exception.Message; updatedAt = [DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds() }) $statePath
        }
    }
    finally {
        foreach ($sessionObject in $sessions) { Release-ComObject $sessionObject }
        $sessions = @()
    }

    Start-Sleep -Milliseconds $pollMilliseconds
}

Release-ComObject $manager
