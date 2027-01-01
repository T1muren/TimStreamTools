namespace TimStreamTools.Services;

internal sealed record UpdateNotesGroup(string Version, IReadOnlyList<string> Notes);

internal static class UpdateNotesLayout
{
    internal static IReadOnlyList<UpdateNotesGroup> Group(string currentVersion, IReadOnlyList<string> notes)
    {
        return notes.DefaultIfEmpty("Программа обновлена до новой версии.")
            .Select(note =>
            {
                var separator = note.IndexOf(" · ", StringComparison.Ordinal);
                return separator > 0 && Version.TryParse(note[..separator], out _)
                    ? (Version: note[..separator], Text: note[(separator + 3)..])
                    : (Version: currentVersion, Text: note);
            })
            .GroupBy(note => note.Version)
            .Select(group => new UpdateNotesGroup(group.Key, group.Select(note => note.Text).ToArray()))
            .ToArray();
    }
}
