using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Windows;

namespace TimStreamTools.Services;

internal static class UpdateNotesService
{
    private const int SelectionRevision = 1;
    private sealed record ReleaseSection(string Version, IReadOnlyList<string> Notes);

    private sealed record UpdateState(
        string LastShownVersion,
        string? NotesFingerprint = null,
        IReadOnlyList<string>? ShownNotes = null,
        int SelectionRevision = 0);

    internal static void ShowIfNeeded(Window owner)
    {
        try
        {
            var version = CurrentVersion();
            var statePath = Path.Combine(AppDataPaths.DataDirectory, "update-notes.json");
            var notes = ReadNotes(version);
            var fingerprint = NotesFingerprint(version, notes);
            var state = ReadState(statePath);
            if (state?.LastShownVersion == version && state.NotesFingerprint == fingerprint) return;

            var notesToShow = SelectNotesToShow(version, notes, state);
            if (notesToShow.Count > 0)
            {
                var dialog = new UpdateNotesWindow(version, notesToShow) { Owner = owner };
                dialog.ShowDialog();
            }

            File.WriteAllText(statePath, JsonSerializer.Serialize(
                new UpdateState(version, fingerprint, notes, SelectionRevision),
                new JsonSerializerOptions { WriteIndented = true }));
        }
        catch
        {
            // Release notes must never prevent the main application from starting.
        }
    }

    internal static (string Version, IReadOnlyList<string> Notes) CurrentRelease()
    {
        var version = CurrentVersion();
        return (version, ReadNotes(version));
    }

    private static string CurrentVersion()
    {
        var version = Assembly.GetExecutingAssembly().GetName().Version;
        return version is null ? "1.0.0" : $"{version.Major}.{version.Minor}.{version.Build}";
    }

    private static UpdateState? ReadState(string path)
    {
        try { return File.Exists(path) ? JsonSerializer.Deserialize<UpdateState>(File.ReadAllText(path)) : null; }
        catch { return null; }
    }

    private static string NotesFingerprint(string version, IReadOnlyList<string> notes)
    {
        var content = version + "\n" + string.Join("\n", notes);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(content)));
    }

    private static IReadOnlyList<string> SelectNotesToShow(
        string version,
        IReadOnlyList<string> notes,
        UpdateState? state)
    {
        // Keep known viewing history across application/schema updates.
        // Only a missing or invalid history requires the complete release list.
        if (state is null || !Version.TryParse(state.LastShownVersion, out _))
            return ReadHistoryThrough(version, notes);

        if (!string.Equals(state.LastShownVersion, version, StringComparison.OrdinalIgnoreCase))
        {
            var sections = ReadReleaseSections()
                .Where(section => IsBetweenVersions(section.Version, state.LastShownVersion, version))
                .ToArray();
            var alreadyShown = (state.ShownNotes ?? []).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var missed = sections
                .SelectMany(section => section.Notes.Where(note => !alreadyShown.Contains(note)).Select(note =>
                    sections.Length > 1 ? $"{section.Version} · {note}" : note))
                .ToArray();
            return sections.Length > 0 ? missed : notes.Where(note => !alreadyShown.Contains(note)).ToArray();
        }

        if (state.ShownNotes is { Count: > 0 })
        {
            var alreadyShown = state.ShownNotes.ToHashSet(StringComparer.OrdinalIgnoreCase);
            return notes.Where(note => !alreadyShown.Contains(note)).ToArray();
        }

        // Older builds stored only one fingerprint. New notes are inserted at
        // the start of a release section, so match the old list as a suffix and
        // show only the entries added before it.
        if (!string.IsNullOrWhiteSpace(state.NotesFingerprint))
        {
            for (var addedCount = 1; addedCount < notes.Count; addedCount++)
            {
                var previousNotes = notes.Skip(addedCount).ToArray();
                if (string.Equals(
                    NotesFingerprint(version, previousNotes),
                    state.NotesFingerprint,
                    StringComparison.OrdinalIgnoreCase))
                    return notes.Take(addedCount).ToArray();
            }
        }

        // Without a reliable list, never silently discard potentially unseen notes.
        return notes;
    }

    private static IReadOnlyList<string> ReadHistoryThrough(string version, IReadOnlyList<string> fallback)
    {
        if (!Version.TryParse(version, out var current)) return fallback;
        var history = ReadReleaseSections()
            .Where(section => Version.TryParse(section.Version, out var candidate) && candidate <= current)
            .OrderByDescending(section => Version.Parse(section.Version))
            .SelectMany(section => section.Notes.Select(note => $"{section.Version} · {note}"))
            .ToArray();
        return history.Length > 0 ? history : fallback;
    }

    private static IReadOnlyList<string> ReadNotes(string version)
    {
        var release = ReadReleaseSections().FirstOrDefault(section =>
            string.Equals(section.Version, version, StringComparison.OrdinalIgnoreCase));
        return release?.Notes ?? ["Программа обновлена до версии " + version + "."];
    }

    private static IReadOnlyList<ReleaseSection> ReadReleaseSections()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "CHANGELOG.md");
        if (!File.Exists(path)) return [];
        var lines = File.ReadAllLines(path);
        var releases = new List<ReleaseSection>();
        string? releaseVersion = null;
        var releaseNotes = new List<string>();

        void CompleteRelease()
        {
            if (!string.IsNullOrWhiteSpace(releaseVersion) && releaseNotes.Count > 0)
                releases.Add(new ReleaseSection(releaseVersion, releaseNotes.ToArray()));
            releaseNotes.Clear();
        }

        foreach (var rawLine in lines)
        {
            var line = rawLine.Trim();
            if (line.StartsWith("## ", StringComparison.Ordinal))
            {
                CompleteRelease();
                releaseVersion = line[3..].Split([' ', '—'], StringSplitOptions.RemoveEmptyEntries)[0].Trim();
                continue;
            }
            if (releaseVersion is not null && line.StartsWith("- ", StringComparison.Ordinal))
            {
                var note = line[2..].TrimEnd(';', '.');
                if (note.Length > 0) releaseNotes.Add(note);
            }
        }
        CompleteRelease();
        return releases;
    }

    private static bool IsBetweenVersions(string candidate, string lastShown, string current)
    {
        if (!Version.TryParse(candidate, out var candidateVersion) ||
            !Version.TryParse(lastShown, out var lastShownVersion) ||
            !Version.TryParse(current, out var currentVersion)) return false;
        return candidateVersion > lastShownVersion && candidateVersion <= currentVersion;
    }
}
